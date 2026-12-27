# FFmpeg Forge 4.3 - UniMotionDeblur for the Explorer menu: unified AI motion-blur removal (DeepRFTv3 / UniDeblur,
# Mao et al., DeepMed Lab ECNU, arXiv 2610.12941). A model script for forge_custom_ai.py (option A: load(device) returns a
# torch module; FFmpeg Forge streams the frames, tiles big pictures and blends the tiles).
#   code:    github.com/INVOKERer/DeepRFTv3, pinned commit, unpacked into explorer-models\unideblur\DeepRFTv3
#   weights: huggingface.co/XintianMao1997/UniMotionDeblur (Apache-2.0), ckpts/UniDeblur-B-k3
# The network settings are read from the training log published next to the weights (BasicSR prints its options there),
# so the network is built exactly as it was trained. Both are downloaded by install_explorer_vision.bat.
# The DeepRFTv3 code imports mamba_ssm (Linux CUDA only) but the UniDeblur blocks (BioBlock, ResGateBlock) never call it:
# an empty stand-in module is used when it is not installed. BasicSR's package __init__ files (training, datasets) are
# not run: only the network files are loaded.
import ast, glob, importlib, importlib.util, os, sys, types

SCALE = 1
HALF = False                # Fourier-space layers: full precision
PIXELS_PER_PASS = 1.0e6     # tile budget (pixels per pass, scaled by FFmpeg Forge with the VRAM)

HERE = os.path.dirname(os.path.abspath(__file__))
DATA = os.path.join(HERE, "explorer-models", "unideblur")
REPO = os.path.join(DATA, "DeepRFTv3")
MULT = 32                   # two downsamplings + 8x8 windows: sizes multiple of 32
MIN_SIDE = 256              # the size the network was trained on (kernel windows of 64 at 1/4 scale)


def _lit(v):
    try:
        return ast.literal_eval(v)
    except Exception:
        return v


def read_network_options(log_path):
    """network_g of the BasicSR options dump at the start of a training log ("key:[" ... "]" blocks)."""
    with open(log_path, encoding="utf-8", errors="replace") as f:
        lines = f.read().splitlines()
    start = next((i for i, l in enumerate(lines) if l.strip() == "network_g:["), None)
    if start is None:
        raise RuntimeError("no network_g options in " + log_path)
    ind0 = len(lines[start]) - len(lines[start].lstrip())
    root, stack = {}, [(ind0, None)]
    stack[0] = (ind0, root)
    for l in lines[start + 1:]:
        s = l.strip()
        ind = len(l) - len(l.lstrip())
        if s == "]":
            if ind <= ind0:
                break
            continue
        if not s:
            continue
        if ind <= ind0:
            break
        while len(stack) > 1 and stack[-1][0] >= ind:
            stack.pop()
        cur = stack[-1][1]
        if s.endswith(":["):
            d = {}
            cur[s[:-2].strip()] = d
            stack.append((ind, d))
            continue
        k, sep, v = s.partition(": ")
        if not sep:
            k, v = s.rstrip(":"), ""
        cur[k.strip()] = _lit(v.strip())
    if "type" not in root:
        raise RuntimeError("network_g has no type in " + log_path)
    return root


def _no_mamba(*a, **k):
    raise RuntimeError("this layer needs mamba_ssm (not used by UniDeblur)")


def _prepare_imports():
    if not os.path.isfile(os.path.join(REPO, "basicsr", "archs", "uniDeblur_arch.py")):
        raise RuntimeError("the DeepRFTv3 code is missing in " + REPO + ": run the UniMotionDeblur installation again (AI Model Manager)")
    if importlib.util.find_spec("mamba_ssm") is None:
        for n in ("mamba_ssm", "mamba_ssm.ops", "mamba_ssm.ops.selective_scan_interface"):
            m = types.ModuleType(n)
            m.__path__ = []
            sys.modules[n] = m
        ssi = sys.modules["mamba_ssm.ops.selective_scan_interface"]
        ssi.selective_scan_fn = _no_mamba
        ssi.selective_scan_ref = _no_mamba
    # basicsr from the DeepRFTv3 folder, without its package __init__ files (they import training code and datasets)
    for pkg in ("basicsr", "basicsr.archs", "basicsr.losses", "basicsr.metrics", "basicsr.utils"):
        m = types.ModuleType(pkg)
        m.__path__ = [os.path.join(REPO, *pkg.split("."))]
        sys.modules[pkg] = m
    cu = importlib.import_module("basicsr.utils.color_util")
    for k, v in vars(cu).items():
        if not k.startswith("_"):
            setattr(sys.modules["basicsr.utils"], k, v)


def _checkpoint_files():
    pths = sorted(glob.glob(os.path.join(DATA, "**", "*.pth"), recursive=True))
    logs = sorted(glob.glob(os.path.join(DATA, "**", "*.log"), recursive=True))
    pths = [p for p in pths if os.sep + "DeepRFTv3" + os.sep not in p]
    logs = [p for p in logs if os.sep + "DeepRFTv3" + os.sep not in p]
    if not pths or not logs:
        raise RuntimeError("the UniMotionDeblur weights (.pth + training .log) are missing in " + DATA)
    # the weights and the log of the same folder
    for p in pths:
        same = [l for l in logs if os.path.dirname(l) == os.path.dirname(p)]
        if same:
            return p, same[0]
    return pths[0], logs[0]


def load(device):
    import torch
    import torch.nn as nn
    import torch.nn.functional as F
    _prepare_imports()
    arch = importlib.import_module("basicsr.archs.uniDeblur_arch")
    pth, log = _checkpoint_files()
    opt = dict(read_network_options(log))
    cls = getattr(arch, opt.pop("type"))
    net = cls(**opt)
    sd = torch.load(pth, map_location="cpu", weights_only=True)      # tensors only: no code from the file is run
    if isinstance(sd, dict):
        for key in ("params_ema", "params", "state_dict", "model"):
            if key in sd and isinstance(sd[key], dict):
                sd = sd[key]
                break
    sd = {(k[7:] if k.startswith("module.") else k): v for k, v in sd.items()}
    missing, unexpected = net.load_state_dict(sd, strict=False)
    if len(missing) > 0:
        raise RuntimeError("UniMotionDeblur: %d weights missing from %s (first: %s)" % (len(missing), os.path.basename(pth), missing[0]))
    net.eval()
    for p in net.parameters():
        p.requires_grad_(False)

    class Deblur(nn.Module):
        def __init__(self, inner):
            super().__init__()
            self.inner = inner

        def forward(self, x):
            b, c, h, w = x.shape
            th = max(MIN_SIDE, (h + MULT - 1) // MULT * MULT)
            tw = max(MIN_SIDE, (w + MULT - 1) // MULT * MULT)
            xp = F.pad(x, (0, tw - w, 0, th - h), mode="replicate") if (th != h or tw != w) else x
            out = self.inner(xp)
            if isinstance(out, dict):
                out = out["restored"]
            if isinstance(out, (list, tuple)):
                out = out[-1]
            return out[:, :, :h, :w].clamp(0, 1)

    sys.stderr.write("ForgeAI UniMotionDeblur: %s (%s, %.1f M parameters)\n" % (
        os.path.basename(pth), cls.__name__, sum(p.numel() for p in net.parameters()) / 1e6))
    return Deblur(net)
