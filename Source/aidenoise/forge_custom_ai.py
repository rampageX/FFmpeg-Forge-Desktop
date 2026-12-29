# FFmpeg Forge - "Python / ONNX AI": runs a model imported by the user on raw RGB24 frames (stdin -> stdout).
#   python -u forge_custom_ai.py -w W -h H -model FILE [-device cuda|cpu] [-precision fp16|fp32] [-tile 0] [-keep 0|1] [-probe]
# Supported model files:
#   .onnx                                  ONNX Runtime (CUDA if available, else CPU). NCHW or NHWC, RGB, values 0..1.
#   .pth .pt .ckpt .safetensors .bin       PyTorch image models, loaded by spandrel (ESRGAN, SwinIR, HAT, DAT, SPAN, SCUNet,
#                                          NAFNet, Restormer, Compact, OmniSR, ... any architecture spandrel knows).
#   .py                                    your own Python script:
#        SCALE = 2                         (optional) output scale
#        def load(device): return model    (option A) a torch.nn.Module: NCHW float RGB 0..1 in, NCHW out (tiled for you)
#        def process(img): return img      (option B) HxWx3 uint8 RGB numpy in, HxWx3 numpy out (uint8, or float 0..1)
#        def load_seq(device): return f   (option C, 4.2: temporal models such as BasicVSR++ / RealBasicVSR) f gets a clip
#                                          1,T,3,H,W float RGB 0..1 and returns 1,T,3,H*s,W*s. CLIP = frames per clip (20),
#                                          CONTEXT = frames of context on each side (4); FFmpeg Forge streams the video in
#                                          overlapping clips and tiles big frames.
# -probe: loads the model, runs it once on a small picture and prints "FORGE_SCALE <s>" (output / input size).
import argparse, importlib.util, math, os, sys, threading, queue, time

def log(msg):
    sys.stderr.write("ForgeAI " + msg + "\n"); sys.stderr.flush()

