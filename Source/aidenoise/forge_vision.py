# FFmpeg Forge 4.1 - Forge Toolbox AI vision helper, run in the AI runtime (Python + PyTorch) or any Python with OpenCV.
# One JSON job file as argument. Frames are read from FFmpeg (rawvideo pipe) and, for the video outputs, written to a
# second FFmpeg process that encodes them; FFmpeg Forge builds both command lines.
#   reframe : subject position over time (faces -> people -> visual saliency) for smart reframing / vertical video
#   blur    : faces and / or licence plates blurred or pixelated
#   track   : one object followed from a box (OpenCV CSRT tracker); draw / blur / pixelate it or write its positions
#   matte   : background removal - Robust Video Matting (people, GPL-3.0) or DeepLabV3 (torchvision, BSD-3-Clause)
#   matte   : 4.2 also BiRefNet (Zheng et al., MIT): high-resolution dichotomous segmentation of any subject
#   depth   : depth maps with Depth Anything V2 (Small Apache-2.0; 4.2: Base / Large CC-BY-NC-4.0, Hugging Face transformers)
#   stereo  : 2D -> 3D side-by-side from the depth maps (depth-image-based rendering)
#   object  : 4.2 one object chosen with a box, segmented and followed by SAM 2 (Meta, Apache-2.0), then removed
#             (ProPainter for videos, S-Lab non-commercial licence; LaMa for pictures, Apache-2.0), cut out with
#             transparency, blurred / pixelated along its exact outline, or written as a mask
import json, os, subprocess, sys, time
import numpy as np

try:
    import cv2
except Exception:
    cv2 = None

JOB = json.load(open(sys.argv[1], encoding="utf-8"))
W, H = int(JOB["w"]), int(JOB["h"])
FRAMES = max(1, int(JOB.get("frames", 1)))


def say(*a):
    print(*a, flush=True)


def progress(i):
    if i % 10 == 0:
        say("PROGRESS %.4f" % min(1.0, i / FRAMES))


def reader(w=W, h=H, extra=None):
    cmd = [JOB["ffmpeg"]] + JOB["dec"] + (extra or []) + ["-f", "rawvideo", "-pix_fmt", "rgb24", "-s", "%dx%d" % (w, h), "-"]
    p = subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, bufsize=w * h * 3 * 2)
    n = w * h * 3
    while True:
        b = p.stdout.read(n)
        if len(b) < n:
            break
        yield np.frombuffer(b, np.uint8).reshape(h, w, 3)
    p.wait()


def writer(ow, oh, pix="rgb24"):
    cmd = [JOB["ffmpeg"], "-hide_banner", "-loglevel", "error", "-y", "-f", "rawvideo", "-pix_fmt", pix, "-s", "%dx%d" % (ow, oh),
           "-r", JOB["fps"], "-i", "-"] + JOB["enc"]
    return subprocess.Popen(cmd, stdin=subprocess.PIPE)


def torch_device():
    try:
        import torch
        return torch, torch.device("cuda" if torch.cuda.is_available() else "cpu")
    except Exception:
        return None, None


