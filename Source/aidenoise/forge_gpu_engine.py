# FFmpeg Forge 5.0 - Forge GPU Engine 2.0 helper (used by forge_ai_denoise.py and forge_custom_ai.py, or on its own):
#   python -u forge_gpu_engine.py -probe                         what this computer can use (one JSON line)
#   python -u forge_gpu_engine.py -export MODEL.pth OUT.onnx     PyTorch model -> ONNX (done once, kept in the cache)
# Environment (set by FFmpeg Forge):
#   FORGE_ORT       auto | tensorrt | cuda | directml | openvino | rocm | cpu    engine for the ONNX models
#   FORGE_ORT_ALL   1 = the PyTorch upscalers also run through ONNX (AMD / Intel graphics cards, TensorRT)
#   FORGE_VRAM_KEEP GB of video memory left to the other programs (default 0.6)
#   FORGE_COMPILE   1 = torch.compile for the compatible models
#   FORGE_CACHE     folder of the compiled / exported models
import json, os, sys, time, hashlib

HERE = os.path.dirname(os.path.abspath(__file__))
CACHE = os.environ.get("FORGE_CACHE") or os.path.join(HERE, "gpu-engine", "cache")
PROVIDERS = {"tensorrt": ["NvTensorRTRTXExecutionProvider", "TensorrtExecutionProvider"], "cuda": ["CUDAExecutionProvider"], "directml": ["DmlExecutionProvider"],
             "openvino": ["OpenVINOExecutionProvider"], "rocm": ["MIGraphXExecutionProvider", "ROCMExecutionProvider"], "cpu": ["CPUExecutionProvider"]}


def log(m):
    sys.stderr.write("forge-gpu: %s\n" % m); sys.stderr.flush()


def choice():
    return (os.environ.get("FORGE_ORT") or "auto").lower()


def import_ort(want=None):
    """onnxruntime, from the package of the chosen engine when it is installed (AI-Denoiser\\gpu-engine\\<name>)."""
    want = want or choice()
    d = os.path.join(HERE, "gpu-engine", want)
    if os.path.isdir(os.path.join(d, "onnxruntime")) and "onnxruntime" not in sys.modules:
        sys.path.insert(0, d)
        if os.name == "nt":
            for p in (os.path.join(d, "openvino", "libs"), os.path.join(d, "nvidia", "cuda_runtime", "bin")):
                if os.path.isdir(p):
                    os.add_dll_directory(p); os.environ["PATH"] = p + os.pathsep + os.environ.get("PATH", "")
    import onnxruntime as ort
    if hasattr(ort, "preload_dlls") and want in ("auto", "cuda"):
        try: ort.preload_dlls()
        except Exception: pass
    return ort


def order(av, want, gpu=True):
    """Execution providers to try, best first."""
    names = [want] if want in PROVIDERS else (["cuda", "tensorrt", "rocm", "directml", "openvino"] if gpu else [])
    return [p for n in names for p in PROVIDERS[n] if p in av]


def session(path, gpu=True, want=None):
    """An ONNX session on the best engine; a provider that refuses the model is skipped. Returns (session, provider)."""
    want = want or choice(); ort = import_ort(want); av = ort.get_available_providers(); os.makedirs(CACHE, exist_ok=True)
    for p in order(av, want, gpu):
        # (options, cached) variants of the provider, from the best to the most compatible
        dev = os.environ.get("FORGE_OV_DEVICE")
        variants = [({"device_type": v, "cache_dir": CACHE}, False) for v in ([dev] if dev else ["AUTO:GPU,NPU,CPU", "AUTO:GPU,CPU", "GPU", "CPU"])] if p == "OpenVINOExecutionProvider" else \
                   [({}, True), ({}, False)] if p == "NvTensorRTRTXExecutionProvider" else [({"device_id": os.environ.get("FORGE_GPU", "0")}, False)] if p == "DmlExecutionProvider" else [({}, False)]
        why = ""
        for opt, cached in variants:
            so = ort.SessionOptions(); so.graph_optimization_level = ort.GraphOptimizationLevel.ORT_ENABLE_ALL; so.log_severity_level = 4
            use = path
            if p == "DmlExecutionProvider": so.enable_mem_pattern = False; so.execution_mode = ort.ExecutionMode.ORT_SEQUENTIAL
            if cached:        # TensorRT: the engine compiled for this graphics card is kept
                k = hashlib.sha1((os.path.abspath(path) + str(os.path.getmtime(path)) + ort.__version__).encode()).hexdigest()[:16]
                ctx = os.path.join(CACHE, "trt-%s.onnx" % k)
                if os.path.exists(ctx): use = ctx
                else: so.add_session_config_entry("ep.context_enable", "1"); so.add_session_config_entry("ep.context_file_path", ctx)
            try:
                s = ort.InferenceSession(use, sess_options=so, providers=[(p, opt), "CPUExecutionProvider"])
                if s.get_providers()[0] == p: return s, p
                why = "not usable on this computer"
            except Exception as e: why = str(e).splitlines()[0][:160]
        log("%s: %s" % (p, why))
    so = ort.SessionOptions(); so.graph_optimization_level = ort.GraphOptimizationLevel.ORT_ENABLE_ALL
    return ort.InferenceSession(path, sess_options=so, providers=["CPUExecutionProvider"]), "CPUExecutionProvider"


