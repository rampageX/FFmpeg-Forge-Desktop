# FFmpeg Forge 4.3 - Kandinsky ImageSR 2.0 for the Explorer menu (right-click > FFmpeg Forge > format > size > model).
# Kandinsky ImageSR 2.0 by Kandinsky Lab (github.com/kandinskylab/kandinsky-image-sr, MIT; FLUX.1-schnell VAE, Apache-2.0):
# a one-step diffusion transformer (about 4B parameters, no text prompt) for x1 enhancement and x2 / x4 super-resolution,
# tiled internally (1024-pixel output tiles, Hann-blended). The official package (kandinsky_image_sr) and the official
# Hugging Face bundle are installed by install_kandinsky_imagesr.bat; nothing is redistributed by FFmpeg Forge.
# Reads raw RGB24 frames on stdin and writes the result (exactly W*S x H*S) as raw RGB24 on stdout, like the other
# AI helpers. Pictures: one frame. Videos: frame by frame with the same seed for every frame (less flicker).
#   python -u forge_kandinsky_imagesr.py -w W -h H -s 1|2|4 -creativity 0..8 -root DIR [-device cuda] [-lowvram auto|0|1]
#   python -u forge_kandinsky_imagesr.py -root DIR -probe        (installer check: one small picture through the model)
import argparse, os, sys, time

try:
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

REPO = "kandinskylab/Kandinsky-ImageSR-2.0"
REVISION = "44f95143faaac940723baba66e82ad01e8f0cba7"      # the BF16 release revision named by the official README


def say(msg):
    sys.stderr.write("ForgeKDSR " + msg + "\n")
    sys.stderr.flush()


def read_exact(stream, n):
    buf = bytearray()
    while len(buf) < n:
        b = stream.read(n - len(buf))
        if not b:
            return None if not buf else bytes(buf)
        buf += b
    return bytes(buf)


def load(root, device, lowvram):
    os.environ.setdefault("HF_HOME", os.path.join(root, "hf"))
    os.environ["HF_HUB_OFFLINE"] = "1"                    # everything was downloaded by the installer
    os.environ.setdefault("HF_HUB_DISABLE_TELEMETRY", "1")
    import torch
    from kandinsky_image_sr import KandinskyImageSRPipeline
    from kandinsky_image_sr.attention import AttentionBackend, inference_options

    dev = torch.device(device)
    if dev.type == "cuda" and not torch.cuda.is_available():
        raise RuntimeError("no NVIDIA GPU with CUDA was found: Kandinsky ImageSR 2.0 needs an NVIDIA GPU (8 GB of video memory or more)")
    dtype, _ = inference_options(dev, AttentionBackend.NATIVE)   # BF16, or FP16 on GPUs without BF16 (RTX 20xx)
    vram = torch.cuda.get_device_properties(dev).total_memory / 2 ** 30 if dev.type == "cuda" else 0
    if lowvram == "auto":
        lowvram = "1" if 0 < vram < 12.5 else "0"
    t0 = time.time()
    pipe = KandinskyImageSRPipeline.from_pretrained(REPO, revision=REVISION, dtype=dtype)
    if lowvram == "1" and dev.type == "cuda":
        pipe.enable_model_cpu_offload(device=dev)          # transformer and VAE moved to the GPU only while they work
    else:
        pipe = pipe.to(dev)
    try:
        pipe.enable_acceleration()                         # fused kernels when Triton is there, the same weights otherwise
    except Exception:
        pass
    say("Kandinsky ImageSR 2.0 loaded in %.0f s (%s, %s%s, %.1f GB VRAM)" % (
        time.time() - t0, torch.cuda.get_device_name(dev) if dev.type == "cuda" else "CPU",
        str(dtype).replace("torch.", ""), ", low-VRAM offload" if lowvram == "1" else "", vram))
    return pipe


def run_frame(pipe, rgb, w, h, scale, creativity, seed):
    import numpy as np
    import torch
    torch.manual_seed(seed)
    arr = np.frombuffer(rgb, dtype=np.uint8).reshape(h, w, 3)
    with torch.inference_mode():
        out = pipe(arr.copy(), upscale_factor=scale, creativity=creativity, output_type="pt").images
    out = out[0] if out.ndim == 4 else out                 # (3, H, W) float 0..1
    out = (out.clamp(0, 1) * 255.0 + 0.5).to(torch.uint8).permute(1, 2, 0).contiguous().cpu().numpy()
    if out.shape[0] != h * scale or out.shape[1] != w * scale:
        raise RuntimeError("unexpected output size %dx%d (expected %dx%d)" % (out.shape[1], out.shape[0], w * scale, h * scale))
    return out.tobytes()


def main():
    ap = argparse.ArgumentParser(add_help=False)
    ap.add_argument("-w", type=int, default=0)
    ap.add_argument("-h", type=int, default=0)
    ap.add_argument("-s", type=int, default=4, choices=[1, 2, 4])
    ap.add_argument("-creativity", type=int, default=4)
    ap.add_argument("-root", default=os.path.dirname(os.path.abspath(__file__)))
    ap.add_argument("-device", default="cuda")
    ap.add_argument("-lowvram", default="auto", choices=["auto", "0", "1"])
    ap.add_argument("-seed", type=int, default=0)
    ap.add_argument("-probe", action="store_true")
    a = ap.parse_args()
    creativity = max(0, min(8, a.creativity))

    pipe = load(a.root, a.device, a.lowvram)

    if a.probe:
        import numpy as np
        w = h = 64
        yy, xx = np.mgrid[0:h, 0:w]
        img = np.stack([xx * 4, yy * 4, (xx + yy) * 2], -1).clip(0, 255).astype(np.uint8)
        t = time.time()
        out = run_frame(pipe, img.tobytes(), w, h, 4, 4, 0)
        print("FORGE_KDSR_OK %dx%d -> %dx%d in %.1f s" % (w, h, w * 4, h * 4, time.time() - t))
        print("Kandinsky ImageSR 2.0 (%s @ %s)" % (REPO, REVISION))
        return 0 if len(out) == w * 4 * h * 4 * 3 else 3

    if a.w < 8 or a.h < 8:
        raise RuntimeError("-w and -h are required")
    n = a.w * a.h * 3
    out_stream = sys.stdout.buffer
    frames, t0 = 0, time.time()
    say("x%d, creativity %d, %dx%d -> %dx%d" % (a.s, creativity, a.w, a.h, a.w * a.s, a.h * a.s))
    while True:
        rgb = read_exact(sys.stdin.buffer, n)
        if rgb is None:
            break
        if len(rgb) < n:
            say("incomplete last frame ignored")
            break
        out_stream.write(run_frame(pipe, rgb, a.w, a.h, a.s, creativity, a.seed))
        out_stream.flush()
        frames += 1
        if frames == 1 or frames % 10 == 0:
            el = time.time() - t0
            say("frame %d (%.2f s per frame)" % (frames, el / frames))
    say("done: %d frame(s) in %.0f s" % (frames, time.time() - t0))
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except BrokenPipeError:
        sys.exit(0)
    except Exception as e:
        msg = str(e)
        if "out of memory" in msg.lower():
            msg = "the graphics card ran out of video memory (" + msg.splitlines()[0] + "): choose a smaller size or x2 instead of x4"
        say("ERROR " + msg)
        sys.exit(2)
