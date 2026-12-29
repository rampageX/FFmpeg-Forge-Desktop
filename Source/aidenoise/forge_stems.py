# FFmpeg Forge 2027.0 - Stem Studio: separates a song into stems with BS-RoFormer models, the part under the playhead first.
#   python forge_stems.py -song mix.f32 -out DIR -job job.json [-device auto|cuda|cpu]
# mix.f32: 44.1 kHz stereo, 32-bit float, interleaved. job.json: {"steps": [{"model": path, "kind": "vocals|gender|mega", "heads": [..]}], "margin": seconds}
# Writes DIR/<n>.f32 (one per stem, then "rest": what no stem took), same format and length as the song, while it works:
#   stdout "OK <first> <last>" = these frames are final (but for a short crossfade at their ends); stdin "P <frame>" = the playhead is there, "Q" = stop.
# BS-RoFormer: Wei-Tsung Lu et al. (ByteDance), 2023. This network was written for FFmpeg Forge with the layer names of lucidrains/BS-RoFormer (MIT) and
# ZFTurbo/Music-Source-Separation-Training (MIT), whose checkpoints it reads. The shape of the network is read from the checkpoint.
import argparse, json, math, os, sys, threading, time
import numpy as np
import torch
import torch.nn as nn
import torch.nn.functional as F

SR = 44100
def log(m): sys.stdout.write(m + "\n"); sys.stdout.flush()

class Norm(nn.Module):
    def __init__(self, d): super().__init__(); self.gamma = nn.Parameter(torch.ones(d)); self.k = d ** 0.5
    def forward(self, x): return F.normalize(x, dim=-1) * self.k * self.gamma

class Attn(nn.Module):
    def __init__(self, d, heads, dh): super().__init__(); self.h = heads; self.norm = Norm(d); self.to_qkv = nn.Linear(d, heads * dh * 3, bias=False); self.to_gates = nn.Linear(d, heads); self.to_out = nn.Sequential(nn.Linear(heads * dh, d, bias=False))
    def forward(self, x, rot):
        x = self.norm(x); b, n, _ = x.shape; q, k, v = self.to_qkv(x).view(b, n, 3, self.h, -1).permute(2, 0, 3, 1, 4)
        c, s = rot; r = lambda t: t * c + torch.stack((-t[..., 1::2], t[..., 0::2]), -1).flatten(-2) * s
        o = F.scaled_dot_product_attention(r(q), r(k), v) * self.to_gates(x).transpose(1, 2)[..., None].sigmoid(); return self.to_out(o.transpose(1, 2).reshape(b, n, -1))

class FF(nn.Module):
    def __init__(self, d, m): super().__init__(); self.net = nn.Sequential(Norm(d), nn.Linear(d, m), nn.GELU(), nn.Identity(), nn.Linear(m, d))
    def forward(self, x): return self.net(x)

class Block(nn.Module):
    def __init__(self, d, heads, dh, m, depth): super().__init__(); self.layers = nn.ModuleList([nn.ModuleList([Attn(d, heads, dh), FF(d, m)]) for _ in range(depth)])
    def forward(self, x, rot):
        for a, f in self.layers: x = a(x, rot) + x; x = f(x) + x
        return x

class Mask(nn.Module):
    def __init__(self, d, dims, hid): super().__init__(); self.to_freqs = nn.ModuleList([nn.Sequential(nn.Sequential(nn.Linear(d, hid), nn.Tanh(), nn.Linear(hid, n * 2)), nn.GLU(-1)) for n in dims])
    def forward(self, x): return torch.cat([m(b) for b, m in zip(x.unbind(-2), self.to_freqs)], -1)

class Split(nn.Module):
    def __init__(self, d, dims): super().__init__(); self.dims = dims; self.to_features = nn.ModuleList([nn.Sequential(Norm(n), nn.Linear(n, d)) for n in dims])
    def forward(self, x): return torch.stack([f(p) for p, f in zip(x.split(self.dims, -1), self.to_features)], -2)

