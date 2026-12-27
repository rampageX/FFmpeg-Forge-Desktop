# FFmpeg Forge 4.2 - Restoration Studio 2.0: AI treatments run by the Python / ONNX AI engine (forge_custom_ai.py).
# Written by FFmpeg Forge into models\custom; the settings below are filled in by FFmpeg Forge.
#   COLORIZE:    black & white -> colour (Zhang, Isola, Efros, "Colorful Image Colorization", ECCV 2016, BSD-2-Clause)
#   DEBLUR:      AI deblur - Restormer motion deblurring (Zamir et al., CVPR 2022, MIT), tiled
#   FACES:       'codeformer' (S-Lab License 1.0, non-commercial) or 'gfpgan' (Apache-2.0), faces found by facexlib (MIT)
#   FACE_TRACK:  face tracking restoration - each face is followed from frame to frame: its landmarks are smoothed
#                (steadier alignment) and its restored picture is blended over time (no flicker of the restored face)
#   CONSISTENCY: temporal consistency, 0 = off .. 1 = strong: the result of the previous frame, moved along the optical
#                flow of the source (OpenCV DIS), is blended where the source did not change - less frame-to-frame
#                flicker of the AI treatments; scene cuts and moving / uncovered areas are left as they are
#   IDENTITY:    Forge Face Preserve (5.0), 0 = off .. 1 = strictest: the shape and the colours of the original face are kept, the model
#                only gives the fine detail; the result is compared with the original by a face recognition network (SFace, Apache-2.0,
#                OpenCV Zoo) and the original is mixed back in until both are the same person for the network
# process(img): one frame, HxWx3 uint8 RGB -> HxWx3 uint8 RGB.
import os, threading
import numpy as np
import torch
import torch.nn as nn
import cv2

COLORIZE = False
FACES = None
DEBLUR = False
FACE_TRACK = False
IDENTITY = 0.0
CONSISTENCY = 0.0

WEIGHTS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "restore-weights")
_dev = torch.device("cpu")
_lock = threading.Lock()
_color = None
_face_net = None
_helper = None
_prev = None
_deblur = None
_tracks = []          # face tracking: [{"box": (x0,y0,x1,y1), "lm": landmarks 5x2, "face": restored aligned crop}]
_cons = None          # temporal consistency: (previous source grey, previous result)


class ECCVGenerator(nn.Module):
    """Colorization network of Zhang et al. (ECCV 2016), same layout as the official 'colorizers' package."""
    def __init__(self):
        super().__init__()
        def block(cin, cout, n, last_stride=1, dil=1):
            layers = []
            for i in range(n):
                s = last_stride if i == n - 1 else 1
                layers += [nn.Conv2d(cin if i == 0 else cout, cout, 3, stride=s, padding=dil, dilation=dil, bias=True), nn.ReLU(True)]
            layers += [nn.BatchNorm2d(cout)]
            return nn.Sequential(*layers)
        self.model1 = block(1, 64, 2, 2)
        self.model2 = block(64, 128, 2, 2)
        self.model3 = block(128, 256, 3, 2)
        self.model4 = block(256, 512, 3)
        self.model5 = block(512, 512, 3, 1, 2)
        self.model6 = block(512, 512, 3, 1, 2)
        self.model7 = block(512, 512, 3)
        self.model8 = nn.Sequential(nn.ConvTranspose2d(512, 256, 4, stride=2, padding=1, bias=True), nn.ReLU(True),
                                    nn.Conv2d(256, 256, 3, padding=1, bias=True), nn.ReLU(True),
                                    nn.Conv2d(256, 256, 3, padding=1, bias=True), nn.ReLU(True),
                                    nn.Conv2d(256, 313, 1, bias=True))
        self.softmax = nn.Softmax(dim=1)
        self.model_out = nn.Conv2d(313, 2, 1, bias=False)
        self.upsample4 = nn.Upsample(scale_factor=4, mode="bilinear")

    def forward(self, l):
        x = (l - 50.0) / 100.0
        for m in (self.model1, self.model2, self.model3, self.model4, self.model5, self.model6, self.model7, self.model8):
            x = m(x)
        return self.upsample4(self.model_out(self.softmax(x))) * 110.0


def _weights(name, url):
    p = os.path.join(WEIGHTS, name)
    if not os.path.exists(p):
        os.makedirs(WEIGHTS, exist_ok=True)
        torch.hub.download_url_to_file(url, p)
    return p


