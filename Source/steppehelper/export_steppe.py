#!/usr/bin/env python3
"""FFmpeg Forge - writes the ONNX graphs that let ForgeWinky (ONNX Runtime) run Steppe 2.1 without Python.

  git clone https://github.com/TensorForger/ComfyUI-Steppe                 (MIT, TensorForger)
  huggingface.co/TensorForger/AyVAE-2D           ayvae_2d.safetensors                           (MIT)
  huggingface.co/TensorForger/Steppe-AyVAE-2D    steppe_ayvae_recursive_100M_1step.safetensors  (MIT)
  pip install torch onnx onnxruntime safetensors opencv-python-headless
  python export_steppe.py <ComfyUI-Steppe folder> <folder of the two weight files> <output folder>

The graphs hold no weights: they read them in steppe.safetensors, which holds the tensors in use of the two official files,
byte for byte (the opacity encoder, the opacity decoder and the two other decoders are left out).
One graph per enlargement: picture -> AyVAE encoder -> Steppe Recursive 100M (once for x2, twice for x4) -> AyVAE decoder.
Same calculation as the official package, for an opaque picture, sharpness -1 (automatic) and guidance 1. The parts that
the official code cuts in bands to save memory are written in one piece, and the noise is an input.
"""
import json, os, struct, sys
import onnx, torch
import torch.nn.functional as F
from onnx import TensorProto

repo, weights, out = sys.argv[1:4]
sys.path.insert(0, repo)
from steppe import load_ayvae, load_upscaler
from steppe.flux_transformer import TransformerBlock, align_source
from steppe.ayvae import LocalNorm, ShiftedWindow, WindowAttention, WitDecoder

DATA, VAE, UP = 'steppe.safetensors', 'ayvae_2d.safetensors', 'steppe_ayvae_recursive_100M_1step.safetensors'


def attention(q, k, v, bias=None):
    a = q @ (k.permute(0, 2, 1) if k.ndim == 3 else k.permute(0, 1, 3, 2)) / q.shape[-1] ** 0.5
    return torch.softmax(a if bias is None else a + bias, -1) @ v


def rms(x, eps):
    return x / (x.square().mean(-1, keepdim=True) + eps).sqrt()


