# FFmpeg Forge 4.1 - audio content classification with CLAP (LAION, laion/clap-htsat-unfused, Apache-2.0 / CC0 weights),
# zero-shot through Hugging Face transformers. Prints "SEG <start> <label> <score>" per 10 s and "ALL <label> <share>".
#   python forge_clap.py -i in.wav   (mono, 48 kHz, 16-bit PCM written by FFmpeg Forge)
import argparse, wave
import numpy as np
import torch
from transformers import ClapModel, ClapProcessor

LABELS = ["speech", "dialogue in a film", "singing", "music", "classical music", "electronic music", "applause", "crowd",
          "laughter", "wind noise", "traffic noise", "rain", "birds", "background hum", "silence", "explosion", "gunshots", "vinyl crackle"]
ap = argparse.ArgumentParser(); ap.add_argument("-i", required=True); a = ap.parse_args()
with wave.open(a.i, "rb") as w:
    sr = w.getframerate(); x = np.frombuffer(w.readframes(w.getnframes()), dtype=np.int16).astype(np.float32) / 32768.0
dev = "cuda" if torch.cuda.is_available() else "cpu"
model = ClapModel.from_pretrained("laion/clap-htsat-unfused").to(dev).eval()
proc = ClapProcessor.from_pretrained("laion/clap-htsat-unfused")
text = proc(text=["the sound of " + l for l in LABELS], return_tensors="pt", padding=True)
with torch.no_grad():
    tf = model.get_text_features(**{k: v.to(dev) for k, v in text.items()})
    tf = tf / tf.norm(dim=-1, keepdim=True)
seg = sr * 10
tot = np.zeros(len(LABELS))
for s0 in range(0, max(1, len(x) - sr), seg):
    clip = x[s0:s0 + seg]
    if len(clip) < sr: break
    inp = proc(audios=[clip], sampling_rate=sr, return_tensors="pt")
    with torch.no_grad():
        af = model.get_audio_features(**{k: v.to(dev) for k, v in inp.items()})
        af = af / af.norm(dim=-1, keepdim=True)
        p = (100 * af @ tf.T).softmax(dim=-1)[0].cpu().numpy()
    tot += p
    i = int(p.argmax())
    print("SEG %d %s %.2f" % (s0 // sr, LABELS[i].replace(" ", "_"), p[i]), flush=True)
if tot.sum() > 0:
    tot /= tot.sum()
    for i in np.argsort(-tot)[:6]:
        print("ALL %s %.3f" % (LABELS[i].replace(" ", "_"), tot[i]), flush=True)
