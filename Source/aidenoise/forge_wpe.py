# FFmpeg Forge 4.1 - dereverberation with WPE (weighted prediction error, nara_wpe by Paderborn University, MIT).
#   python forge_wpe.py -i in.wav -o out.wav [-taps 10] [-delay 3] [-iterations 3]
import argparse
import numpy as np
import soundfile as sf
from nara_wpe.wpe import wpe
from nara_wpe.utils import stft, istft

ap = argparse.ArgumentParser()
ap.add_argument("-i", required=True); ap.add_argument("-o", required=True)
ap.add_argument("-taps", type=int, default=10); ap.add_argument("-delay", type=int, default=3); ap.add_argument("-iterations", type=int, default=3)
a = ap.parse_args()
y, sr = sf.read(a.i, dtype="float32", always_2d=True)       # (samples, channels)
size, shift = 512, 128
block = sr * 30                                                # 30-second blocks with 1 s overlap (memory)
out = np.zeros_like(y)
pos = 0
print("WPE: %d channel(s), %.1f s" % (y.shape[1], y.shape[0] / sr), flush=True)
while pos < y.shape[0]:
    s0 = max(0, pos - sr); s1 = min(y.shape[0], pos + block)
    seg = y[s0:s1].T                                             # (channels, samples)
    Y = stft(seg, size=size, shift=shift).transpose(2, 0, 1)     # (freq, channels, frames)
    Z = wpe(Y, taps=a.taps, delay=a.delay, iterations=a.iterations, statistics_mode="full").transpose(1, 2, 0)
    z = istft(Z, size=size, shift=shift)[:, :seg.shape[1]]
    keep0 = pos - s0
    out[pos:s1] = z.T[keep0:keep0 + (s1 - pos)]
    pos = s1
    print("WPE %d %%" % (100 * pos // y.shape[0]), flush=True)
peak = float(np.max(np.abs(out))) if out.size else 0
if peak > 0.999: out *= 0.999 / peak
sf.write(a.o, out, sr, subtype="PCM_24")
print("done", flush=True)
