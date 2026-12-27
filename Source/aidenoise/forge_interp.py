# FFmpeg Forge 4.2 - AI frame interpolation x2 for Restoration > Interpolation, run in the AI runtime (PyTorch).
#   python -u forge_interp.py -i <frames in> -o <frames out> -model film|gmfss|gmfss_base [-device cuda|cpu] [-scale 1.0]
# Reads the PNG frames 00000001.png... of -i and writes twice as many to -o (each frame, then the frame half-way to the
# next one; the last frame is repeated), like RIFE.
#   film       FILM (Reda et al., Google, ECCV 2022, Apache-2.0): TorchScript export of the official "Style" network by
#              dajes/frame-interpolation-pytorch (Apache-2.0). Large motion, natural footage.
#   gmfss      GMFSS Fortuna union model (98mxr / Tohrusky, MIT), packaged by HolyWu (vsgmfss_fortuna, MIT): best on
#              anime and cartoons. Its CUDA "softsplat" kernel is replaced by an equivalent pure PyTorch version.
# Scene cuts are not interpolated (the frame is repeated) so no ghost picture appears between two shots.
import argparse, glob, os, sys, time, types


def log(m):
    sys.stderr.write("ForgeInterp " + m + "\n"); sys.stderr.flush()


def softsplat(tenIn, tenFlow, tenMetric, strMode):
    """Forward warping with softmax splatting (Niklaus and Liu, CVPR 2020), pure PyTorch: every source pixel is added
    to the four target pixels around its destination with bilinear weights; same maths as the CUDA kernel."""
    import torch
    mode = strMode.split("-")
    dt = tenIn.dtype
    tenIn, tenFlow = tenIn.float(), tenFlow.float()
    if mode[0] == "avg":
        tenIn = torch.cat([tenIn, tenIn.new_ones([tenIn.shape[0], 1, tenIn.shape[2], tenIn.shape[3]])], 1)
    elif mode[0] == "linear":
        m = tenMetric.float(); tenIn = torch.cat([tenIn * m, m], 1)
    elif mode[0] == "soft":
        e = tenMetric.float().exp(); tenIn = torch.cat([tenIn * e, e], 1)
    B, C, H, W = tenIn.shape
    gy, gx = torch.meshgrid(torch.arange(H, device=tenIn.device, dtype=torch.float32),
                            torch.arange(W, device=tenIn.device, dtype=torch.float32), indexing="ij")
    fx = gx[None] + tenFlow[:, 0]
    fy = gy[None] + tenFlow[:, 1]
    finite = torch.isfinite(fx) & torch.isfinite(fy)
    fx = torch.where(finite, fx, torch.full_like(fx, -10.0)); fy = torch.where(finite, fy, torch.full_like(fy, -10.0))
    x0 = torch.floor(fx); y0 = torch.floor(fy)
    out = tenIn.new_zeros(B, C, H * W)
    src = tenIn.reshape(B, C, H * W)
    for dx, dy in ((0, 0), (1, 0), (0, 1), (1, 1)):
        xi, yi = x0 + dx, y0 + dy
        w = (1 - (fx - xi).abs()) * (1 - (fy - yi).abs())
        ok = (xi >= 0) & (xi < W) & (yi >= 0) & (yi < H) & finite
        w = torch.where(ok, w, torch.zeros_like(w))
        idx = (yi.clamp(0, H - 1) * W + xi.clamp(0, W - 1)).long().reshape(B, 1, H * W).expand(B, C, H * W)
        out.scatter_add_(2, idx, src * w.reshape(B, 1, H * W))
    out = out.reshape(B, C, H, W)
    if mode[0] in ("avg", "linear", "soft"):
        norm = out[:, -1:]
        if len(mode) == 1 or mode[1] == "addeps": norm = norm + 0.0000001
        elif mode[1] == "zeroeps": norm = torch.where(norm == 0, torch.ones_like(norm), norm)
        elif mode[1] == "clipeps": norm = norm.clip(0.0000001, None)
        out = out[:, :-1] / norm
    return out.to(dt)


