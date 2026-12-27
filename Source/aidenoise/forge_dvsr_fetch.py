# FFmpeg Forge 4.3 - downloads the official code and weights of FlashVSR v1.1 for the Explorer menu
# (run by install_diffusion_vsr.bat inside the DiffusionVSR environment):
#   code     github.com/OpenImagingLab/FlashVSR (Apache-2.0), pinned commit
#   weights  huggingface.co/JunhaoZhuang/FlashVSR-v1.1 (Apache-2.0): DiT, LQ projection, tiny conditional decoder
# Everything goes into the DiffusionVSR folder; nothing is redistributed by FFmpeg Forge.
#   python forge_dvsr_fetch.py flashvsr ROOT
import io, os, shutil, sys, tempfile, time, urllib.request, zipfile

CODE = {
    "flashvsr": ("FlashVSR", "https://github.com/OpenImagingLab/FlashVSR/archive/0d403ee351905cb1d5eb802855cc4c1f0f4cf929.zip"),
}


def say(m):
    print(m, flush=True)


def code(model, root):
    name, url = CODE[model]
    dest = os.path.join(root, name)
    if os.path.isdir(dest) and os.listdir(dest):
        say("  code: " + dest + " (already there)")
        return dest
    say("  code: " + url)
    data = None
    for attempt in range(5):
        try:
            with urllib.request.urlopen(url, timeout=120) as r:
                data = r.read()
            break
        except Exception as e:
            say("    retry (%s)" % e)
            time.sleep(5)
    if data is None:
        raise RuntimeError("could not download " + url)
    tmp = tempfile.mkdtemp(dir=root)
    with zipfile.ZipFile(io.BytesIO(data)) as z:
        z.extractall(tmp)
    top = os.path.join(tmp, os.listdir(tmp)[0])
    if os.path.isdir(dest):
        shutil.rmtree(dest, ignore_errors=True)
    shutil.move(top, dest)
    shutil.rmtree(tmp, ignore_errors=True)
    return dest


def hf_files(repo, dest, patterns, repo_type="model"):
    from huggingface_hub import snapshot_download
    say("  Hugging Face: %s -> %s" % (repo, dest))
    return snapshot_download(repo, repo_type=repo_type, local_dir=dest, allow_patterns=patterns)


def flashvsr(root):
    code("flashvsr", root)
    d = os.path.join(root, "models", "FlashVSR-v1.1")
    # the "tiny" pipeline does not use Wan2.1_VAE.pth
    hf_files("JunhaoZhuang/FlashVSR-v1.1", d, ["diffusion_pytorch_model_streaming_dmd.safetensors", "LQ_proj_in.ckpt",
                                              "TCDecoder.ckpt", "README.md"])
    for f in ("diffusion_pytorch_model_streaming_dmd.safetensors", "LQ_proj_in.ckpt", "TCDecoder.ckpt"):
        if not os.path.exists(os.path.join(d, f)):
            raise RuntimeError(f + " is missing after the download")
    return True


def main():
    model, root = sys.argv[1], os.path.abspath(sys.argv[2])
    os.makedirs(os.path.join(root, "models"), exist_ok=True)
    os.environ.setdefault("HF_HOME", os.path.join(root, "hf"))
    os.environ.setdefault("TORCH_HOME", os.path.join(root, "torch-cache"))
    os.environ.setdefault("HF_HUB_DISABLE_TELEMETRY", "1")
    if model != "flashvsr":
        raise RuntimeError("unknown model " + model)
    ok = flashvsr(root)
    say("FORGE_FETCH_OK" if ok else "FORGE_FETCH_MANUAL")
    return 0 if ok else 4


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception as e:
        say("ERROR " + str(e))
        sys.exit(2)
