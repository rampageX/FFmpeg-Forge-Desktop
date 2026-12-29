# FFmpeg Forge 5.1 - "LTX 2.5 CQ Enhancer": the CQ Video and Image Enhancer LoRAs (CQdesign, huggingface.co/CQdesign/
# LTX-2.5-CQ-Video-and-Image-Enhancer-LoRAs) on Lightricks' LTX-2.5 22B, run by WanGP (github.com/deepbeepmeep/WanGP).
# Same settings as the author's workflows: LTX-2.5 Dev + the distilled LoRA at 0.5 (WanGP adds it for this sampler), CQ LoRA at 1.0,
# the source as IC-LoRA guide at strength 1, 8 distilled steps, Euler ancestral, CFG 1, empty prompt, convolution VAE,
# short side 720 at 30 fps for videos, long side 1920 and a single frame for pictures.
#   raw RGB24 frames (W x H) on stdin -> raw RGB24 frames (OW x OH) on stdout, one for one.
# Videos are cut at the scene changes (like the author's scene-splitting workflow): one WanGP task per scene, with 153-frame
# windows inside. The frames keep their own rhythm: they are only labelled 30 fps for the model, none is dropped or doubled.
# Lines "ForgeCQ status ..." on stderr are shown by FFmpeg Forge.
import argparse, os, shutil, subprocess, sys, tempfile, time

try:
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

MODEL = "ltx2_25_22B"
SAMPLER = "distilled_8_steps_ancestral"
PHASES = {"encoding_text": "preparing", "inference": "computing", "inference_stage_1": "computing", "inference_stage_2": "computing",
          "decoding": "decoding", "downloading_output": "saving"}
WINDOW, OVERLAP = 153, 17            # frames per window (the author's length), frames carried to the next one
MAX_SCENE = 561                      # longest WanGP task: 4 windows; a longer scene continues in another task
JOIN = 8                             # frames shared by two tasks of one scene: colour match and short blend
MIN_FRAMES = 17
BUDGET = 1920 * 1088                 # WanGP refuses larger sizes in one pass, for pictures too


def say(msg):
    sys.stderr.write("ForgeCQ " + msg + "\n")
    sys.stderr.flush()


def read_exact(stream, n):
    buf = bytearray()
    while len(buf) < n:
        b = stream.read(n - len(buf))
        if not b:
            return None
        buf += b
    return bytes(buf)