def load_gmfss(model_type, scale, dev):
    import importlib.util, torch
    spec = importlib.util.find_spec("vsgmfss_fortuna")
    if spec is None or not spec.submodule_search_locations:
        raise RuntimeError("GMFSS is not installed: AI Models > GMFSS")
    pkg = types.ModuleType("vsgmfss_fortuna")          # the package without its __init__ (VapourSynth / TensorRT front end)
    pkg.__path__ = list(spec.submodule_search_locations)
    sys.modules["vsgmfss_fortuna"] = pkg
    ss = types.ModuleType("vsgmfss_fortuna.softsplat"); ss.softsplat = softsplat
    sys.modules["vsgmfss_fortuna.softsplat"] = ss
    from vsgmfss_fortuna.GMFSS import GMFSS
    model_dir = os.path.join(pkg.__path__[0], "models")
    m = GMFSS(model_dir, model_type, scale, False).eval().to(dev)
    for p in m.parameters(): p.requires_grad_(False)
    tmp = max(64, int(64 / scale))
    return m, tmp


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("-i", required=True); ap.add_argument("-o", required=True)
    ap.add_argument("-model", default="film"); ap.add_argument("-device", default="cuda")
    ap.add_argument("-scale", type=float, default=0.0)
    ap.add_argument("-weights", default="")
    ap.add_argument("-sc", type=float, default=0.3, help="scene-cut threshold (mean difference 0..1), 0 = off")
    a = ap.parse_args()
    import torch, torch.nn.functional as F
    from torchvision.io import read_image, write_png
    cuda = a.device == "cuda" and torch.cuda.is_available()
    dev = torch.device("cuda" if cuda else "cpu")
    if a.device == "cuda" and not cuda: log("no CUDA GPU available: running on the CPU (slow)")
    files = sorted(glob.glob(os.path.join(a.i, "*.png")))
    if not files: log("no frame in " + a.i); sys.exit(2)
    os.makedirs(a.o, exist_ok=True)
    first = read_image(files[0])
    H, W = first.shape[1], first.shape[2]

    if a.model == "film":
        if not os.path.isfile(a.weights): log("FILM weights not found: AI Models > FILM"); sys.exit(3)
        net = torch.jit.load(a.weights, map_location=dev).eval()
        half = False
        align = 64
        def interp(x0, x1):
            dt_ = x0.new_full((1, 1), 0.5)
            return net(x0, x1, dt_)
        name = "FILM"
    else:
        scale = a.scale if a.scale > 0 else (0.5 if W * H > 2560 * 1440 else 1.0)
        net, align = load_gmfss("base" if a.model == "gmfss_base" else "union", scale, dev)
        half = cuda
        if half: net = net.half()
        def interp(x0, x1):
            return net(x0, x1, x0.new_tensor([0.5]))
        name = "GMFSS Fortuna %s (flow scale %g)" % ("base" if a.model == "gmfss_base" else "union", scale)
    ph, pw = -(-H // align) * align, -(-W // align) * align
    log("%s | %s | %dx%d (%dx%d) | %d frames -> %d" % (name, torch.cuda.get_device_name(0) if cuda else "CPU", W, H, pw, ph, len(files), 2 * len(files)))

    def load(f):
        t = read_image(f)[:3].to(dev).float().div(255.0)[None]
        return t

    def run(x0, x1):
        if a.model == "film":
            p0 = F.pad(x0, (0, pw - W, 0, ph - H), mode="replicate"); p1 = F.pad(x1, (0, pw - W, 0, ph - H), mode="replicate")
        else:
            p0 = F.interpolate(x0, (ph, pw), mode="bilinear"); p1 = F.interpolate(x1, (ph, pw), mode="bilinear")
        if half: p0, p1 = p0.half(), p1.half()
        with torch.inference_mode():
            y = interp(p0, p1).float()
        y = y[:, :, :ph, :pw]
        if a.model == "film": y = y[:, :, :H, :W]
        else: y = F.interpolate(y, (H, W), mode="bilinear")
        return y.clamp(0, 1)

    def save(t, n):
        write_png((t[0] * 255.0 + 0.5).clamp(0, 255).to(torch.uint8).cpu(), os.path.join(a.o, "%08d.png" % n), compression_level=1)

    t0 = time.time(); n = 1; cuts = 0
    cur = load(files[0])
    for k in range(len(files)):
        save(cur, n); n += 1
        if k + 1 < len(files):
            nxt = load(files[k + 1])
            small0 = F.interpolate(cur, size=(64, 64), mode="area"); small1 = F.interpolate(nxt, size=(64, 64), mode="area")
            if a.sc > 0 and float((small0 - small1).abs().mean()) > a.sc:
                mid = cur; cuts += 1                  # scene cut: no interpolation between two shots
            else:
                mid = run(cur, nxt)
            save(mid, n); n += 1
            cur = nxt
        else:
            save(cur, n); n += 1
        if k % 20 == 0:
            log("frame %d / %d | %.2f fps" % (k + 1, len(files), (k + 1) / max(1e-3, time.time() - t0)))
        sys.stderr.write("PROGRESS %.4f\n" % ((k + 1) / len(files))); sys.stderr.flush()
    log("done | %d frames written | %d scene cuts kept | %.1f s" % (n - 1, cuts, time.time() - t0))


if __name__ == "__main__":
    main()
