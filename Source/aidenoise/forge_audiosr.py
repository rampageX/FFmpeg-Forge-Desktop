# FFmpeg Forge 4.1 - audio super-resolution with AudioSR (Haohe Liu et al., MIT), 48 kHz output.
#   python forge_audiosr.py -i in.wav -o out.wav [-model basic|speech] [-steps 50]
# AudioSR works on mono clips of about 10 s: every channel is cut into 10.24 s pieces, processed, and joined again.
import argparse, os, tempfile
import numpy as np
import soundfile as sf
import torch
from audiosr import build_model, super_resolution

ap = argparse.ArgumentParser()
ap.add_argument("-i", required=True); ap.add_argument("-o", required=True)
ap.add_argument("-model", default="basic"); ap.add_argument("-steps", type=int, default=50)
a = ap.parse_args()
y, sr = sf.read(a.i, dtype="float32", always_2d=True)
dev = "cuda" if torch.cuda.is_available() else "cpu"
model = build_model(model_name=a.model, device=dev)
seg = int(sr * 10.24)
tmp = tempfile.mkdtemp(prefix="forge_audiosr_")
chans = []
total = y.shape[1] * max(1, (y.shape[0] + seg - 1) // seg); done = 0
for c in range(y.shape[1]):
    parts = []
    for s0 in range(0, y.shape[0], seg):
        piece = y[s0:s0 + seg, c]
        n_out = int(round(len(piece) * 48000 / sr))
        p = os.path.join(tmp, "p.wav"); sf.write(p, piece, sr)
        w = super_resolution(model, p, seed=42, guidance_scale=3.5, ddim_steps=a.steps, latent_t_per_second=12.8)
        w = np.squeeze(np.asarray(w)).astype(np.float32)
        if w.ndim > 1: w = w[0]
        w = w[:n_out] if len(w) >= n_out else np.pad(w, (0, n_out - len(w)))
        parts.append(w)
        done += 1
        print("AudioSR %d %%" % (100 * done // total), flush=True)
    chans.append(np.concatenate(parts))
n = min(len(x) for x in chans)
out = np.stack([x[:n] for x in chans], axis=1)
peak = float(np.max(np.abs(out))) if out.size else 0
if peak > 0.999: out *= 0.999 / peak
sf.write(a.o, out, 48000, subtype="PCM_24")
print("done", flush=True)
