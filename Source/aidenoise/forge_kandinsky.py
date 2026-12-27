# FFmpeg Forge 3.0.1.2 - Kandinsky Upscaler streaming helper.
# Kandinsky 6.0 Video Super-Resolution by Kandinsky Lab (github.com/kandinskylab/kandinsky-6-sr, MIT licence):
# KVAE encode -> learned latent upscaler (x2 / x4) -> 2-step distilled SR DiT (tiled) -> KVAE decode.
# The official package (kandinsky_sr) and the official Diffusers bundle are installed / downloaded by the installer;
# nothing is redistributed by FFmpeg Forge.
# Reads raw RGB24 frames on stdin and writes the upscaled RGB24 frames on stdout. The model works on clips
# (trained on 121 frames): the video is cut into clips of -chunk frames that overlap by -overlap frames, and the
# overlaps are cross-faded so the clips join without a visible jump. The frame rate is not changed.
#   python -u forge_kandinsky.py -w W -h H -s 2|2.25|4 -m REPO -chunk 121 -overlap 8 -lowvram 0|1 -device cuda:0 -cache DIR
import argparse, os, shutil, sys, time
import pathlib

# UTF-8 messages for FFmpeg Forge (a French / German Windows writes them in its ANSI code page otherwise)
try:
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass


class _Tee:
    """stderr -> FFmpeg Forge log + Kandinsky\\last_run.log (kept for troubleshooting)."""
    def __init__(self, a, path):
        self.a = a
        try: self.f = open(path, "w", encoding="utf-8", errors="replace")
        except Exception: self.f = None
    def write(self, s):
        self.a.write(s)
        if self.f:
            try: self.f.write(s); self.f.flush()
            except Exception: pass
    def flush(self):
        self.a.flush()
    def __getattr__(self, n):
        return getattr(self.a, n)


# Windows without Developer Mode / admin rights cannot create symbolic links (WinError 1314). kandinsky_sr links
# vae\kvae.safetensors to the VAE weights of the Hugging Face bundle: make a hard link instead (same folder, no
# extra disk space, no privilege needed), or copy the file as a last resort.
_symlink_to = pathlib.Path.symlink_to


def _safe_symlink_to(self, target, target_is_directory=False):
    try:
        return _symlink_to(self, target, target_is_directory)
    except OSError:
        src = str(target)
        if not os.path.isabs(src): src = os.path.join(os.path.dirname(os.path.abspath(str(self))), src)
        src = os.path.realpath(src)
        if os.path.isdir(src) or target_is_directory:
            shutil.copytree(src, str(self))
            return None
        try:
            os.link(src, str(self))
        except OSError:
            shutil.copyfile(src, str(self))
        return None


pathlib.Path.symlink_to = _safe_symlink_to


def log(msg):
    sys.stderr.write("ForgeKD " + msg + "\n"); sys.stderr.flush()