class Roformer(nn.Module):
    def __init__(self, sd, heads, hop):
        super().__init__(); d = sd["final_norm.gamma"].shape[0]; dims = [sd["band_split.to_features.%d.1.weight" % i].shape[1] for i in range(sum(1 for k in sd if k.startswith("band_split.to_features.") and k.endswith(".1.weight")))]
        depth = 1 + max(int(k.split(".")[1]) for k in sd if k.startswith("layers.")); h = sd["layers.0.0.layers.0.0.to_gates.weight"].shape[0]; dh = sd["layers.0.0.layers.0.0.to_qkv.weight"].shape[0] // 3 // h; m = sd["layers.0.0.layers.0.1.net.1.weight"].shape[0]; sub = [1 + max(int(k.split(".")[4]) for k in sd if k.startswith("layers.0.%d.layers." % j)) for j in (0, 1)]
        self.hop, self.dh = hop, dh; self.band_split = Split(d, dims); self.layers = nn.ModuleList([nn.ModuleList([Block(d, h, dh, m, sub[0]), Block(d, h, dh, m, sub[1])]) for _ in range(depth)]); self.final_norm = Norm(d)
        self.mask_estimators = nn.ModuleList([Mask(d, dims, sd["mask_estimators.0.to_freqs.0.0.0.weight"].shape[0]) for _ in heads]); self.rots = {}
        own = {}
        for k, v in sd.items():
            if "rotary_embed" in k: continue
            if k.startswith("mask_estimators."):
                p = k.split(".", 2); i = int(p[1])
                for j, q in enumerate(heads):
                    if q == i: own["mask_estimators.%d.%s" % (j, p[2])] = v
            else: own[k] = v
        self.load_state_dict(own, strict=True)
    def rot(self, n, x):
        r = self.rots.get(n)
        if r is None:
            f = 1.0 / (10000 ** (torch.arange(0, self.dh, 2, device=x.device).float() / self.dh)); a = (torch.arange(n, device=x.device).float()[:, None] * f).repeat_interleave(2, -1); r = self.rots[n] = (a.cos(), a.sin())
        return r
    def forward(self, w):       # 2 x n -> heads x 2 x n
        win = torch.hann_window(2048, device=w.device); z = torch.stft(w, 2048, self.hop, 2048, win, return_complex=True); c, f, t = z.shape
        x = torch.view_as_real(z).permute(2, 1, 0, 3).reshape(1, t, -1)
        with torch.autocast("cuda", dtype=torch.float16, enabled=w.is_cuda):
            x = self.band_split(x); _, t, b, d = x.shape
            for tt, ff in self.layers:
                x = tt(x.transpose(1, 2).reshape(b, t, d), self.rot(t, x)).view(1, b, t, d).transpose(1, 2); x = ff(x.reshape(t, b, d), self.rot(b, x)).view(1, t, b, d)
            x = self.final_norm(x); out = []
        for m in self.mask_estimators:      # one after the other: 53 of them do not fit together
            with torch.autocast("cuda", dtype=torch.float16, enabled=w.is_cuda): q = m(x)
            q = torch.view_as_complex(q[0].float().reshape(t, f, c, 2).contiguous()).permute(2, 1, 0) * z; q[:, 0] = 0
            out.append(torch.istft(q, 2048, self.hop, 2048, win, length=w.shape[-1]))
        return torch.stack(out)

KIND = {"vocals": (441, 352800), "gender": (441, 352800), "mega": (512, 441000)}