def working_size(w, h, short, long_side, budget):
    """Even size the model works at (before the padding to multiples of 64)."""
    k = long_side / max(w, h) if long_side else short / min(w, h)
    while True:
        gw, gh = max(64, int(round(w * k / 2)) * 2), max(64, int(round(h * k / 2)) * 2)
        if not budget or ((gw + 63) // 64 * 64) * ((gh + 63) // 64 * 64) <= budget or max(gw, gh) <= 128:
            return gw, gh
        k *= 0.98


def length_for(n):
    """LTX lengths are 8k + 1 frames."""
    return (max(n, MIN_FRAMES) - 2) // 8 * 8 + 9


def no_memory(err):
    """Out of memory, in PyTorch's words or in WanGP's ("unsufficient VRAM")."""
    low = err.lower()
    return "out of memory" in low or "unsufficient" in low


def to_frames(t):
    """WanGP's returned tensor -> uint8 array T H W 3."""
    if t is None:
        return None
    import torch
    if isinstance(t, (list, tuple)):
        t = t[0]
    if not torch.is_tensor(t):
        return None
    if t.ndim == 3:
        t = t.unsqueeze(1) if t.shape[0] in (3, 4) else t.unsqueeze(0)
    if t.ndim != 4:
        return None
    if t.shape[0] in (3, 4) and t.shape[-1] not in (3, 4):
        t = t.permute(1, 2, 3, 0)
    elif t.shape[1] in (3, 4) and t.shape[-1] not in (3, 4):
        t = t.permute(0, 2, 3, 1)
    if t.shape[-1] not in (3, 4):
        return None
    if t.dtype != torch.uint8:
        t = t.float().clamp(-1, 1).add(1).mul(127.5).round().to(torch.uint8)
    return t[..., :3].contiguous().cpu().numpy()


class Engine:
    def __init__(self, a):
        self.a = a
        self.root = os.path.abspath(a.wangp)
        for f in (os.path.join(self.root, "wgp.py"), os.path.join(self.root, "shared", "api.py")):
            if not os.path.isfile(f):
                raise RuntimeError("WanGP was not found in " + self.root)
        if not os.path.isfile(a.lora):
            raise RuntimeError("the LoRA file is missing: " + a.lora)
        self.session = None
        self.window = WINDOW
        self.single = None                  # WanGP's own minimum length, when it was lowered for a picture
        self.label = ""

    def start(self):
        if self.session:
            return
        say("status Starting WanGP")
        os.chdir(self.root)
        if self.root not in sys.path:
            sys.path.insert(0, self.root)
        from shared.api import init
        self.session = init(root=self.root, output_dir=self.a.tmp, cli_args=["--attention", self.a.attention, "--profile", str(self.a.profile)],
                            console_output=True, console_isatty=False)
        md = self.session.get_model_def(MODEL)
        if not md:
            raise RuntimeError("this WanGP does not know LTX 2.5 Dev (" + MODEL + "): reinstall WanGP from FFmpeg Forge (AI Models > LTX 2.5 Upscale)")
        if SAMPLER not in [c[1] if isinstance(c, (list, tuple)) else c for c in (md.get("sample_solvers") or [])]:
            raise RuntimeError("this WanGP is too old for the CQ Enhancer (no Euler ancestral sampler for LTX 2.5): reinstall WanGP from FFmpeg Forge (AI Models > LTX 2.5 Upscale)")
        # the LoRA works without a prompt, WanGP refuses an empty one unless the model says it is optional
        self.prompt = "."
        try:
            self.define("prompt_optional", True)
            self.prompt = ""
            if self.a.picture:      # one image like the author's workflow (WanGP would compute 17 and keep the first)
                self.single = self.define("frames_minimum", 1)
        except Exception:
            pass

    def define(self, key, value):
        md = self.session._ensure_runtime().module.get_model_def(MODEL)
        old = md.get(key)
        md[key] = value
        return old

    def settings(self, guide, gw, gh, frames):
        s = {
            "model_type": MODEL, "prompt": self.prompt, "negative_prompt": "", "resolution": "%dx%d" % (gw, gh),
            "num_inference_steps": 8, "sample_solver": SAMPLER, "guidance_scale": 1.0, "guidance_phases": 1,
            "video_prompt_type": "VG", "image_prompt_type": "", "audio_prompt_type": "", "denoising_strength": 1.0, "masking_strength": 0,
            "prompt_enhancer": "", "seed": self.a.seed, "activated_loras": [os.path.abspath(self.a.lora)], "loras_multipliers": "1",
            "_api": {"return_media": True},
        }
        if self.a.picture:
            s.update(image_mode=1, image_guide=guide, batch_size=1, min_frames_if_references=1)
        else:
            s.update(video_guide=guide, video_length=frames, force_fps="control", sliding_window_size=self.window, sliding_window_overlap=OVERLAP)
        return s

    def run(self, guide, gw, gh, frames):
        self.start()
        eng = self

        class Callbacks:
            last = 0

            def on_progress(self, p):
                try:
                    if time.time() - self.last < 1:
                        return
                    self.last = time.time()
                    phase = (p.phase or p.status or "").strip()
                    if phase == "loading_model":      # WanGP says 10 % from the first download to the end of the loading
                        if not eng.downloading:
                            sys.stderr.write("FORGE_LOADING\n")
                        return
                    phase = PHASES.get(phase, phase)
                    if getattr(p, "window_index", None) and getattr(p, "window_count", None) and p.window_count > 1:
                        phase += " (part %d/%d)" % (p.window_index, p.window_count)
                    say("status %s%s %d %%" % (eng.label, phase, int(p.progress or 0)))
                except Exception:
                    pass

            def on_stream(self, line):
                pass

            def on_error(self, error):
                say("error " + str(getattr(error, "message", error)))

        while True:
            res = self.watch(self.session.submit_task(self.settings(guide, gw, gh, frames), callbacks=Callbacks()))
            if res.success:
                break
            err = "; ".join(str(e) for e in res.errors) or "WanGP stopped without a message"
            if no_memory(err) and not self.a.picture and self.window > 65:
                self.window = 97 if self.window > 97 else 65
                say("status Not enough video memory: trying again with %d frames at a time" % self.window)
                continue
            if self.single and not no_memory(err):
                say("a single image was refused (%s): trying again with %d" % (err.splitlines()[0][:200], self.single))
                self.define("frames_minimum", self.single)
                self.single = None
                continue
            raise RuntimeError(err)
        for art in getattr(res, "artifacts", None) or ():
            f = to_frames(getattr(art, "video_tensor_uint8", None))
            if f is not None:
                self.clean(res)
                return f
        files = [f for f in res.generated_files if os.path.isfile(f)]
        if not files:
            raise RuntimeError("WanGP did not return a result")
        f = self.decode(files[0])
        self.clean(res)
        return f

    downloading = False

    def watch(self, job):
        """Waits for the task and tells FFmpeg Forge what WanGP is downloading: file, bytes, total, speed."""
        while not job.done:
            try:
                d = self.session._state["gen"].get("download_progress")
                self.downloading = bool(d and d.get("completed"))
                if self.downloading:
                    sys.stderr.write("FORGE_DOWNLOAD %d %d %d %s\n" % (d["completed"], d.get("total") or 0, d.get("speed") or 0, d.get("filename") or "model"))
                    sys.stderr.flush()
            except Exception:
                pass
            time.sleep(0.7)
        return job.result()

    def clean(self, res):
        for f in res.generated_files or []:
            try:
                os.remove(f)
            except OSError:
                pass

    def decode(self, path):
        import cv2
        import numpy as np
        if os.path.splitext(path)[1].lower() in (".png", ".jpg", ".jpeg", ".webp"):
            return cv2.imdecode(np.fromfile(path, np.uint8), cv2.IMREAD_COLOR)[None, :, :, ::-1]
        cap, out = cv2.VideoCapture(path), []
        while True:
            ok, fr = cap.read()
            if not ok:
                break
            out.append(fr[:, :, ::-1])
        cap.release()
        if not out:
            raise RuntimeError("the result of WanGP could not be read: " + path)
        return np.stack(out)


def main():
    ap = argparse.ArgumentParser(add_help=False)
    ap.add_argument("-w", type=int, required=True)
    ap.add_argument("-h", type=int, required=True)
    ap.add_argument("-ow", type=int, required=True)
    ap.add_argument("-oh", type=int, required=True)
    ap.add_argument("-short", type=int, default=720)
    ap.add_argument("-long", type=int, default=1920)
    ap.add_argument("-picture", action="store_true")
    ap.add_argument("-wangp", required=True)
    ap.add_argument("-lora", required=True)
    ap.add_argument("-tmp", required=True)
    ap.add_argument("-ffmpeg", default="ffmpeg")
    ap.add_argument("-profile", default="4")
    ap.add_argument("-attention", default="sdpa")
    ap.add_argument("-seed", type=int, default=1123584371)
    a = ap.parse_args()

    if os.name == "nt":
        import msvcrt
        for fd in (0, 1):
            msvcrt.setmode(fd, os.O_BINARY)
    # stdout carries the frames only: everything the libraries print goes to stderr, even from C code
    frames_in = os.fdopen(os.dup(0), "rb", buffering=1 << 20)
    frames_out = os.fdopen(os.dup(1), "wb", buffering=1 << 20)
    os.dup2(2, 1)
    nul = os.open(os.devnull, os.O_RDONLY)
    os.dup2(nul, 0)
    sys.stdout = sys.stderr
    a.wangp, a.lora, base = os.path.abspath(a.wangp), os.path.abspath(a.lora), os.path.abspath(a.tmp)
    # WanGP calls "ffmpeg": FFmpeg Forge's own one first
    if os.path.dirname(a.ffmpeg):
        os.environ["PATH"] = os.path.dirname(os.path.abspath(a.ffmpeg)) + os.pathsep + os.environ.get("PATH", "")

    import cv2
    import numpy as np
    os.makedirs(base, exist_ok=True)
    for d in os.listdir(base):          # left by a conversion that was stopped
        p = os.path.join(base, d)
        try:
            if time.time() - os.path.getmtime(p) > 12 * 3600:
                shutil.rmtree(p, ignore_errors=True)
        except OSError:
            pass
    a.tmp = tempfile.mkdtemp(prefix="cq_", dir=base)
    gw, gh = working_size(a.w, a.h, a.short, a.long if a.picture else 0, BUDGET)
    pw, ph = (gw + 63) // 64 * 64, (gh + 63) // 64 * 64
    engine = Engine(a)
    say("%dx%d -> model %dx%d -> %dx%d, %s, LoRA %s" % (a.w, a.h, gw, gh, a.ow, a.oh, "picture" if a.picture else "video", os.path.basename(a.lora)))

    def fit(img, w, h):
        if img.shape[1] == w and img.shape[0] == h:
            return img
        shrink = w * h < img.shape[1] * img.shape[0]
        return cv2.resize(img, (w, h), interpolation=cv2.INTER_AREA if shrink else cv2.INTER_LANCZOS4)

    def prepare(raw):
        img = fit(np.frombuffer(raw, np.uint8).reshape(a.h, a.w, 3), gw, gh)
        return cv2.copyMakeBorder(img, 0, ph - gh, 0, pw - gw, cv2.BORDER_REFLECT_101) if (pw, ph) != (gw, gh) else img

    def result_frame(img):
        if img.shape[1] != pw or img.shape[0] != ph:
            img = fit(img, pw, ph)
        return img[:gh, :gw]

    def emit(img):
        frames_out.write(np.ascontiguousarray(fit(img, a.ow, a.oh)).tobytes())

    size = a.w * a.h * 3
    try:
        if a.picture:
            raw = read_exact(frames_in, size)
            if raw is None:
                raise RuntimeError("no picture was received")
            guide = os.path.join(a.tmp, "guide.png")
            ok, png = cv2.imencode(".png", prepare(raw)[:, :, ::-1])
            png.tofile(guide)
            emit(result_frame(engine.run(guide, pw, ph, 1)[0]))
            frames_out.flush()
            say("done: 1 picture")
            return 0

        done = scene = 0
        prev_small, calm = None, 4.0
        carry_in, carry_out = [], []         # guide / result of the last JOIN frames, when a scene goes on in another task
        nxt = read_exact(frames_in, size)
        nxt = prepare(nxt) if nxt is not None else None
        while nxt is not None:
            # one scene (or the next part of a long one) -> a near-lossless clip labelled 30 fps
            scene += 1
            guide = os.path.join(a.tmp, "scene%05d.mp4" % scene)
            enc = subprocess.Popen([a.ffmpeg, "-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", "%dx%d" % (pw, ph),
                                    "-framerate", "30", "-i", "-", "-vf", "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p", "-c:v", "libx264", "-preset", "veryfast",
                                    "-crf", "4", "-color_primaries", "bt709", "-color_trc", "bt709", "-colorspace", "bt709", guide], stdin=subprocess.PIPE)
            skip = len(carry_in)
            for f in carry_in:
                enc.stdin.write(f.tobytes())
            n, cut, last, tail = skip, False, None, []
            while nxt is not None:
                small = cv2.resize(nxt, (64, 36), interpolation=cv2.INTER_AREA).astype(np.int16)
                diff = 0.0 if prev_small is None else float(np.abs(small - prev_small).mean())
                if n - skip >= 9 and diff > 24 and diff > 3 * calm:
                    cut, prev_small, calm = True, None, 4.0
                    break
                if n >= MAX_SCENE:
                    break
                calm = 0.9 * calm + 0.1 * diff
                prev_small, last = small, nxt
                enc.stdin.write(nxt.tobytes())
                tail = (tail + [nxt])[-JOIN:]
                n += 1
                raw = read_exact(frames_in, size)
                nxt = prepare(raw) if raw is not None else None
            total = length_for(n)
            for _ in range(total - n):
                enc.stdin.write(last.tobytes())
            enc.stdin.close()
            if enc.wait() != 0:
                raise RuntimeError("FFmpeg could not write " + guide)
            engine.label = "Scene %d (images %d to %d): " % (scene, done + 1, done + n - skip)
            say("status " + engine.label + "starting")
            t0 = time.time()
            res = engine.run(guide, pw, ph, total)
            try:
                os.remove(guide)
            except OSError:
                pass
            if len(res) < n:
                say("WanGP returned %d frames instead of %d: the last one is repeated" % (len(res), n))
            out = lambda i: result_frame(res[min(i, len(res) - 1)])
            gain = None
            if skip:
                # same picture on both sides of the join: the colours of the new part follow the previous one
                new = np.mean([out(i).reshape(-1, 3).mean(0) for i in range(skip)], 0)
                old = np.mean([f.reshape(-1, 3).mean(0) for f in carry_out], 0)
                gain = np.clip(old - new, -12, 12)
                gain = None if np.abs(gain).max() < 0.4 else np.clip(np.arange(256)[None, :, None] + gain[None, None, :], 0, 255).round().astype(np.uint8)
            get = lambda i: out(i) if gain is None else cv2.LUT(np.ascontiguousarray(out(i)), gain)
            for i in range(skip):            # the frames that were held back: from the previous part to the new one
                t = (i + 1) / (skip + 1.0)
                emit(cv2.addWeighted(np.ascontiguousarray(carry_out[i]), 1 - t, np.ascontiguousarray(get(i)), t, 0))
            more = nxt is not None and not cut
            stop = n - (JOIN if more else 0)
            for i in range(skip, stop):
                emit(get(i))
            carry_in = tail if more else []
            carry_out = [get(i).copy() for i in range(stop, n)] if more else []
            frames_out.flush()
            done += n - skip
            say("%d images done (%.1f s per image)" % (done, (time.time() - t0) / max(1, n - skip)))
        if done == 0:
            raise RuntimeError("no picture was received")
        say("done: %d images, %d scene(s)" % (done, scene))
        return 0
    finally:
        os.chdir(base)
        shutil.rmtree(a.tmp, ignore_errors=True)


if __name__ == "__main__":
    code = 1
    try:
        code = main()
    except BrokenPipeError:
        code = 0
    except Exception as e:
        import traceback
        traceback.print_exc()
        msg = str(e)
        low = msg.lower()
        if no_memory(msg):
            msg = "there is not enough video memory or memory (close the other programs, then try again). The LTX 2.5 model needs a powerful NVIDIA card (16 GB or more advised). " + msg.splitlines()[0]
        elif "no nvidia" in low or "cuda" in low and ("not available" in low or "driver" in low):
            msg = "WanGP cannot use an NVIDIA card on this computer: " + msg.splitlines()[0]
        say("ERROR " + msg)
        code = 2
    sys.stderr.flush()
    os._exit(code)          # WanGP leaves threads running
