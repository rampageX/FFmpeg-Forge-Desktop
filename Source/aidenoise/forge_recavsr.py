# forge_recavsr.py - FFmpeg Forge 4.3: ReCaVSR video super-resolution without the ComfyUI server.
# Runs the two nodes of ComfyUI-ReCaVSR (PedroMarinhoDev, GPL-3.0; ReCaVSR by USTC, Apache-2.0) in this process, on
# ComfyUI's own model management: ReCaVSR Model Loader -> ReCaVSR Upscale Video, from a video file to an mp4 file.
#   python forge_recavsr.py -comfy <ComfyUI folder> -in <video> -out <video.mp4> [-scale 4] [-transformer <file>]
#                           [-color none|adain|wavelet] [-kernels fast|exact] [-encoder auto|...] [-probe]
# Progress lines: "ForgeReCaVSR frame <n>/<total>" on stdout; errors: "ForgeReCaVSR ERROR <message>" and exit code 2.
import argparse, importlib.util, logging, os, shutil, sys, time


def say(msg):
    sys.stdout.write("ForgeReCaVSR " + msg + "\n")
    sys.stdout.flush()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("-comfy", required=True)
    ap.add_argument("-in", dest="src")
    ap.add_argument("-out", dest="dst")
    ap.add_argument("-scale", type=float, default=4.0)
    ap.add_argument("-transformer", default="")
    ap.add_argument("-color", default="none")
    ap.add_argument("-kernels", default="fast")
    ap.add_argument("-encoder", default="auto")
    ap.add_argument("-seed", type=int, default=42)
    ap.add_argument("-probe", action="store_true")
    ap.add_argument("-cpu", action="store_true")
    ap.add_argument("-tritontest", action="store_true")   # the installer: does Triton compile and run a kernel here?        # no NVIDIA GPU: ComfyUI's CPU mode (very slow; for tests)
    a = ap.parse_args()
    if a.tritontest:
        return triton_test()

    comfy_dir = os.path.abspath(a.comfy)
    node_dir = os.path.join(comfy_dir, "custom_nodes", "ComfyUI-ReCaVSR")
    if not os.path.isfile(os.path.join(comfy_dir, "comfy", "model_management.py")):
        say("ERROR ComfyUI was not found in " + comfy_dir); return 2
    if not os.path.isfile(os.path.join(node_dir, "nodes.py")):
        say("ERROR ComfyUI-ReCaVSR was not found in " + node_dir); return 2
    sys.argv = [sys.argv[0]] + (["--cpu"] if a.cpu else [])   # ComfyUI's own argument parser: no FFmpeg Forge arguments
    sys.path.insert(0, comfy_dir)
    import comfy.options                     # noqa: E402  (ComfyUI)
    comfy.options.enable_args_parsing()
    os.chdir(comfy_dir)
    logging.basicConfig(level=logging.INFO, format="%(message)s", stream=sys.stderr)

    import folder_paths                      # noqa: E402  (ComfyUI)
    import comfy.model_management as mm      # noqa: E402,F401

    # ComfyUI-ReCaVSR without Triton: attention.py leaves "tl" undefined when "import triton" fails, and
    # flashdecoder.py imports it -> ImportError. Patched here (also for existing installations).
    att = os.path.join(node_dir, "recavsr", "attention.py")
    try:
        with open(att, encoding="utf-8") as f:
            text = f.read()
        if "    triton = None\n" in text and "    tl = None" not in text:
            with open(att, "w", encoding="utf-8", newline="") as f:
                f.write(text.replace("    triton = None\n", "    triton = None\n    tl = None\n", 1))
    except OSError:
        pass

    spec = importlib.util.spec_from_file_location("ComfyUI_ReCaVSR", os.path.join(node_dir, "__init__.py"),
                                                  submodule_search_locations=[node_dir])
    pkg = importlib.util.module_from_spec(spec)
    sys.modules["ComfyUI_ReCaVSR"] = pkg
    spec.loader.exec_module(pkg)
    nodes = sys.modules["ComfyUI_ReCaVSR.nodes"]

    files = sorted(f for f in folder_paths.get_filename_list("recavsr") if f.endswith(".safetensors")
                   and f not in ("prompt.safetensors", "flashdecoder.safetensors"))
    transformer = a.transformer or next((f for f in files if "int8" in f), files[0] if files else "")
    if not transformer:
        say("ERROR no ReCaVSR transformer in " + os.path.join(folder_paths.models_dir, "recavsr")); return 2
    if a.probe:
        import torch
        say("ok ComfyUI %s | transformer %s | %s" % (getattr(__import__("comfyui_version"), "__version__", "?"), transformer,
                                                     torch.cuda.get_device_name(0) if torch.cuda.is_available() else "no CUDA GPU"))
        return 0
    if not a.src or not a.dst:
        say("ERROR -in and -out are needed"); return 2

    # progress: the node's tqdm bar, as plain lines FFmpeg Forge reads
    class Bar:
        def __init__(self, total=0, **kw): self.total, self.n, self.t = total, 0, 0.0
        def update(self, k=1):
            self.n += k
            now = time.time()
            if now - self.t > 0.5 or self.n >= self.total:
                self.t = now; say("frame %d/%d" % (self.n, self.total))
        def set_postfix_str(self, *x, **k): pass
        def close(self): pass
    nodes.tqdm = Bar

    from comfy_api.latest import InputImpl
    import torch
    t0 = time.time()
    with torch.inference_mode():              # as ComfyUI's executor runs every node
        model = nodes.ReCaVSRLoader.execute(transformer)
        model = model.result[0] if hasattr(model, "result") else model[0]
        say("model %s loaded in %.1f s" % (transformer, time.time() - t0))
        out = nodes.ReCaVSRUpscale.execute(model, a.scale, a.color, a.seed, "flashdecoder", a.kernels, False, a.encoder, 30.0,
                                           video=InputImpl.VideoFromFile(a.src))
    video = out.result[0] if hasattr(out, "result") else out[0]
    src = video.get_stream_source()
    if not isinstance(src, str) or not os.path.isfile(src):
        video.save_to(a.dst)
    else:
        shutil.move(src, a.dst)
    say("done %s in %.1f s" % (a.dst, time.time() - t0))
    return 0


def triton_test():
    """A small Triton kernel compiled and run on the GPU (defined in this file: Triton reads the source of its kernels)."""
    import torch
    import triton
    import triton.language as tl

    @triton.jit
    def add_one(x, y, n, B: tl.constexpr):
        o = tl.program_id(0) * B + tl.arange(0, B)
        m = o < n
        tl.store(y + o, tl.load(x + o, mask=m) + 1, mask=m)

    a = torch.zeros(1024, device="cuda")
    b = torch.empty_like(a)
    add_one[(4,)](a, b, 1024, B=256)
    torch.cuda.synchronize()
    if float(b.sum()) != 1024:
        say("ERROR Triton gave a wrong result"); return 2
    say("triton ok %s, PyTorch %s (CUDA %s)" % (triton.__version__, torch.__version__, torch.version.cuda))
    return 0


if __name__ == "__main__":
    try:
        code = main()
    except Exception as e:                    # one readable line for FFmpeg Forge, the traceback on stderr
        import traceback
        traceback.print_exc()
        say("ERROR " + (str(e).splitlines() or [type(e).__name__])[0][:400])
        code = 2
    sys.exit(code)
