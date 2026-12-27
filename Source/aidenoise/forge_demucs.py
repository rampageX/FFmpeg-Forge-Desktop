# FFmpeg Forge 4.1 - audio separation with Demucs (Meta AI, MIT licence), without torchaudio input / output.
#   python forge_demucs.py -i input.wav -o OUTDIR [-stems 2|4] [-model htdemucs]
# input.wav: 16-bit PCM written by FFmpeg Forge. Writes OUTDIR\<stem>.wav (16-bit PCM).
import argparse, os, sys, wave
import numpy as np
import torch
from demucs.pretrained import get_model
from demucs.apply import apply_model

ap = argparse.ArgumentParser()
ap.add_argument("-i", required=True); ap.add_argument("-o", required=True)
ap.add_argument("-stems", type=int, default=2); ap.add_argument("-model", default="htdemucs")
a = ap.parse_args()

with wave.open(a.i, "rb") as w:
    ch, sr, n = w.getnchannels(), w.getframerate(), w.getnframes()
    data = np.frombuffer(w.readframes(n), dtype=np.int16).astype(np.float32) / 32768.0
x = torch.from_numpy(data.reshape(-1, ch).T.copy())
model = get_model(a.model)
model.eval()
if x.shape[0] == 1: x = x.repeat(2, 1)
dev = "cuda" if torch.cuda.is_available() else "cpu"
print("Demucs %s on %s: %d Hz, %.1f s" % (a.model, dev, sr, x.shape[1] / sr), flush=True)
ref = x.mean(0)
mean, std = ref.mean(), ref.std() + 1e-8
with torch.no_grad():
    out = apply_model(model, ((x - mean) / std)[None], device=dev, split=True, overlap=0.25, progress=True)[0]
out = out * std + mean
os.makedirs(a.o, exist_ok=True)
names = list(model.sources)
def save(name, t):
    pcm = (t.clamp(-1, 1).cpu().numpy().T * 32767.0).astype(np.int16)
    with wave.open(os.path.join(a.o, name + ".wav"), "wb") as w:
        w.setnchannels(pcm.shape[1]); w.setsampwidth(2); w.setframerate(sr); w.writeframes(pcm.tobytes())
if a.stems == 2 and "vocals" in names:
    v = out[names.index("vocals")]
    save("vocals", v)
    save("instrumental", out.sum(0) - v)
else:
    for i, nme in enumerate(names): save(nme, out[i])
print("done", flush=True)