def setup(dev):
    global _dev, _color, _face_net, _helper
    _dev = dev
    if COLORIZE:
        net = ECCVGenerator()
        sd = torch.load(_weights("colorization_release_v2-9b330a0b.pth", "https://colorizers.s3.us-east-2.amazonaws.com/colorization_release_v2-9b330a0b.pth"), map_location="cpu")
        net.load_state_dict(sd)
        _color = net.eval().to(dev)
    if DEBLUR:
        global _deblur
        import spandrel, spandrel_extra_arches
        spandrel_extra_arches.install()
        d = spandrel.ModelLoader(device=dev).load_from_file(os.path.join(WEIGHTS, "restormer_motion_deblurring.pth"))
        _deblur = d.model.eval()
    if FACES:
        import spandrel
        if FACES == "codeformer":
            import spandrel_extra_arches
            spandrel_extra_arches.install()
            path = _weights("codeformer.pth", "https://github.com/sczhou/CodeFormer/releases/download/v0.1.0/codeformer.pth")
        else:
            path = _weights("GFPGANv1.4.pth", "https://github.com/TencentARC/GFPGAN/releases/download/v1.3.0/GFPGANv1.4.pth")
        _face_net = spandrel.ModelLoader(device=dev).load_from_file(path)
        _face_net.model.eval()
        from facexlib.utils.face_restoration_helper import FaceRestoreHelper
        _helper = FaceRestoreHelper(1, face_size=512, crop_ratio=(1, 1), det_model="retinaface_resnet50", save_ext="png", use_parse=True, device=dev)


@torch.inference_mode()
def _colorize(rgb):
    global _prev
    f = rgb.astype(np.float32) / 255.0
    lab = cv2.cvtColor(f, cv2.COLOR_RGB2LAB)
    L = lab[:, :, 0]
    small = cv2.resize(f, (256, 256), interpolation=cv2.INTER_AREA)
    Ls = cv2.cvtColor(small, cv2.COLOR_RGB2LAB)[:, :, 0]
    ab = _color(torch.from_numpy(Ls)[None, None].to(_dev)).float()[0].cpu().numpy().transpose(1, 2, 0)
    # temporal smoothing inside a shot (less colour flicker); a new shot resets it
    if _prev is not None and _prev[0].shape == Ls.shape and float(np.mean(np.abs(_prev[0] - Ls))) < 6.0:
        ab = 0.65 * ab + 0.35 * _prev[1]
    _prev = (Ls, ab)
    ab = cv2.resize(ab, (rgb.shape[1], rgb.shape[0]), interpolation=cv2.INTER_LINEAR)
    out = cv2.cvtColor(np.dstack([L, ab]).astype(np.float32), cv2.COLOR_LAB2RGB)
    return (np.clip(out, 0, 1) * 255.0 + 0.5).astype(np.uint8)


@torch.inference_mode()
def _deblur_frame(rgb):
    """Restormer on overlapping 384 px tiles (any frame size, bounded memory), blended with linear ramps."""
    h, w = rgb.shape[:2]
    x = torch.from_numpy(rgb).to(_dev).permute(2, 0, 1).float().div(255.0)[None]
    T, OV = 384, 32
    def starts(n):
        if n <= T: return [0]
        st = list(range(0, n - T, T - OV)); st.append(n - T); return st
    out = torch.zeros_like(x); wsum = torch.zeros((1, 1, h, w), device=x.device)
    for y0 in starts(h):
        for x0 in starts(w):
            t = x[:, :, y0:y0 + T, x0:x0 + T]
            th, tw = t.shape[2], t.shape[3]
            ph, pw = (8 - th % 8) % 8, (8 - tw % 8) % 8
            tp = torch.nn.functional.pad(t, (0, pw, 0, ph), mode="reflect") if (ph or pw) else t
            o = _deblur(tp)[:, :, :th, :tw].clamp(0, 1)
            ry = torch.ones(th, device=x.device); rx = torch.ones(tw, device=x.device)
            ramp = torch.linspace(0.05, 1.0, OV, device=x.device)
            if y0 > 0: ry[:OV] = ramp
            if y0 + th < h: ry[-OV:] = ramp.flip(0)
            if x0 > 0: rx[:OV] = ramp
            if x0 + tw < w: rx[-OV:] = ramp.flip(0)
            wt = (ry[:, None] * rx[None, :])[None, None]
            out[:, :, y0:y0 + th, x0:x0 + tw] += o * wt
            wsum[:, :, y0:y0 + th, x0:x0 + tw] += wt
    y = (out / wsum.clamp_min(1e-4))[0].permute(1, 2, 0).cpu().numpy()
    return (y * 255.0 + 0.5).astype(np.uint8)