def main():
    ap = argparse.ArgumentParser(add_help=False)
    ap.add_argument("-w", type=int, default=64)
    ap.add_argument("-h", type=int, default=64)
    ap.add_argument("-model", required=True)
    ap.add_argument("-device", default="cuda")
    ap.add_argument("-precision", default="fp16")
    ap.add_argument("-tile", type=int, default=0)
    ap.add_argument("-keep", type=int, default=0)
    ap.add_argument("-probe", action="store_true")
    ap.add_argument("-ow", type=int, default=0)       # exact output size (the model result is resampled to it)
    ap.add_argument("-oh", type=int, default=0)
    a = ap.parse_args()

    real_out = sys.stdout.buffer
    sys.stdout = open(os.devnull, "w")             # whatever the model code prints never reaches the frame stream
    import warnings; warnings.filterwarnings("ignore")
    import numpy as np
    import torch
    import torch.nn.functional as F

    path = a.model
    ext = os.path.splitext(path)[1].lower()
    cuda = a.device == "cuda" and torch.cuda.is_available()
    dev = "cuda" if cuda else "cpu"
    if a.device == "cuda" and not cuda: log("no CUDA GPU available: running on the CPU (slow)")
    if cuda:
        torch.backends.cudnn.benchmark = True
        torch.backends.cuda.matmul.allow_tf32 = True
        torch.backends.cudnn.allow_tf32 = True
    else:
        torch.set_num_threads(max(1, os.cpu_count() or 1))

    fixed = None            # fixed model input size (h, w) for ONNX models with static dimensions
    kind = ""
    run_t = None            # callable: float tensor B,3,h,w (0..1, on dev) -> tensor B,3,h*s,w*s
    run_np = None           # callable: uint8 HxWx3 -> numpy HxW'x3 (whole frame, no tiling)
    run_seq = None          # callable: float tensor 1,T,3,h,w -> 1,T,3,h*s,w*s (temporal models)
    seq_clip, seq_ctx = 20, 4
    mem_px = 0.5e6          # pixels per pass (tiling budget)

    if ext == ".onnx":
        try:
            import forge_gpu_engine as fge                 # 5.0: TensorRT / CUDA / ROCm / DirectML / OpenVINO, best first
            sess, _ = fge.session(path, a.device == "cuda")
        except ImportError: log("onnxruntime is not installed: click \"Install AI runtime\" in FFmpeg Forge"); sys.exit(3)
        used = sess.get_providers()[0]
        inp = sess.get_inputs()[0]; outn = sess.get_outputs()[0].name
        shp = list(inp.shape)
        nhwc = len(shp) == 4 and (shp[3] == 3 or shp[3] == 1) and shp[1] not in (1, 3)
        half = "float16" in inp.type
        hh, ww = (shp[1], shp[2]) if nhwc else (shp[2], shp[3])
        if isinstance(hh, int) and isinstance(ww, int) and hh > 0 and ww > 0: fixed = (hh, ww)
        bfix = shp[0] if isinstance(shp[0], int) and shp[0] > 0 else None
        def onnx_run(x):
            outs = []
            for i in range(x.shape[0]) if bfix == 1 else [None]:
                xi = x if i is None else x[i:i + 1]
                xn = xi.permute(0, 2, 3, 1) if nhwc else xi
                xn = xn.detach().to("cpu", torch.float16 if half else torch.float32).contiguous().numpy()
                y = sess.run([outn], {inp.name: xn})[0]
                y = torch.from_numpy(np.ascontiguousarray(y)).float()
                if nhwc: y = y.permute(0, 3, 1, 2)
                outs.append(y)
            return torch.cat(outs, 0).to(x.device)
        def onnx_pad(x):        # 2027.0: many networks only take multiples of 8 or 16: the picture is completed, then cut
            h, w = x.shape[2:]
            if fixed or (h % 16 == 0 and w % 16 == 0): return onnx_run(x)
            H2, W2 = (h + 15) // 16 * 16, (w + 15) // 16 * 16; y = onnx_run(F.pad(x, (0, W2 - w, 0, H2 - h), mode="replicate")); return y[:, :, :int(round(y.shape[2] * h / H2)), :int(round(y.shape[3] * w / W2))]
        run_t = onnx_pad
        kind = "ONNX (%s%s)" % (used.replace("ExecutionProvider", ""), ", fp16" if half else "")
        mem_px = 1.0e6 if used != "CPUExecutionProvider" else 0.4e6
    elif ext == ".py":
        spec = importlib.util.spec_from_file_location("forge_user_model", path)
        mod = importlib.util.module_from_spec(spec)
        sys.path.insert(0, os.path.dirname(os.path.abspath(path)))
        spec.loader.exec_module(mod)
        if hasattr(mod, "setup"): mod.setup(dev)
        if hasattr(mod, "load_seq"):
            seq_net = mod.load_seq(dev)
            seq_dtype = torch.float16 if (cuda and a.precision == "fp16" and getattr(mod, "HALF", False)) else torch.float32
            if seq_dtype == torch.float16 and hasattr(seq_net, "net"):
                try: seq_net.net.half()
                except Exception: seq_dtype = torch.float32
            seq_clip = max(2, int(getattr(mod, "CLIP", 20)))
            seq_ctx = max(0, int(getattr(mod, "CONTEXT", 4)))
            def seq_call(x5):
                with torch.inference_mode():
                    return seq_net(x5.to(seq_dtype)).float()
            run_seq = seq_call
            kind = "Python script (temporal, clips of %d frames, %s)" % (seq_clip, "fp16" if seq_dtype == torch.float16 else "fp32")
            mem_px = getattr(mod, "PIXELS_PER_PASS", 0.25e6)
        elif hasattr(mod, "load"):
            net = mod.load(dev)
            if hasattr(net, "eval"): net = net.eval()
            dtype = torch.float16 if (cuda and a.precision == "fp16" and getattr(mod, "HALF", True)) else torch.float32
            try: net = net.to(dev, dtype=dtype)
            except Exception: dtype = torch.float32
            def py_run(x):
                with torch.inference_mode():
                    return net(x.to(dtype)).float()
            run_t = py_run
            kind = "Python script (torch module, %s)" % ("fp16" if dtype == torch.float16 else "fp32")
            mem_px = getattr(mod, "PIXELS_PER_PASS", 0.5e6)
        elif hasattr(mod, "process"):
            def np_run(img):
                y = mod.process(img)
                y = np.asarray(y)
                if y.dtype != np.uint8: y = (np.clip(y.astype(np.float32), 0, 1) * 255.0 + 0.5).astype(np.uint8)
                if y.ndim == 2: y = np.stack([y] * 3, -1)
                return np.ascontiguousarray(y[:, :, :3])
            run_np = np_run
            kind = "Python script (process)"
        else:
            log("the script must define load(device) or process(img)"); sys.exit(3)
    else:
        # 2027.0: forge_omdb_arch (spandrel + the architectures of OpenModelDB it does not know, grey / RGBA models, several frames)
        try: import spandrel, forge_omdb_arch as omdb
        except ImportError: log("spandrel is not installed: click \"Install AI runtime\" in FFmpeg Forge"); sys.exit(3)
        desc = omdb.load(path); net = omdb.Rgb(desc).eval()
        if cuda and a.precision == "fp16":
            dtype = torch.float16 if desc.half else (torch.bfloat16 if desc.bf16 and torch.cuda.is_bf16_supported() else torch.float32)
        else:
            dtype = torch.float32
        net = net.to(dev, dtype=dtype)
        if dtype != torch.float32:
            with torch.inference_mode(): ok = torch.isfinite(net(torch.rand(*((1, 3, 64, 64) if desc.frames == 1 else (1, 3, desc.frames, 64, 64)), device=dev, dtype=dtype))).all().item()
            if not ok: dtype = torch.float32; net = net.float()
        def sp_run(x):
            with torch.inference_mode():
                return net(x.to(dtype)).float()
        if desc.frames == 1: run_t = sp_run
        else:
            seq_clip, seq_ctx, nf = 12, desc.frames // 2, desc.frames
            def seq_run(x5):
                T = x5.shape[1]; return torch.stack([sp_run(torch.stack([x5[:, min(T - 1, max(0, t + k - nf // 2))] for k in range(nf)], 2)) for t in range(T)], 1)
            run_seq = seq_run
        kind = "%s ×%d (PyTorch, %s)" % (desc.name, desc.scale, {torch.float16: "fp16", torch.bfloat16: "bf16"}.get(dtype, "fp32"))
        light = desc.name in ("SPAN", "Compact", "RealESRGAN Compact", "SRVGG (RealESRGAN Compact)", "RealCUGAN", "ESRGAN", "RealPLKSR", "PLKSR", "SuperUltraCompact", "MoSR", "EDSR", "SRResNet")
        mem_px = 1.0e6 if light else 0.25e6

    if cuda:
        vram = torch.cuda.get_device_properties(0).total_memory / 2 ** 30
        mem_px = mem_px * max(0.25, vram / 12.0)

    # ---- scale of the model (output / input) from a small test picture ----
    def probe_scale():
        if run_seq is not None:
            y = run_seq(torch.rand(1, 3, 3, 64, 64, device=dev))
            return y.shape[3] / 64.0
        if run_np is not None:
            t = np.zeros((32, 32, 3), np.uint8); t[8:24, 8:24] = 200
            y = run_np(t); return y.shape[0] / 32.0
        ph, pw = fixed if fixed else (64, 64)
        y = run_t(torch.rand(1, 3, ph, pw, device=dev))
        return y.shape[2] / float(ph)
    s = probe_scale()
    S = int(round(s)) if abs(s - round(s)) < 0.02 else s
    if a.probe:
        real_out.write(("FORGE_SCALE %s\n" % S).encode()); real_out.flush()
        return

    W, H = a.w, a.h
    OW, OH = (W, H) if a.keep else (int(round(W * S)), int(round(H * S)))
    if a.ow > 0 and a.oh > 0: OW, OH = a.ow, a.oh
    fsize = W * H * 3

    # ---- tiled processing (fixed-size tiles for static ONNX models), blended with linear ramps ----
    state = {"tile": a.tile if a.tile > 0 else (0 if W * H <= mem_px else int(math.sqrt(mem_px)))}
    if fixed: state["tile"] = -1
    OV = 16
    def run_frame(x):                              # x: 1,3,H,W float 0..1 -> 1,3,OH',OW'
        th, tw = (fixed if fixed else ((state["tile"], state["tile"]) if state["tile"] > 0 else (H, W)))
        if not fixed and th >= H and tw >= W:
            return run_t(x)
        th, tw = min(th, H) if not fixed else th, min(tw, W) if not fixed else tw
        pad_h, pad_w = max(0, th - H), max(0, tw - W)
        xp = F.pad(x, (0, pad_w, 0, pad_h), mode="replicate") if (pad_h or pad_w) else x
        Hp, Wp = xp.shape[2], xp.shape[3]
        def starts(n, t):
            if n <= t: return [0]
            st = list(range(0, n - t, max(1, t - OV))); st.append(n - t); return st
        sc = S
        out = None; wsum = None
        for y0 in starts(Hp, th):
            for x0 in starts(Wp, tw):
                o = run_t(xp[:, :, y0:y0 + th, x0:x0 + tw])
                if out is None:
                    out = torch.zeros((1, o.shape[1], int(round(Hp * sc)), int(round(Wp * sc))), device=o.device)
                    wsum = torch.zeros((1, 1, out.shape[2], out.shape[3]), device=o.device)
                oh, ow = o.shape[2], o.shape[3]
                ry = torch.ones(oh, device=o.device); rx = torch.ones(ow, device=o.device)
                ov = int(OV * sc)
                if ov > 1:
                    ramp = torch.linspace(0.05, 1.0, ov, device=o.device)
                    if y0 > 0: ry[:ov] = ramp
                    if y0 + th < Hp: ry[-ov:] = ramp.flip(0)
                    if x0 > 0: rx[:ov] = ramp
                    if x0 + tw < Wp: rx[-ov:] = ramp.flip(0)
                wgt = (ry[:, None] * rx[None, :])[None, None]
                Y0, X0 = int(round(y0 * sc)), int(round(x0 * sc))
                out[:, :, Y0:Y0 + oh, X0:X0 + ow] += o * wgt
                wsum[:, :, Y0:Y0 + oh, X0:X0 + ow] += wgt
        out = out / wsum.clamp_min(1e-4)
        return out[:, :, :int(round(H * sc)), :int(round(W * sc))]

    def process(buf):
        if run_np is not None:
            img = np.frombuffer(buf, np.uint8).reshape(H, W, 3)
            y = run_np(img)
            if y.shape[0] != OH or y.shape[1] != OW:
                t = torch.from_numpy(y).permute(2, 0, 1)[None].float() / 255.0
                t = F.interpolate(t, size=(OH, OW), mode="bicubic", align_corners=False, antialias=True)
                y = (t[0].permute(1, 2, 0).clamp(0, 1) * 255.0 + 0.5).to(torch.uint8).numpy()
            return y.tobytes()
        x = torch.from_numpy(np.frombuffer(bytearray(buf), np.uint8).reshape(H, W, 3)).to(dev).permute(2, 0, 1)[None].float() / 255.0
        while True:
            try:
                y = run_frame(x); break
            except RuntimeError as e:
                if "out of memory" not in str(e).lower() or fixed: raise
                if cuda: torch.cuda.empty_cache()
                t = state["tile"] if state["tile"] > 0 else max(H, W)
                if t <= 96: raise
                state["tile"] = max(96, t // 2)
                log("GPU memory full: tiles of %d px" % state["tile"])
        y = y[:, :3]
        if y.shape[2] != OH or y.shape[3] != OW:
            y = F.interpolate(y, size=(OH, OW), mode="bicubic", align_corners=False, antialias=True)
        return (y[0].permute(1, 2, 0).clamp(0, 1) * 255.0 + 0.5).to(torch.uint8).cpu().numpy().tobytes()

    if run_seq is not None:
        if state["tile"] == 0 and W * H > mem_px * 4: state["tile"] = int(math.sqrt(mem_px * 4))
        log("device %s | %s | %s | %dx%d -> %dx%d%s" % (dev, torch.cuda.get_device_name(0) if cuda else "CPU", kind, W, H, OW, OH,
            " | tiles %d" % state["tile"] if state["tile"] > 0 else ""))
        run_temporal(run_seq, seq_clip, seq_ctx, state, W, H, OW, OH, S, fsize, dev, cuda, real_out, torch, F, np)
        return

    log("device %s | %s | %s | %dx%d -> %dx%d%s" % (dev, torch.cuda.get_device_name(0) if cuda else "CPU", kind, W, H, OW, OH,
        " | tiles %dx%d" % fixed if fixed else (" | tiles %d" % state["tile"] if state["tile"] > 0 else "")))

    inq, outq = queue.Queue(maxsize=6), queue.Queue(maxsize=6)
    stdin = sys.stdin.buffer
    def reader():
        try:
            while True:
                b = stdin.read(fsize)
                if not b or len(b) < fsize: break
                inq.put(b)
        finally:
            inq.put(None)
    def writer():
        while True:
            it = outq.get()
            if it is None: break
            real_out.write(it)
        real_out.flush()
    threading.Thread(target=reader, daemon=True).start()
    tw_ = threading.Thread(target=writer, daemon=True); tw_.start()
    n = 0; t0 = time.time()
    with torch.inference_mode():
        while True:
            b = inq.get()
            if b is None: break
            outq.put(process(b))
            n += 1
            if n == 1 or n % 25 == 0: log("frame %d | %.2f fps" % (n, n / max(1e-3, time.time() - t0)))
    outq.put(None); tw_.join()
    log("done | %d frames | %.2f fps" % (n, n / max(1e-3, time.time() - t0)))

def run_temporal(run_seq, clip, ctx, state, W, H, OW, OH, S, fsize, dev, cuda, real_out, torch, F, np):
    """Temporal models: the video is read in clips of `clip` frames with `ctx` frames of context on each side (the context
    frames are processed but only the clip's own frames are written), tiled in space when the frames are big."""
    stdin = sys.stdin.buffer
    frames = []                 # decoded frames still needed (uint8 tensors on the CPU), frames[0] = frame number `base`
    base = 0; done = 0; eof = False; t0 = time.time()
    OV = 16

    def read_one():
        b = stdin.read(fsize)
        if not b or len(b) < fsize: return None
        return torch.from_numpy(np.frombuffer(bytearray(b), np.uint8).reshape(H, W, 3)).permute(2, 0, 1)

    def run_tiles(x5):
        tile = state["tile"]
        if tile <= 0 or (tile >= H and tile >= W): return run_seq(x5)
        th, tw = min(tile, H), min(tile, W)
        def starts(n, t):
            if n <= t: return [0]
            st = list(range(0, n - t, max(1, t - 2 * OV))); st.append(n - t); return st
        out = None; wsum = None; sc = S
        for y0 in starts(H, th):
            for x0 in starts(W, tw):
                o = run_seq(x5[:, :, :, y0:y0 + th, x0:x0 + tw])
                if out is None:
                    out = torch.zeros((1, o.shape[1], 3, int(round(H * sc)), int(round(W * sc))), device=o.device)
                    wsum = torch.zeros((1, 1, 1, out.shape[3], out.shape[4]), device=o.device)
                oh, ow = o.shape[3], o.shape[4]
                ry = torch.ones(oh, device=o.device); rx = torch.ones(ow, device=o.device)
                ov = int(OV * sc)
                if ov > 1:
                    ramp = torch.linspace(0.05, 1.0, ov, device=o.device)
                    if y0 > 0: ry[:ov] = ramp
                    if y0 + th < H: ry[-ov:] = ramp.flip(0)
                    if x0 > 0: rx[:ov] = ramp
                    if x0 + tw < W: rx[-ov:] = ramp.flip(0)
                wgt = (ry[:, None] * rx[None, :])[None, None, None]
                Y0, X0 = int(round(y0 * sc)), int(round(x0 * sc))
                out[:, :, :, Y0:Y0 + oh, X0:X0 + ow] += o[:, :, :3] * wgt
                wsum[:, :, :, Y0:Y0 + oh, X0:X0 + ow] += wgt
        return out / wsum.clamp_min(1e-4)

    while True:
        # fill: the clip [done, done+clip) plus ctx frames after it
        while not eof and base + len(frames) < done + clip + ctx:
            f = read_one()
            if f is None: eof = True
            else: frames.append(f)
        total = base + len(frames)
        if done >= total: break
        end = min(done + clip, total)
        a0 = max(base, done - ctx); a1 = min(total, end + ctx)
        if a1 - a0 < 2 and a0 > base: a0 -= 1          # the networks need at least 2 frames
        x5 = torch.stack(frames[a0 - base:a1 - base], 0).to(dev).float().div(255.0)[None]
        if x5.shape[1] < 2: x5 = torch.cat([x5, x5], 1)
        while True:
            try:
                with torch.inference_mode():
                    y = run_tiles(x5)
                break
            except RuntimeError as e:
                if "out of memory" not in str(e).lower(): raise
                if cuda: torch.cuda.empty_cache()
                t = state["tile"] if state["tile"] > 0 else max(H, W)
                if t <= 64: raise
                state["tile"] = max(64, t // 2)
                log("GPU memory full: tiles of %d px" % state["tile"])
        for i in range(done, end):
            o = y[0, i - a0, :3][None]
            if o.shape[2] != OH or o.shape[3] != OW:
                o = F.interpolate(o, size=(OH, OW), mode="bicubic", align_corners=False, antialias=True)
            real_out.write((o[0].permute(1, 2, 0).clamp(0, 1) * 255.0 + 0.5).to(torch.uint8).cpu().numpy().tobytes())
        real_out.flush()
        prev = done; done = end
        log("frame %d | %.2f fps" % (done, done / max(1e-3, time.time() - t0)))
        # keep only the context frames the next clip needs
        keep_from = max(base, done - ctx)
        frames = frames[keep_from - base:]; base = keep_from
        if cuda: torch.cuda.empty_cache()
    log("done | %d frames | %.2f fps" % (done, done / max(1e-3, time.time() - t0)))


if __name__ == "__main__":
    main()