# ---------------------------------------------------------------- detectors
class Faces:
    def __init__(self):
        self.retina = None
        try:
            from facexlib.detection import init_detection_model
            torch, dev = torch_device()
            self.retina = init_detection_model("retinaface_resnet50", half=False, device=dev)
            say("LOG faces: RetinaFace (facexlib)")
        except Exception:
            self.retina = None
        if self.retina is None:
            d = cv2.data.haarcascades
            self.front = cv2.CascadeClassifier(os.path.join(d, "haarcascade_frontalface_default.xml"))
            self.prof = cv2.CascadeClassifier(os.path.join(d, "haarcascade_profileface.xml"))
            say("LOG faces: OpenCV Haar cascades")

    def __call__(self, rgb):
        if self.retina is not None:
            import torch
            with torch.no_grad():
                bgr = cv2.cvtColor(rgb, cv2.COLOR_RGB2BGR)
                dets = self.retina.detect_faces(bgr, 0.6)
            return [(int(d[0]), int(d[1]), int(d[2] - d[0]), int(d[3] - d[1])) for d in dets]
        g = cv2.equalizeHist(cv2.cvtColor(rgb, cv2.COLOR_RGB2GRAY))
        s = max(24, min(rgb.shape[:2]) // 30)
        out = list(self.front.detectMultiScale(g, 1.1, 5, minSize=(s, s)))
        out += list(self.prof.detectMultiScale(g, 1.1, 5, minSize=(s, s)))
        fl = cv2.flip(g, 1)
        for (x, y, w, h) in self.prof.detectMultiScale(fl, 1.1, 5, minSize=(s, s)):
            out.append((g.shape[1] - x - w, y, w, h))
        return [tuple(int(v) for v in b) for b in out]


class Objects:
    """COCO detector (torchvision Faster R-CNN MobileNetV3, BSD-3-Clause); None without PyTorch."""
    def __init__(self):
        self.m = None
        torch, dev = torch_device()
        if torch is None:
            return
        try:
            import torchvision
            from torchvision.models.detection import fasterrcnn_mobilenet_v3_large_fpn, FasterRCNN_MobileNet_V3_Large_FPN_Weights
            self.m = fasterrcnn_mobilenet_v3_large_fpn(weights=FasterRCNN_MobileNet_V3_Large_FPN_Weights.DEFAULT).eval().to(dev)
            self.torch, self.dev = torch, dev
            say("LOG objects: torchvision Faster R-CNN (COCO)")
        except Exception as e:
            say("LOG objects: unavailable (%s)" % e)
            self.m = None

    def __call__(self, rgb, classes, thr=0.55):
        if self.m is None:
            return []
        t = self.torch.from_numpy(rgb).permute(2, 0, 1).float().div(255).to(self.dev)
        with self.torch.no_grad():
            r = self.m([t])[0]
        out = []
        for b, l, s in zip(r["boxes"].cpu().numpy(), r["labels"].cpu().numpy(), r["scores"].cpu().numpy()):
            if s >= thr and int(l) in classes:
                out.append((int(b[0]), int(b[1]), int(b[2] - b[0]), int(b[3] - b[1]), float(s)))
        return out


class Plates:
    VEHICLES = {3, 4, 6, 8}   # car, motorcycle, bus, truck

    def __init__(self, objects):
        d = cv2.data.haarcascades
        self.c1 = cv2.CascadeClassifier(os.path.join(d, "haarcascade_russian_plate_number.xml"))
        self.c2 = cv2.CascadeClassifier(os.path.join(d, "haarcascade_license_plate_rus_16stages.xml"))
        self.obj = objects

    def __call__(self, rgb):
        g = cv2.cvtColor(rgb, cv2.COLOR_RGB2GRAY)
        regions = []
        if self.obj is not None and self.obj.m is not None:
            for (x, y, w, h, s) in self.obj(rgb, self.VEHICLES, 0.5):
                regions.append((x, y + h // 4, w, h - h // 4))
        strict = not regions
        if not regions:
            regions = [(0, 0, g.shape[1], g.shape[0])]
        out = []
        for (x, y, w, h) in regions:
            x, y = max(0, x), max(0, y)
            roi = g[y:y + h, x:x + w]
            if roi.size == 0:
                continue
            for c in (self.c1, self.c2):
                for (a, b, cw, ch) in c.detectMultiScale(roi, 1.08, 7 if strict else 4, minSize=(30, 10)):
                    if 1.8 <= cw / max(1, ch) <= 6.5:
                        out.append((x + a, y + b, cw, ch))
        return out


class Saliency:
    def __init__(self):
        self.s = None
        try:
            self.s = cv2.saliency.StaticSaliencyFineGrained_create()
        except Exception:
            self.s = None

    def __call__(self, rgb):
        if self.s is None:
            return None
        ok, m = self.s.computeSaliency(cv2.cvtColor(rgb, cv2.COLOR_RGB2BGR))
        if not ok:
            return None
        m = cv2.GaussianBlur((m * 255).astype(np.uint8), (0, 0), 9).astype(np.float32)
        thr = np.percentile(m, 92)
        ys, xs = np.nonzero(m >= thr)
        if len(xs) == 0:
            return None
        return float(xs.mean()), float(ys.mean())


def expand(b, f, w, h):
    x, y, bw, bh = b[:4]
    dx, dy = bw * f, bh * f
    x0, y0 = max(0, int(x - dx)), max(0, int(y - dy))
    x1, y1 = min(w, int(x + bw + dx)), min(h, int(y + bh + dy))
    return x0, y0, x1, y1


def censor(img, boxes, method, strength):
    h, w = img.shape[:2]
    for b in boxes:
        x0, y0, x1, y1 = expand(b, 0.15, w, h)
        if x1 - x0 < 2 or y1 - y0 < 2:
            continue
        roi = img[y0:y1, x0:x1]
        if method == "pixel":
            k = max(4, int(min(roi.shape[:2]) / max(3, 12 - strength // 10)))
            small = cv2.resize(roi, (max(1, roi.shape[1] // k), max(1, roi.shape[0] // k)), interpolation=cv2.INTER_LINEAR)
            img[y0:y1, x0:x1] = cv2.resize(small, (roi.shape[1], roi.shape[0]), interpolation=cv2.INTER_NEAREST)
        elif method == "box":
            img[y0:y1, x0:x1] = 0
        else:
            k = int(max(roi.shape[:2]) * (0.15 + strength / 250.0)) | 1
            blurred = cv2.GaussianBlur(roi, (k, k), 0)
            mask = np.zeros(roi.shape[:2], np.float32)
            cv2.ellipse(mask, (roi.shape[1] // 2, roi.shape[0] // 2), (roi.shape[1] // 2, roi.shape[0] // 2), 0, 0, 360, 1, -1)
            mask = cv2.GaussianBlur(mask, (0, 0), max(1, min(roi.shape[:2]) / 10))[..., None]
            img[y0:y1, x0:x1] = (blurred * mask + roi * (1 - mask)).astype(np.uint8)
    return img


# ---------------------------------------------------------------- modes
def mode_reframe():
    aw, ah = 640, max(2, int(round(640 * H / W / 2)) * 2)
    faces, objs, sal = Faces(), Objects(), Saliency()
    sx, sy = W / aw, H / ah
    step = float(JOB.get("step", 0.2))
    out = []
    for i, f in enumerate(reader(aw, ah)):
        t = i * step
        c = None
        fb = faces(f)
        if fb:
            x, y, w, h = max(fb, key=lambda b: b[2] * b[3])
            c = (x + w / 2, y + h * 0.6, "face")
        if c is None and objs.m is not None:
            ps = objs(f, {1}, 0.6)
            if ps:
                x, y, w, h, s = max(ps, key=lambda b: b[2] * b[3])
                c = (x + w / 2, y + h * 0.35, "person")
        if c is None:
            s = sal(f)
            if s is not None:
                c = (s[0], s[1], "saliency")
        if c is None:
            c = (aw / 2, ah / 2, "centre")
        out.append([round(t, 3), round(c[0] * sx, 1), round(c[1] * sy, 1), c[2]])
        progress(i)
    json.dump(out, open(JOB["out"], "w"))
    say("DONE %d" % len(out))


def mode_blur():
    what = JOB.get("what", "faces")
    method, strength = JOB.get("method", "blur"), int(JOB.get("strength", 60))
    faces = Faces() if what in ("faces", "both") else None
    plates = Plates(Objects()) if what in ("plates", "both") else None
    every = int(JOB.get("every", 2))
    keep = int(JOB.get("keep", 8))
    scale = min(1.0, 1280.0 / max(W, H))
    live = []   # [box, frames left]
    enc = writer(W, H)
    for i, f in enumerate(reader()):
        img = f.copy()
        if i % every == 0:
            small = cv2.resize(img, (int(W * scale), int(H * scale))) if scale < 1 else img
            found = []
            if faces is not None:
                found += faces(small)
            if plates is not None:
                found += plates(small)
            found = [tuple(int(v / scale) for v in b[:4]) for b in found]
            nl = []
            for b in found:
                nl.append([b, keep])
            for b, n in live:   # keep recent boxes a few frames (detections can miss a frame)
                if n > 1 and not any(abs(b[0] - c[0]) < b[2] * 0.5 and abs(b[1] - c[1]) < b[3] * 0.5 for c, _ in nl):
                    nl.append([b, n - every])
            live = nl
        img = censor(img, [b for b, _ in live], method, strength)
        enc.stdin.write(img.tobytes())
        progress(i)
    enc.stdin.close(); enc.wait()
    say("DONE")


def mode_track():
    x, y, w, h = [int(v) for v in JOB["box"]]
    action = JOB.get("action", "draw")
    try:
        tr = cv2.TrackerCSRT_create()
    except Exception:
        tr = cv2.TrackerMIL_create()
    boxes = []
    enc = writer(int(JOB.get("ow", W)), int(JOB.get("oh", H))) if action in ("draw", "blur", "pixel") else None
    ok = True
    for i, f in enumerate(reader()):
        bgr = cv2.cvtColor(f, cv2.COLOR_RGB2BGR)
        if i == 0:
            tr.init(bgr, (x, y, w, h)); b = (x, y, w, h)
        else:
            ok, b = tr.update(bgr)
            b = tuple(int(v) for v in b)
        boxes.append([i, ok] + list(b))
        if enc is not None:
            img = f.copy()
            if ok:
                if action == "draw":
                    cv2.rectangle(img, (b[0], b[1]), (b[0] + b[2], b[1] + b[3]), (34, 211, 238), max(2, W // 400))
                else:
                    img = censor(img, [b], "pixel" if action == "pixel" else "blur", 70)
            enc.stdin.write(img.tobytes())
        progress(i)
    if enc is not None:
        enc.stdin.close(); enc.wait()
    json.dump({"fps": JOB["fps"], "w": W, "h": H, "boxes": boxes}, open(JOB["out_json"], "w"))
    say("DONE %d" % len(boxes))


def mode_matte():
    torch, dev = torch_device()
    if torch is None:
        say("ERROR PyTorch is not installed in the AI runtime"); sys.exit(2)
    model, kind = None, JOB.get("model", "rvm")
    if kind == "birefnet":
        model = BiRefNet(torch, dev)
    elif kind == "rvm":
        model = torch.jit.load(JOB["rvm"], map_location=dev).eval()
        rec = [None] * 4
        ratio = min(1.0, 512.0 / max(W, H)) if max(W, H) > 512 else 1.0
    else:
        from torchvision.models.segmentation import deeplabv3_mobilenet_v3_large, DeepLabV3_MobileNet_V3_Large_Weights
        model = deeplabv3_mobilenet_v3_large(weights=DeepLabV3_MobileNet_V3_Large_Weights.DEFAULT).eval().to(dev)
        person_only = JOB.get("person_only", False)
    bg = JOB.get("bg", "transparent")
    bgimg = None
    if bg.startswith("image:") and cv2 is not None:
        bgimg = cv2.cvtColor(cv2.imread(bg[6:]), cv2.COLOR_BGR2RGB)
        bgimg = cv2.resize(bgimg, (W, H)).astype(np.float32)
    rgba = bg == "transparent"
    enc = writer(W, H, "rgba" if rgba else "rgb24")
    mean = torch.tensor([0.485, 0.456, 0.406], device=dev).view(1, 3, 1, 1)
    std = torch.tensor([0.229, 0.224, 0.225], device=dev).view(1, 3, 1, 1)
    for i, f in enumerate(reader()):
        src = torch.from_numpy(f).to(dev).permute(2, 0, 1).float().div(255).unsqueeze(0)
        with torch.no_grad():
            if kind == "birefnet":
                a = model(f)
            elif kind == "rvm":
                fgr, pha, *rec = model(src, *rec, ratio)
                a = pha[0, 0].clamp(0, 1).cpu().numpy()
            else:
                small = torch.nn.functional.interpolate(src, size=(520, int(520 * W / H)), mode="bilinear", align_corners=False)
                out = model((small - mean) / std)["out"]
                prob = out.softmax(1)
                fg = prob[:, 15] if person_only else 1 - prob[:, 0]
                a = torch.nn.functional.interpolate(fg.unsqueeze(1), size=(H, W), mode="bilinear", align_corners=False)[0, 0].clamp(0, 1).cpu().numpy()
        if rgba:
            o = np.dstack([f, (a * 255).astype(np.uint8)])
        else:
            a3 = a[..., None]
            if bgimg is not None:
                b = bgimg
            elif bg == "blur":
                b = cv2.GaussianBlur(f, (0, 0), max(W, H) / 60).astype(np.float32)
            else:
                c = bg.split(":")[-1] if ":" in bg else "00FF00"
                b = np.full((H, W, 3), [int(c[0:2], 16), int(c[2:4], 16), int(c[4:6], 16)], np.float32)
            o = (f * a3 + b * (1 - a3)).astype(np.uint8)
        enc.stdin.write(o.tobytes())
        progress(i)
    enc.stdin.close(); enc.wait()
    say("DONE")


class BiRefNet:
    """BiRefNet general model (ZhengPeng7/BiRefNet, MIT) at 1024 x 1024; the alpha is lightly smoothed over time."""
    def __init__(self, torch, dev):
        root = JOB.get("birefnet_dir", "")
        if not os.path.isdir(root) or not os.path.isfile(JOB.get("birefnet", "")):
            say("ERROR BiRefNet is not installed: AI Models > BiRefNet"); sys.exit(2)
        sys.path.insert(0, root)
        cwd = os.getcwd(); os.chdir(root)
        try:
            from models.birefnet import BiRefNet as Net
            from utils import check_state_dict
        finally:
            os.chdir(cwd)
        m = Net(bb_pretrained=False)
        sd = check_state_dict(torch.load(JOB["birefnet"], map_location="cpu"))
        m.load_state_dict(sd)
        self.half = dev.type == "cuda"
        self.m = (m.half() if self.half else m).eval().to(dev)
        self.torch, self.dev, self.prev = torch, dev, None
        self.mean = torch.tensor([0.485, 0.456, 0.406], device=dev).view(1, 3, 1, 1)
        self.std = torch.tensor([0.229, 0.224, 0.225], device=dev).view(1, 3, 1, 1)
        say("LOG BiRefNet general (1024 px)" + (", fp16" if self.half else ""))

    def __call__(self, rgb):
        t, F = self.torch, self.torch.nn.functional
        x = t.from_numpy(rgb).to(self.dev).permute(2, 0, 1).float().div(255)[None]
        x = (F.interpolate(x, size=(1024, 1024), mode="bilinear", align_corners=False) - self.mean) / self.std
        with t.no_grad():
            y = self.m(x.half() if self.half else x)[-1].float().sigmoid()
        a = F.interpolate(y, size=rgb.shape[:2], mode="bilinear", align_corners=False)[0, 0].clamp(0, 1).cpu().numpy()
        if self.prev is not None and float(JOB.get("smooth", 0.25)) > 0:
            k = float(JOB.get("smooth", 0.25))
            a = (1 - k) * a + k * self.prev
        self.prev = a
        return a


class Depth:
    def __init__(self):
        torch, dev = torch_device()
        if torch is None:
            say("ERROR PyTorch is not installed in the AI runtime"); sys.exit(2)
        from transformers import AutoImageProcessor, AutoModelForDepthEstimation
        size = JOB.get("depth_model", "small")
        name = {"base": "depth-anything/Depth-Anything-V2-Base-hf", "large": "depth-anything/Depth-Anything-V2-Large-hf"}.get(size, "depth-anything/Depth-Anything-V2-Small-hf")
        say("LOG loading %s (downloads once from Hugging Face)" % name)
        self.proc = AutoImageProcessor.from_pretrained(name)
        self.m = AutoModelForDepthEstimation.from_pretrained(name).eval().to(dev)
        self.torch, self.dev = torch, dev
        self.lo = self.hi = None

    def __call__(self, rgb, smooth=0.85):
        inp = self.proc(images=rgb, return_tensors="pt").to(self.dev)
        with self.torch.no_grad():
            d = self.m(**inp).predicted_depth
        d = self.torch.nn.functional.interpolate(d.unsqueeze(1), size=rgb.shape[:2], mode="bicubic", align_corners=False)[0, 0].cpu().numpy()
        lo, hi = np.percentile(d, 1), np.percentile(d, 99)
        # running range: avoids the frame-to-frame flicker of per-frame normalisation
        self.lo = lo if self.lo is None else smooth * self.lo + (1 - smooth) * lo
        self.hi = hi if self.hi is None else smooth * self.hi + (1 - smooth) * hi
        return np.clip((d - self.lo) / max(1e-6, self.hi - self.lo), 0, 1)   # 1 = near


def mode_depth():
    dm = Depth()
    enc = writer(W, H, "gray16le" if JOB.get("deep") else "gray")
    prev = None
    for i, f in enumerate(reader()):
        d = dm(f)
        prev = d if prev is None else 0.6 * d + 0.4 * prev
        o = (prev * 65535).astype("<u2") if JOB.get("deep") else (prev * 255).astype(np.uint8)
        enc.stdin.write(o.tobytes())
        progress(i)
    enc.stdin.close(); enc.wait()
    say("DONE")


def mode_stereo():
    dm = Depth()
    layout = JOB.get("layout", "sbs")
    strength = float(JOB.get("strength", 3.0)) / 100.0
    conv = float(JOB.get("convergence", 0.5))
    ow, oh = (W * 2, H) if layout == "sbs" else (W, H * 2)
    enc = writer(ow, oh)
    xs = np.tile(np.arange(W, dtype=np.float32), (H, 1))
    ys = np.tile(np.arange(H, dtype=np.float32)[:, None], (1, W))
    prev = None
    for i, f in enumerate(reader()):
        d = dm(f)
        prev = d if prev is None else 0.6 * d + 0.4 * prev
        disp = (prev - conv) * strength * W   # near objects pop out, the convergence plane stays on the screen
        disp = cv2.GaussianBlur(disp.astype(np.float32), (0, 0), 2)
        left = cv2.remap(f, xs + disp / 2, ys, cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)
        right = cv2.remap(f, xs - disp / 2, ys, cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)
        o = np.hstack([left, right]) if layout == "sbs" else np.vstack([left, right])
        enc.stdin.write(o.tobytes())
        progress(i)
    enc.stdin.close(); enc.wait()
    say("DONE")


# ---------------------------------------------------------------- 4.2: one object - SAM 2, ProPainter, LaMa
def sam2_masks(frames_dir, n, box, dev, torch):
    """Masks of the object in every frame: SAM 2.1 video predictor, started from the box on frame 0. Long videos are
    done in windows of 150 frames, each one started from the last mask of the previous one (bounded memory)."""
    root = JOB.get("sam2_dir", "")
    ckpt = JOB.get("sam2", "")
    if not os.path.isdir(root) or not os.path.isfile(ckpt):
        say("ERROR SAM 2 is not installed: AI Models > SAM 2"); sys.exit(2)
    sys.path.insert(0, root)
    from sam2.build_sam import build_sam2_video_predictor
    pred = build_sam2_video_predictor("configs/sam2.1/sam2.1_hiera_b+.yaml", ckpt, device=dev)
    say("LOG SAM 2.1 Hiera Base+ on %s" % dev)
    names = sorted(os.listdir(frames_dir))
    win = int(JOB.get("sam_window", 150))
    masks = [None] * n
    seed_mask = None
    x, y, w, h = [float(v) for v in box]
    amp = torch.autocast("cuda", dtype=torch.bfloat16) if dev.type == "cuda" and torch.cuda.is_bf16_supported() else None
    for s0 in range(0, n, win - 1 if win > 1 else 1):
        s1 = min(n, s0 + win)
        wd = os.path.join(JOB["tmp"], "samwin")
        os.makedirs(wd, exist_ok=True)
        for f in os.listdir(wd): os.remove(os.path.join(wd, f))
        for k in range(s0, s1):
            src = os.path.join(frames_dir, names[k]); dst = os.path.join(wd, "%05d.jpg" % (k - s0))
            try: os.link(src, dst)
            except Exception:
                import shutil; shutil.copyfile(src, dst)
        ctx = amp if amp is not None else _Null()
        with torch.inference_mode(), ctx:
            st = pred.init_state(video_path=wd, offload_video_to_cpu=True, offload_state_to_cpu=dev.type != "cuda")
            if seed_mask is None:
                pred.add_new_points_or_box(st, frame_idx=0, obj_id=1, box=np.array([x, y, x + w, y + h], np.float32))
            else:
                pred.add_new_mask(st, frame_idx=0, obj_id=1, mask=seed_mask)
            for fi, ids, logits in pred.propagate_in_video(st):
                m = (logits[0, 0] > 0).cpu().numpy()
                masks[s0 + fi] = m
                say("PROGRESS %.4f" % (0.05 + 0.40 * (s0 + fi + 1) / n))
            pred.reset_state(st)
        seed_mask = masks[s1 - 1]
        if s1 >= n: break
        if seed_mask is None or not seed_mask.any():
            say("LOG the object left the picture at frame %d" % s1)
            for k in range(s1, n): masks[k] = np.zeros_like(masks[0])
            break
    return [m if m is not None else np.zeros((H, W), bool) for m in masks]


class _Null:
    def __enter__(self): return self
    def __exit__(self, *a): return False


def dilate(m, px):
    if px <= 0: return m
    k = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * px + 1, 2 * px + 1))
    return cv2.dilate(m.astype(np.uint8), k) > 0


def lama_fill(img, mask, torch, dev):
    """LaMa (big-lama, Suvorov et al., Apache-2.0, TorchScript of Sanster/lama-cleaner): fills the masked area of a
    picture. Big pictures are processed at 2048 px at most and only the filled area is put back at full size."""
    path = JOB.get("lama", "")
    if not os.path.isfile(path):
        say("ERROR LaMa is not installed: AI Models > LaMa"); sys.exit(2)
    net = torch.jit.load(path, map_location=dev).eval()
    h, w = img.shape[:2]
    k = min(1.0, 2048.0 / max(h, w))
    sw, sh = max(8, int(round(w * k / 8)) * 8), max(8, int(round(h * k / 8)) * 8)
    im = cv2.resize(img, (sw, sh), interpolation=cv2.INTER_AREA) if (sw, sh) != (w, h) else img
    mk = cv2.resize(mask.astype(np.uint8) * 255, (sw, sh), interpolation=cv2.INTER_NEAREST) if (sw, sh) != (w, h) else mask.astype(np.uint8) * 255
    x = torch.from_numpy(im).to(dev).permute(2, 0, 1).float().div(255)[None]
    m = torch.from_numpy((mk > 127).astype(np.float32)).to(dev)[None, None]
    with torch.no_grad():
        y = net(x, m)[0].permute(1, 2, 0).clamp(0, 1).cpu().numpy()
    y = (y * 255 + 0.5).astype(np.uint8)
    if (sw, sh) != (w, h): y = cv2.resize(y, (w, h), interpolation=cv2.INTER_CUBIC)
    a = cv2.GaussianBlur(mask.astype(np.float32), (0, 0), 1.5)[..., None]
    return (y * a + img * (1 - a)).astype(np.uint8)


def propainter_fill(frames_dir, masks, torch):
    """ProPainter (Zhou et al., ICCV 2023, S-Lab licence 1.0, non-commercial): the video is filled by propagating the
    pixels of the other frames along the completed optical flow, then a transformer fills what is never visible.
    Processed in chunks of 80 frames at 960 px at most; only the masked area is put back at full resolution."""
    root = JOB.get("propainter_dir", "")
    if not os.path.isfile(os.path.join(root, "inference_propainter.py")):
        say("ERROR ProPainter is not installed: AI Models > ProPainter"); sys.exit(2)
    import subprocess, shutil
    names = sorted(os.listdir(frames_dir))
    n = len(names)
    k = min(1.0, float(JOB.get("pp_max", 960)) / max(W, H))
    pw, ph = max(16, int(W * k) // 8 * 8), max(16, int(H * k) // 8 * 8)
    chunk = int(JOB.get("pp_chunk", 80))
    out = [None] * n
    cuda = torch.cuda.is_available()
    for c0 in range(0, n, chunk):
        c1 = min(n, c0 + chunk)
        if not any(masks[i].any() for i in range(c0, c1)):
            continue
        cd = os.path.join(JOB["tmp"], "pp_%05d" % c0); fd = os.path.join(cd, "f"); md = os.path.join(cd, "m"); od = os.path.join(cd, "o")
        for d in (fd, md): os.makedirs(d, exist_ok=True)
        for i in range(c0, c1):
            shutil.copyfile(os.path.join(frames_dir, names[i]), os.path.join(fd, "%05d.jpg" % (i - c0)))
            cv2.imwrite(os.path.join(md, "%05d.png" % (i - c0)), dilate(masks[i], 2).astype(np.uint8) * 255)
        cmd = [sys.executable, "-u", "inference_propainter.py", "-i", fd, "-m", md, "-o", od, "--width", str(pw), "--height", str(ph),
               "--save_frames", "--subvideo_length", str(chunk), "--mask_dilation", str(int(JOB.get("dilate", 6)))]
        if cuda: cmd.append("--fp16")
        r = subprocess.run(cmd, cwd=root, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        res = os.path.join(od, "f", "frames")
        if r.returncode != 0 or not os.path.isdir(res):
            tail = r.stdout.decode("utf-8", "replace").strip().splitlines()[-3:]
            say("ERROR ProPainter failed: " + " | ".join(tail)); sys.exit(3)
        for i in range(c0, c1):
            p = os.path.join(res, "%04d.png" % (i - c0))
            out[i] = cv2.cvtColor(cv2.imread(p), cv2.COLOR_BGR2RGB) if os.path.isfile(p) else None
        shutil.rmtree(cd, ignore_errors=True)
        say("PROGRESS %.4f" % (0.45 + 0.45 * c1 / n))
    return out


def mode_object():
    torch, dev = torch_device()
    if torch is None:
        say("ERROR PyTorch is not installed in the AI runtime"); sys.exit(2)
    action = JOB.get("action", "remove")
    tmp = JOB["tmp"]; fdir = os.path.join(tmp, "frames"); os.makedirs(fdir, exist_ok=True)
    n = 0
    for f in reader():
        cv2.imwrite(os.path.join(fdir, "%06d.jpg" % n), cv2.cvtColor(f, cv2.COLOR_RGB2BGR), [cv2.IMWRITE_JPEG_QUALITY, 97])
        n += 1
        if n % 20 == 0: say("PROGRESS %.4f" % (0.05 * n / FRAMES))
    if n == 0:
        say("ERROR no frame could be read"); sys.exit(2)
    say("LOG %d frames, object box %s" % (n, JOB["box"]))
    masks = sam2_masks(fdir, n, JOB["box"], dev, torch)
    if dev.type == "cuda": torch.cuda.empty_cache()
    found = sum(1 for m in masks if m.any())
    say("LOG object found in %d / %d frames" % (found, n))
    names = sorted(os.listdir(fdir))
    grow = int(JOB.get("dilate", 6))
    filled = None
    if action == "remove":
        if n == 1:
            img = cv2.cvtColor(cv2.imread(os.path.join(fdir, names[0])), cv2.COLOR_BGR2RGB)
            filled = [lama_fill(img, dilate(masks[0], grow), torch, dev)]
            say("LOG LaMa: picture filled")
        else:
            filled = propainter_fill(fdir, masks, torch)
    rgba = action == "cutout"
    enc = writer(W, H, "rgba" if rgba else ("gray" if action == "mask" else "rgb24"))
    for i in range(n):
        f = cv2.cvtColor(cv2.imread(os.path.join(fdir, names[i])), cv2.COLOR_BGR2RGB)
        m = masks[i]
        if action == "mask":
            o = (m.astype(np.uint8) * 255)
        elif action == "cutout":
            a = cv2.GaussianBlur(m.astype(np.float32), (0, 0), 1.0)
            o = np.dstack([f, (a * 255).astype(np.uint8)])
        elif action in ("blur", "pixel"):
            mm = dilate(m, grow)
            if action == "pixel":
                kk = max(6, min(W, H) // 60)
                fx = cv2.resize(cv2.resize(f, (max(1, W // kk), max(1, H // kk)), interpolation=cv2.INTER_LINEAR), (W, H), interpolation=cv2.INTER_NEAREST)
            else:
                fx = cv2.GaussianBlur(f, (0, 0), max(6, min(W, H) / 40))
            a = cv2.GaussianBlur(mm.astype(np.float32), (0, 0), 2.0)[..., None]
            o = (fx * a + f * (1 - a)).astype(np.uint8)
        else:   # remove: the filled pixels only where the (grown, feathered) mask is
            g = filled[i] if filled is not None else None
            if g is None:
                o = f
            else:
                if g.shape[:2] != (H, W): g = cv2.resize(g, (W, H), interpolation=cv2.INTER_CUBIC)
                a = cv2.GaussianBlur(dilate(m, grow + 2).astype(np.float32), (0, 0), 2.0)[..., None]
                o = (g * a + f * (1 - a)).astype(np.uint8)
        enc.stdin.write(np.ascontiguousarray(o).tobytes())
        if i % 10 == 0: say("PROGRESS %.4f" % (0.9 + 0.1 * (i + 1) / n))
    enc.stdin.close(); enc.wait()
    say("DONE %d" % n)


if __name__ == "__main__":
    m = JOB["mode"]
    if cv2 is None and m != "depth":
        say("ERROR OpenCV is not installed: AI Models > Vision tools"); sys.exit(2)
    t0 = time.time()
    {"reframe": mode_reframe, "blur": mode_blur, "track": mode_track, "matte": mode_matte, "depth": mode_depth, "stereo": mode_stereo,
     "object": mode_object}[m]()
    say("LOG %.1f s" % (time.time() - t0))