def _iou(a, b):
    ix = max(0, min(a[2], b[2]) - max(a[0], b[0])); iy = max(0, min(a[3], b[3]) - max(a[1], b[1]))
    inter = ix * iy
    u = (a[2] - a[0]) * (a[3] - a[1]) + (b[2] - b[0]) * (b[3] - b[1]) - inter
    return inter / u if u > 0 else 0.0


def _track_faces():
    """Matches the faces found in this frame with the ones of the previous frame (box overlap) and smooths their
    landmarks; returns, for every face, the index of its track (or None for a new face)."""
    global _tracks
    boxes = [tuple(float(v) for v in b[:4]) for b in _helper.det_faces]
    lms = _helper.all_landmarks_5
    used, owner = set(), []
    for i, b in enumerate(boxes):
        best, bi = 0.3, None
        for j, t in enumerate(_tracks):
            if j in used: continue
            v = _iou(b, t["box"])
            if v > best: best, bi = v, j
        owner.append(bi)
        if bi is not None:
            used.add(bi)
            # moving faces follow quickly, still faces are held steady (less jitter of the alignment)
            move = float(np.mean(np.abs(np.asarray(lms[i]) - _tracks[bi]["lm"]))) / max(1.0, b[2] - b[0])
            k = 0.35 if move < 0.02 else (0.7 if move < 0.06 else 1.0)
            lms[i] = (k * np.asarray(lms[i]) + (1 - k) * _tracks[bi]["lm"]).astype(np.float32)
    return boxes, owner


_sface = None
_id_log = [0, 0.0, 0.0]


def _embed(rgb512):
    """Face recognition vector of an aligned 512 px face (None without the network)."""
    global _sface
    if _sface is None:
        _sface = False
        try:
            import hashlib
            f = _weights("face_recognition_sface_2021dec.onnx", "https://media.githubusercontent.com/media/opencv/opencv_zoo/main/models/face_recognition_sface/face_recognition_sface_2021dec.onnx")
            if hashlib.sha256(open(f, "rb").read()).hexdigest() != "0ba9fbfa01b5270c96627c4ef784da859931e02f04419c829e83484087c34e79":
                os.remove(f); raise RuntimeError("wrong SHA-256, file deleted")
            _sface = cv2.dnn.readNetFromONNX(f)
        except Exception as e:
            print("Face Preserve: recognition network not available (%s): only the shape and colours are kept" % str(e)[:120], file=__import__("sys").stderr)
    if _sface is False: return None
    k = 0.27987; m = np.float32([[k, 0, 56.02 - k * 256.0], [0, k, 71.0 - k * 312.0]])      # FFHQ template -> 112 px recognition template
    c = cv2.warpAffine((np.clip(rgb512, 0, 1) * 255.0).astype(np.uint8), m, (112, 112), flags=cv2.INTER_AREA)
    _sface.setInput(cv2.dnn.blobFromImage(c))                  # RGB, 0..255
    v = _sface.forward().reshape(-1).astype(np.float32)
    return v / (np.linalg.norm(v) + 1e-9)


def _keep_identity(src, res):
    """src, res: aligned faces, float RGB 0..1. The low frequencies stay those of the original; the share of the restored detail goes
    down until the recognition network sees the same person."""
    low = lambda x, s: cv2.GaussianBlur(x, (0, 0), s)
    base = res + (low(src, 14.0) - low(res, 14.0)) * (0.5 + 0.5 * IDENTITY)      # shape / light / colour of the original
    a = _embed(src)
    if a is None: return np.clip(src + (base - src) * (1.0 - 0.35 * IDENTITY), 0, 1)
    want = 0.42 + 0.40 * IDENTITY; first = None
    for w in (1.0, 0.85, 0.7, 0.55, 0.4, 0.25):
        out = np.clip(src + (base - src) * w, 0, 1); sim = float(np.dot(a, _embed(out)))
        if first is None: first = sim
        if sim >= want: break
    _id_log[0] += 1; _id_log[1] += first; _id_log[2] += sim
    if _id_log[0] in (1, 25) or _id_log[0] % 500 == 0:
        print("Face Preserve: same-person score %.2f with the model alone, %.2f after (%d faces)" % (_id_log[1] / _id_log[0], _id_log[2] / _id_log[0], _id_log[0]), file=__import__("sys").stderr)
    return out