def main():
    ap = argparse.ArgumentParser(); ap.add_argument("-song", required=True); ap.add_argument("-out", required=True); ap.add_argument("-job", required=True); ap.add_argument("-device", default="auto"); ap.add_argument("-wait", type=int, default=1); a = ap.parse_args()
    job = json.load(open(a.job, encoding="utf-8-sig")); dev = ("cuda" if torch.cuda.is_available() else "cpu") if a.device == "auto" else a.device
    if dev == "cpu": torch.set_num_threads(max(1, os.cpu_count() or 1))
    else: torch.backends.cuda.matmul.allow_tf32 = True
    N = os.path.getsize(a.song) // 8; song = np.memmap(a.song, np.float32, "r", shape=(N, 2)); nets = []; at = {"p": 0, "q": False}
    log("DEVICE " + (torch.cuda.get_device_name(0) if dev == "cuda" else "processor (slow, no NVIDIA card)"))
    for s in job["steps"]:
        log("LOADING " + os.path.basename(s["model"])); sd = torch.load(s["model"], map_location="cpu", weights_only=True, mmap=True); sd = sd.get("state_dict", sd.get("state", sd)); hop, size = KIND[s["kind"]]
        net = Roformer(sd, s["heads"], hop).float().eval().to(dev); nets.append((s["kind"], net, size)); del sd
        for p in net.parameters(): p.requires_grad_(False)
    last = nets[-1]; ns = len(last[1].mask_estimators); size = min(n[2] for n in nets); B = int(float(job.get("margin", 1.0)) * SR); step = size - 2 * B; X = SR // 10
    os.makedirs(a.out, exist_ok=True); outs = [np.memmap(os.path.join(a.out, "%s.f32" % (i if i < ns else "rest")), np.float32, "w+", shape=(max(1, N), 2)) for i in range(ns + 1)]
    count = max(1, (N + step - 1) // step); todo = set(range(count)); log("READY %d %d %d" % (N, count, step))
    def listen():
        for l in sys.stdin:
            if l.startswith("P "): at["p"] = int(float(l[2:]))
            elif l.startswith("Q"): break
        at["q"] = True
    t0 = time.time(); done = 0
    if a.wait: threading.Thread(target=listen, daemon=True).start()
    ramp = torch.linspace(0, 1, X, device=dev)
    def run(w):         # 2 x size -> (stems, rest)
        music = None
        if len(nets) == 2: v = nets[0][1](w)[0]; music = w - v; w = v
        y = last[1](w); return y, (music if music is not None else w - y.sum(0))
    with torch.inference_mode():
        while todo and not at["q"]:
            here = max(0, min(count - 1, at["p"] // step)); k = min(todo, key=lambda i: (i < here, i if i >= here else -i)); todo.discard(k); s0 = k * step - B; w = np.zeros((size, 2), np.float32); a0, a1 = max(0, s0), min(N, s0 + size); w[a0 - s0:a1 - s0] = song[a0:a1]
            if s0 < 0 and N > 2 * B: w[:-s0] = song[1:-s0 + 1][::-1]                      # the ends are mirrored
            if a1 < s0 + size and a1 - s0 > size // 2: r = s0 + size - a1; q = song[max(0, N - r - 1):N - 1][::-1]; w[a1 - s0:a1 - s0 + len(q)] = q
            x = torch.from_numpy(w.T.copy()).to(dev)
            if float(x.abs().max()) < 1e-5: y = torch.zeros(ns, 2, size, device=dev); rest = x
            else: y, rest = run(x)
            y = torch.cat((y, rest[None]), 0); g = torch.zeros(size, device=dev); g[B:B + step] = 1; h = X // 2
            if k > 0: g[B - h:B - h + X] = ramp
            if k < count - 1: g[B + step - h:B + step - h + X] = 1 - ramp
            f0, f1 = max(0, k * step - h), min(N, (k + 1) * step + X - h)
            y = torch.nan_to_num(y * g)[:, :, f0 - s0:f1 - s0].float().cpu().numpy()
            for i in range(ns + 1): outs[i][f0:f1] += y[i].T
            done += 1; log("OK %d %d" % (k * step, min(N, (k + 1) * step))); log("SPEED %.2f" % (done * step / SR / max(1e-3, time.time() - t0)))
    for o in outs: o.flush()
    log("DONE" if not todo else "STOPPED")

if __name__ == "__main__":
    try: main()
    except Exception as e:
        t = str(e); log("ERROR " + ("the graphics card does not have enough free memory: close other programs, or choose fewer stems." if "out of memory" in t.lower() else t.replace("\n", " ")[:600])); sys.exit(1)