def main():
    ap = argparse.ArgumentParser(add_help=False)
    ap.add_argument("-w", type=int, required=True)
    ap.add_argument("-h", type=int, required=True)
    ap.add_argument("-s", type=float, default=2.0)
    ap.add_argument("-m", default="kandinskylab/Kandinsky-6.0-VSR-2.0-distilled2steps-Diffusers")
    ap.add_argument("-chunk", type=int, default=121)
    ap.add_argument("-overlap", type=int, default=8)
    ap.add_argument("-lowvram", type=int, default=0)
    ap.add_argument("-device", default="cuda:0")
    ap.add_argument("-seed", type=int, default=42)
    ap.add_argument("-cache", default="")
    a = ap.parse_args()
    sys.stderr = _Tee(sys.stderr, os.path.join(os.path.dirname(os.path.abspath(__file__)), "last_run.log"))
    log("FFmpeg Forge Kandinsky helper, Python %s on %s" % (sys.version.split()[0], sys.platform))
    if a.cache:                              # Hugging Face cache inside FFmpeg Forge's Kandinsky folder
        os.environ["HF_HOME"] = a.cache
        os.environ.setdefault("HF_HUB_DISABLE_SYMLINKS_WARNING", "1")
    if a.s not in (2.0, 2.25, 4.0): log("unsupported scale %g (Kandinsky: x2, x2.25 or x4)" % a.s); sys.exit(2)
    real_out = sys.stdout.buffer
    sys.stdout = open(os.devnull, "w")      # the package logs to stdout: keep the frame pipe clean

    import numpy as np, torch
    try:
        import torch._dynamo
        torch._dynamo.config.suppress_errors = True      # a kernel that cannot be compiled runs uncompiled instead of failing
    except Exception:
        pass
    if not torch.cuda.is_available() and os.environ.get("FORGE_KD_TEST") != "1": log("error: Kandinsky Upscaler needs an NVIDIA GPU with CUDA"); sys.exit(3)
    try:
        from loguru import logger as _lg
        _lg.remove(); _lg.add(lambda m: sys.stderr.write("ForgeKD " + str(m)), level="INFO", format="{message}")
    except Exception:
        pass
    from kandinsky_sr.pipeline.config import SRConfig
    from kandinsky_sr.pipeline.factory import load_sr_pipeline
    from kandinsky_sr.pipeline.components import scale_factor_for
    from kandinsky_sr.pipeline.warmup import warmup, compile_vae_decode, clip_base_resolution

    W, H = a.w, a.h
    OW, OH = int(round(W * a.s)), int(round(H * a.s))
    # clip length 1 + 8k (the model's frame alignment), overlap smaller than the clip
    L = max(9, 1 + 8 * ((a.chunk - 1) // 8))
    O = max(0, min(a.overlap, (L - 1) // 2))
    try:
        import kandinsky_sr.pipeline.config as _cfg
        nabla = "cutedsl"
        try:
            import flash_attn.cute  # noqa: F401
        except Exception:
            nabla = "flex"
        kw = dict(enabled=True, checkpoint_path=a.m, resolution_scale=a.s, device=a.device, seed=a.seed, nabla=nabla,
                  vae_backend="split", tiles_batch_size=1)
        if a.lowvram:
            kw.update(vae_backend="torch", decode_spatial_splits=2, decode_segment_frames=8)
        cfg = SRConfig(**kw)
    except Exception as ex:
        log("error: bad configuration: %s" % ex); sys.exit(2)

    t0 = time.time()
    log("loading %s (x%g, clips of %d frames, overlap %d, %s)..." % (a.m, a.s, L, O, "low VRAM" if a.lowvram else "normal VRAM"))
    pipe = load_sr_pipeline(cfg, a.device, force=True, resolution_scale=a.s)
    warmup(pipe.dit, scale_factor_for(pipe), a.device)
    try:
        compile_vae_decode(pipe, a.device, bases=[clip_base_resolution(pipe, (H, W))])
    except Exception as ex:
        log("VAE pre-compile skipped: %s" % ex)
    log("model ready in %.0f s on %s" % (time.time() - t0, torch.cuda.get_device_name(0) if torch.cuda.is_available() else "CPU (test)"))

    fsize = W * H * 3
    stdin = sys.stdin.buffer

    def read_frame():
        buf = stdin.read(fsize)
        while buf is not None and 0 < len(buf) < fsize:
            more = stdin.read(fsize - len(buf))
            if not more: break
            buf += more
        if not buf or len(buf) < fsize: return None
        return np.frombuffer(buf, dtype=np.uint8).reshape(H, W, 3)

    def upscale(frames):
        n = len(frames)
        t = 1 + 8 * ((n - 1 + 7) // 8)                      # pad to 1 + 8k by repeating the last frame
        clip = frames + [frames[-1]] * (t - n)
        x = torch.from_numpy(np.stack(clip)).permute(0, 3, 1, 2).contiguous()     # T, C, H, W uint8
        with torch.inference_mode():
            out = pipe(video=x, seed=a.seed).frames[0]
        if out.ndim == 4 and out.shape[0] in (1, 3) and out.shape[1] == t: out = out.permute(1, 2, 3, 0)    # C,T,H,W
        elif out.ndim == 4 and out.shape[1] in (1, 3): out = out.permute(0, 2, 3, 1)                         # T,C,H,W
        out = out[:n]
        if out.shape[1] != OH or out.shape[2] != OW:      # exact size W*s x H*s for the pipe
            import torch.nn.functional as F
            out = F.interpolate(out.permute(0, 3, 1, 2).float(), size=(OH, OW), mode="bicubic", align_corners=False)
            out = out.round().clamp(0, 255).to(torch.uint8).permute(0, 2, 3, 1)
        return out          # T, H', W', 3 uint8 (GPU or CPU)

    written, t1 = 0, time.time()
    pending = None          # last O output frames of the previous clip (float, for the cross-fade)
    buf = []
    eof = False
    clips = 0
    while not eof:
        while len(buf) < L:
            f = read_frame()
            if f is None: eof = True; break
            buf.append(f)
        if not buf: break
        if pending is not None and len(buf) <= O: break      # only the overlap is left: already written
        out = upscale(buf)
        clips += 1
        n = out.shape[0]
        start = 0
        if pending is not None:
            k = min(O, n, pending.shape[0])
            if k > 0:
                w = torch.linspace(1.0 / (k + 1), k / (k + 1), k, device=out.device).view(k, 1, 1, 1)
                mix = (pending[:k].to(out.device) * (1 - w) + out[:k].float() * w).round().clamp(0, 255).to(torch.uint8)
                for i in range(k): real_out.write(mix[i].cpu().numpy().tobytes())
                written += k
            start = k
        keep = O if not eof else 0
        end = max(start, n - keep)
        for i in range(start, end):
            real_out.write(out[i].contiguous().cpu().numpy().tobytes())
        written += end - start
        pending = out[end:].float() if keep > 0 and end < n else None
        log("%d frames, %.2f fps (clip %d)" % (written, written / max(1e-6, time.time() - t1), clips))
        buf = buf[len(buf) - O:] if (not eof and O > 0) else []
        del out
        if torch.cuda.is_available(): torch.cuda.empty_cache()
    if pending is not None:
        for i in range(pending.shape[0]): real_out.write(pending[i].round().clamp(0, 255).to(torch.uint8).cpu().numpy().tobytes())
        written += pending.shape[0]
    real_out.flush()
    log("done: %d frames in %.1f s" % (written, time.time() - t0))


if __name__ == "__main__":
    try:
        main()
    except Exception as ex:
        import traceback; traceback.print_exc()
        msg = str(ex)
        if "out of memory" in msg.lower(): log("error: the GPU ran out of memory: choose \"Low VRAM\", a shorter clip length or a lower input resolution")
        log("error: %s" % msg); sys.exit(1)