@torch.inference_mode()
def _faces(rgb):
    global _tracks
    bgr = cv2.cvtColor(rgb, cv2.COLOR_RGB2BGR)
    _helper.clean_all()
    _helper.read_image(bgr)
    n = _helper.get_face_landmarks_5(only_center_face=False, eye_dist_threshold=5)
    if not n:
        if FACE_TRACK:
            _tracks = []
        return rgb
    boxes, owner = _track_faces() if FACE_TRACK else (None, None)
    _helper.align_warp_face()
    new_tracks = []
    for i, crop in enumerate(_helper.cropped_faces):
        t = torch.from_numpy(cv2.cvtColor(crop, cv2.COLOR_BGR2RGB).astype(np.float32) / 255.0).permute(2, 0, 1)[None].to(_dev)
        out = _face_net.model(t * 2.0 - 1.0)      # CodeFormer / GFPGAN work in -1..1
        if isinstance(out, (tuple, list)):
            out = out[0]
        o = ((out[0] + 1.0) * 0.5).clamp(0, 1).permute(1, 2, 0).float().cpu().numpy()
        if IDENTITY > 0:
            o = _keep_identity(cv2.cvtColor(crop, cv2.COLOR_BGR2RGB).astype(np.float32) / 255.0, o)
        if FACE_TRACK:
            j = owner[i] if i < len(owner) else None
            if j is not None and _tracks[j].get("face") is not None and _tracks[j]["face"].shape == o.shape:
                o = 0.65 * o + 0.35 * _tracks[j]["face"]     # same face, same aligned template: blended over time
            if i < len(boxes):
                new_tracks.append({"box": boxes[i], "lm": np.asarray(_helper.all_landmarks_5[i], np.float32), "face": o})
        _helper.add_restored_face(cv2.cvtColor((o * 255.0 + 0.5).astype(np.uint8), cv2.COLOR_RGB2BGR))
    if FACE_TRACK:
        _tracks = new_tracks
    _helper.get_inverse_affine(None)
    res = _helper.paste_faces_to_input_image()
    return cv2.cvtColor(np.clip(res, 0, 255).astype(np.uint8), cv2.COLOR_BGR2RGB)


def _consistency(src, out):
    """Flow-guided temporal blending: the previous result is warped onto this frame along the optical flow of the
    source; where the warped previous source matches this source (still or well-tracked areas) the two results are
    mixed, elsewhere (motion, uncovered areas, new shot) this frame's result is kept as it is."""
    global _cons
    h, w = src.shape[:2]
    k = min(1.0, 480.0 / max(h, w))
    g = cv2.cvtColor(cv2.resize(src, (max(8, int(w * k)), max(8, int(h * k))), interpolation=cv2.INTER_AREA), cv2.COLOR_RGB2GRAY)
    if _cons is None or _cons[0].shape != g.shape or float(np.mean(cv2.absdiff(g, _cons[0]))) > 30:
        _cons = (g, out, src); return out           # first frame or scene cut
    pg, pout, psrc = _cons
    dis = cv2.DISOpticalFlow_create(cv2.DISOPTICAL_FLOW_PRESET_FAST)
    flow = dis.calc(g, pg, None)                     # for every pixel of this frame: where it was in the previous one
    flow = cv2.resize(flow, (w, h), interpolation=cv2.INTER_LINEAR) / k
    gx, gy = np.meshgrid(np.arange(w, dtype=np.float32), np.arange(h, dtype=np.float32))
    mx, my = gx + flow[..., 0], gy + flow[..., 1]
    wout = cv2.remap(pout, mx, my, cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)
    wsrc = cv2.remap(psrc, mx, my, cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)
    err = np.mean(np.abs(wsrc.astype(np.float32) - src.astype(np.float32)), axis=2)
    conf = np.clip(1.0 - err / 12.0, 0.0, 1.0)
    conf = cv2.GaussianBlur(conf, (0, 0), 2.0)[..., None]
    a = float(CONSISTENCY) * 0.6 * conf
    res = (out.astype(np.float32) * (1 - a) + wout.astype(np.float32) * a + 0.5).clip(0, 255).astype(np.uint8)
    _cons = (g, res, src)
    return res


def process(img):
    with _lock:
        src = np.ascontiguousarray(img[:, :, :3])
        out = src
        if COLORIZE and _color is not None:
            out = _colorize(out)
        if DEBLUR and _deblur is not None:
            out = _deblur_frame(out)
        if FACES and _face_net is not None:
            out = _faces(out)
        if CONSISTENCY and CONSISTENCY > 0:
            out = _consistency(src, out)
        return out
