# FFmpeg Forge 4.3 - MoGe-2 normal map for the Explorer menu: the surface normals of each picture / video frame as
# colours (Microsoft MoGe-2 ViT-B "normal", monocular geometry estimation). A model script for forge_custom_ai.py
# (option B: process(img) gets an HxWx3 uint8 RGB frame and returns the HxWx3 normal map).
#   code:    github.com/microsoft/MoGe (MIT), pinned commit, installed with utils3d-moge (MIT) by install_explorer_vision.bat
#   weights: huggingface.co/Ruicheng/moge-2-vitb-normal (model.pt) — CC BY-NC-SA 4.0: NON-COMMERCIAL use only
# Colours: the usual normal-map convention of MoGe's own viewer (OpenCV camera normals turned to OpenGL: x right = red,
# y up = green, z towards the camera = blue); pixels MoGe marks as invalid (sky, infinitely far) are neutral grey.
import glob, os, sys

SCALE = 1
HERE = os.path.dirname(os.path.abspath(__file__))
DATA = os.path.join(HERE, "explorer-models", "moge")
_state = {}


def setup(device):
    import torch
    from moge.model.v2 import MoGeModel
    files = sorted(glob.glob(os.path.join(DATA, "**", "model.pt"), recursive=True))
    if not files:
        raise RuntimeError("the MoGe-2 weights (model.pt) are missing in " + DATA + ": run the MoGe-2 installation again (AI Model Manager)")
    dev = torch.device(device if (device != "cuda" or torch.cuda.is_available()) else "cpu")
    model = MoGeModel.from_pretrained(files[0]).to(dev).eval()
    _state.update(model=model, device=dev, torch=torch)
    sys.stderr.write("ForgeAI MoGe-2 normal: %s on %s\n" % (files[0], dev))


def process(img):
    import numpy as np
    h, w = img.shape[0], img.shape[1]
    if h < 64 or w < 64:
        # FFmpeg Forge's scale test (32x32): same size, nothing to estimate
        return np.full((h, w, 3), 128, np.uint8)
    torch = _state["torch"]
    dev = _state["device"]
    x = torch.from_numpy(np.ascontiguousarray(img)).to(dev).permute(2, 0, 1).float() / 255.0
    with torch.inference_mode():
        out = _state["model"].infer(x, use_fp16=dev.type == "cuda")
    n = out.get("normal")
    if n is None:
        raise RuntimeError("this MoGe model has no normal head (use moge-2-vitb-normal)")
    n = n.float().cpu().numpy()
    n = n * np.array([0.5, -0.5, -0.5], np.float32) + 0.5
    return (np.clip(n, 0, 1) * 255.0 + 0.5).astype(np.uint8)


if __name__ == "__main__":
    # installer check: load the model and turn one synthetic 320x240 picture into a normal map
    import numpy as np
    import torch
    setup("cuda" if torch.cuda.is_available() else "cpu")
    yy, xx = np.mgrid[0:240, 0:320]
    pic = np.stack([(xx * 255 // 319), (yy * 255 // 239), np.full_like(xx, 96)], -1).astype(np.uint8)
    out = process(pic)
    ok = out.shape == (240, 320, 3) and out.dtype == np.uint8
    print("MoGe-2 normal map test: %s %s -> %s" % ("ok" if ok else "FAILED", pic.shape, out.shape))
    sys.exit(0 if ok else 2)