def split(x, c):          # N H W C -> windows of 64 tokens
    h, w = x.shape[1], x.shape[2]
    return x.reshape(1, h // 8, 8, w // 8, 8, c).permute(0, 1, 3, 2, 4, 5).reshape(-1, 64, c)


def merge(x, h, w, c):
    return x.reshape(1, h // 8, w // 8, 8, 8, c).permute(0, 1, 3, 2, 4, 5).reshape(1, h, w, c)


def roll(x, s):
    if s > 0: x = torch.cat((x[:, s:], x[:, :s]), 1); return torch.cat((x[:, :, s:], x[:, :, :s]), 2)
    x = torch.cat((x[:, s:], x[:, :s]), 1); return torch.cat((x[:, :, s:], x[:, :, :s]), 2)


def block(self, x, cond, mask):
    h, w, d = x.shape[1], x.shape[2], self.qkv.in_features
    sa, ka, ga, sf, kf, gf = self.modulation(cond)[:, None, None, :].chunk(6, -1)
    y = roll(x, 4) if self.shift else x
    q, k, v = self.qkv(split(self.norm(y) * (1 + ka) + sa, d)).reshape(-1, 64, 3, self.heads, self.head_dim).permute(2, 0, 3, 1, 4).unbind(0)
    bias = self.relative_bias[:, self.relative_index][None]
    if self.shift: bias = bias + mask[:, None]
    y = attention(rms(q, 1e-6) * self.query_norm.weight, rms(k, 1e-6) * self.key_norm.weight, v, bias)
    y = merge(self.attention_output(y.permute(0, 2, 1, 3).reshape(-1, 64, d)), h, w, d)
    x = x + ga * (roll(y, -4) if self.shift else y)
    y = self.feed_forward_conv(self.feed_forward_input(self.norm(x) * (1 + kf) + sf).permute(0, 3, 1, 2)).permute(0, 2, 3, 1)
    return x + gf * self.feed_forward_output(F.gelu(y, approximate='tanh'))


def window_attention(self, x):          # sizes are multiples of 8 here
    c, h, w = self.q.in_channels, x.shape[2], x.shape[3]
    n = self.norm(x)
    q, k, v = (split(f(n).permute(0, 2, 3, 1), c) for f in (self.q, self.k, self.v))
    return x + self.proj_out(merge(attention(q, k, v), h, w, c).permute(0, 3, 1, 2))


def shifted_window(self, x):
    c, h, w, s = self.qkv.in_features, x.shape[2], x.shape[3], self.shift
    x = x.permute(0, 2, 3, 1)
    y = F.pad(self.norm(x), (0, 0, s, s, s, s)) if s else self.norm(x)
    q, k, v = self.qkv(split(y, c)).reshape(-1, 64, 3, c // 64, 64).permute(2, 0, 3, 1, 4).unbind(0)
    eps = torch.finfo(torch.float32).eps
    y = self.project(attention(rms(q, eps), rms(k, eps), v).permute(0, 2, 1, 3).reshape(-1, 64, c))
    y = merge(y, h + 2 * s, w + 2 * s, c)
    if s: y = y[:, s:-s, s:-s]
    x = x + 0.2 * y
    e = self.expand(x)
    return (x + 0.2 * self.reduce(e + self.spatial(e.permute(0, 3, 1, 2)).permute(0, 2, 3, 1))).permute(0, 3, 1, 2)


def modulate(features, parameters, scale):          # one value per latent cell, repeated over its pixels
    shift, gain = parameters.chunk(2, 1)
    up = lambda v: F.interpolate(v, scale_factor=float(scale), mode='nearest')
    return up(shift) + features * (1 + up(gain))


def local_norm(self, x):
    return F.layer_norm(x.permute(0, 2, 3, 1), self.normalized_shape, self.weight, self.bias, self.eps).permute(0, 3, 1, 2)


def head(self, hidden, codes):
    p = self.condition(codes); low, high = p[:, :2 * self.middle], p[:, 2 * self.middle:]
    x = self[4](modulate(self[3](self[2](hidden)), low, 2))
    return self[9](self[8](self[7](modulate(self[6](self[5](x)), high, 4))))


class Steppe(torch.nn.Module):
    def __init__(self, passes):
        super().__init__()
        self.passes = passes
        self.vae = load_ayvae(os.path.join(weights, VAE), dtype=torch.float32)
        up = load_upscaler(os.path.join(weights, UP), dtype=torch.float32)
        self.encoder, self.decoder, self.up = self.vae.encoder.rgb, self.vae.components['wit'].network, up.model
        with torch.no_grad():
            plane = self.vae.encoder.encode_alpha(torch.ones(1, 1, 768, 768))[:, :, 48:49, 48:49]          # code of "opaque", away from the borders
            one, no = torch.ones(1), torch.zeros(1, dtype=torch.bool)
            cond = self.up.conditioning(one, torch.zeros(1), no, one)
        self.register_buffer('opaque', plane.clone()); self.register_buffer('cond', cond.clone())
        for m in self.modules():
            if isinstance(m, TransformerBlock): m.forward = block.__get__(m)
            if isinstance(m, WindowAttention): m.forward = window_attention.__get__(m)
            if isinstance(m, ShiftedWindow): m.forward = shifted_window.__get__(m)
            if isinstance(m, LocalNorm): m.forward = local_norm.__get__(m)
            if isinstance(m, WitDecoder): m.head = head.__get__(m)

    def alpha(self, rgb): return self.opaque.expand(-1, -1, rgb.shape[2], rgb.shape[3])

    def enlarge(self, rgb, noise):
        s = self.up.stats
        x = (torch.cat((rgb, self.alpha(rgb)), 1) - s.center) / s.scale
        base = align_source(x); h, w = noise.shape[2], noise.shape[3]
        t = (self.up.input_conv(torch.cat((noise, base), 1)) + self.up.source_encoder(x)).permute(0, 2, 3, 1)
        # shifted windows: tokens see each other only inside their region
        ry = (torch.arange(h) >= h - 8).long() + (torch.arange(h) >= h - 4).long(); rx = (torch.arange(w) >= w - 8).long() + (torch.arange(w) >= w - 4).long()
        region = split((ry[:, None] * 3 + rx[None])[None, :, :, None].float(), 1)
        mask = (region != region.permute(0, 2, 1)).float() * -1e4
        for b in self.up.blocks: t = b(t, self.cond, mask)
        shift, scale = self.up.output_modulation(self.cond)[:, None, None, :].chunk(2, -1)
        v = self.up.output(self.up.output_norm(t) * (1 + scale) + shift).permute(0, 3, 1, 2)
        return (base * s.scale + s.center + (noise - v) * s.residual)[:, :32]

    def forward(self, x, *noise):
        raw = self.encoder(x * 2 - 1)[:, :32]
        for n in noise: raw = self.enlarge(raw, n)
        return self.decoder(torch.cat((raw, self.alpha(raw)), 1))[:, :3] * 0.5 + 0.5


def offsets(name):
    f = open(os.path.join(out, name), 'rb'); n = struct.unpack('<Q', f.read(8))[0]; head = json.loads(f.read(n)); head.pop('__metadata__', None)
    return {k: (name, v['dtype'], v['shape'], 8 + n + v['data_offsets'][0], v['data_offsets'][1] - v['data_offsets'][0]) for k, v in head.items()}


def main():
    os.makedirs(out, exist_ok=True); table = {}; kept = {}
    from safetensors import safe_open
    from safetensors.torch import save_file
    for name, pre in ((VAE, (('encoder.rgb.', 'encoder.'), ('decoder.wit.', 'decoder.'))), (UP, (('', 'up.'),))):
        with safe_open(os.path.join(weights, name), 'pt') as f:
            for k in f.keys():
                for a, b in pre:
                    if k.startswith(a): kept[b + k[len(a):]] = f.get_tensor(k).contiguous()
    save_file(kept, os.path.join(out, DATA), {'format': 'pt', 'source': 'TensorForger/AyVAE-2D ayvae_2d.safetensors and TensorForger/Steppe-AyVAE-2D ' + UP, 'license': 'MIT, Copyright (c) 2026 TensorForger; AyVAE adapted from KVAE-2D-3.0, MIT, Copyright (c) Kandinsky Lab'})
    table = offsets(DATA)
    for passes in (1, 2):
        net = Steppe(passes).eval(); path = os.path.join(out, 'steppe_x%d.onnx' % (2 ** passes)); x = torch.rand(1, 3, 128, 192)
        noise = [torch.randn(1, 48, 128 // 8 * 2 ** (i + 1), 192 // 8 * 2 ** (i + 1)) for i in range(passes)]; names = ['noise%d' % (i + 1) for i in range(passes)]
        axes = {'input': {2: 'height', 3: 'width'}, 'output': {2: 'oh', 3: 'ow'}}; axes.update({n: {2: n + 'h', 3: n + 'w'} for n in names})
        with torch.inference_mode(): torch.onnx.export(net, (x, *noise), path, opset_version=17, input_names=['input'] + names, output_names=['output'], dynamo=False, dynamic_axes=axes, do_constant_folding=False, keep_initializers_as_inputs=False)
        g = onnx.load(path); casts = []; inside = 0; linked = 0; own = dict(net.state_dict())
        for t in g.graph.initializer:
            e = table.get(t.name)
            if e is None: inside += len(t.raw_data); continue
            name, dtype, shape, start, size = e; assert list(t.dims) == shape and dtype in ('BF16', 'F32'), (t.name, dtype, shape)
            t.ClearField('raw_data'); t.ClearField('float_data'); t.data_location = TensorProto.EXTERNAL; del t.external_data[:]
            for k, v in (('location', name), ('offset', start), ('length', size)): a = t.external_data.add(); a.key = k; a.value = str(v)
            linked += size
            if dtype == 'BF16':
                n = t.name; t.name = n + ':bf16'; t.data_type = TensorProto.BFLOAT16; casts.append(onnx.helper.make_node('Cast', [t.name], [n], to=TensorProto.FLOAT))
        nodes = casts + list(g.graph.node); del g.graph.node[:]; g.graph.node.extend(nodes); g.producer_name = 'FFmpeg Forge export_steppe.py'
        onnx.save(g, path); print('%s  %.2f MB, %.1f MB read in the official files, %d nodes, %d bytes of constants' % (path, os.path.getsize(path) / 1e6, linked / 1e6, len(nodes), inside))


if __name__ == '__main__': main()