def free_vram_gb(torch):
    """Dynamic video memory: what is really free now, minus the part kept for the other programs."""
    free, total = torch.cuda.mem_get_info(0)
    keep = float(os.environ.get("FORGE_VRAM_KEEP") or 0.6)
    return max(0.8, min(total / 2 ** 30, free / 2 ** 30 + torch.cuda.memory_reserved(0) / 2 ** 30 + 0.6 - keep))


def export(model, out, scale, torch):
    """nn.Module (NCHW 0..1) -> ONNX with free batch, height and width."""
    x = torch.rand(1, 3, 64, 64); m = model.float().cpu().eval()
    os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True); tmp = out + ".part"
    with torch.inference_mode(False), torch.no_grad():
        torch.onnx.export(m, (x,), tmp, input_names=["x"], output_names=["y"], opset_version=17, dynamo=False,
                          dynamic_axes={"x": {0: "b", 2: "h", 3: "w"}, "y": {0: "b", 2: "H", 3: "W"}})
    os.replace(tmp, out)


def ort_module(model, model_path, scale, torch):
    """The PyTorch model replaced by an ONNX Runtime session on AMD / Intel / NVIDIA (TensorRT), or None."""
    want = choice()
    k = hashlib.sha1((os.path.basename(model_path) + str(os.path.getsize(model_path))).encode()).hexdigest()[:16]
    out = os.path.join(CACHE, "model-%s.onnx" % k)
    try:
        if not os.path.exists(out):
            log("preparing the model for %s (once)" % want); export(model, out, scale, torch)
        s, p = session(out, True, want)
    except Exception as e:
        log("ONNX path not available: %s" % str(e).splitlines()[0][:200]); return None
    if p == "CPUExecutionProvider" and want != "cpu": return None
    import numpy as np
    class Net(torch.nn.Module):
        def forward(self, x):
            y = s.run(["y"], {"x": x.detach().float().cpu().contiguous().numpy()})[0]
            return torch.from_numpy(np.ascontiguousarray(y)).to(x.device, x.dtype)
    n = Net(); n.provider = p.replace("ExecutionProvider", ""); return n


def probe():
    r = {"torch": None, "cuda": False, "hip": None, "gpus": [], "ort": {}, "python": sys.version.split()[0]}
    try:
        import torch
        r["torch"] = torch.__version__; r["cuda"] = torch.cuda.is_available(); r["hip"] = getattr(torch.version, "hip", None); r["cudaver"] = torch.version.cuda
        for i in range(torch.cuda.device_count() if r["cuda"] else 0):
            f, t = torch.cuda.mem_get_info(i); r["gpus"].append({"name": torch.cuda.get_device_name(i), "free": round(f / 2 ** 30, 2), "total": round(t / 2 ** 30, 2)})
    except Exception as e: r["error"] = str(e)
    import subprocess
    for n in ("auto", "tensorrt", "directml", "openvino"):
        if n != "auto" and not os.path.isdir(os.path.join(HERE, "gpu-engine", n, "onnxruntime")): continue
        try:
            o = subprocess.run([sys.executable, os.path.abspath(__file__), "-list", n], capture_output=True, text=True, timeout=120).stdout.strip().splitlines()
            r["ort"][n] = json.loads(o[-1]) if o else []
        except Exception as e: r["ort"][n] = [str(e)[:120]]
    print(json.dumps(r)); sys.stdout.flush()


if __name__ == "__main__":
    a = sys.argv[1:]
    if a[:1] == ["-list"]:
        o = import_ort(a[1]); print(json.dumps([o.__version__] + o.get_available_providers()))
    elif a[:1] == ["-export"]:
        import torch, spandrel
        d = spandrel.ModelLoader(device="cpu").load_from_file(a[1]); export(d.model, a[2], d.scale, torch); print("OK")
    else: probe()
