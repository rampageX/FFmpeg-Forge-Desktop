# FFmpeg Forge 2027.0 - loads every upscaling and restoration model of OpenModelDB (openmodeldb.info).
#   net = load(path)   ->  .model (NCHW 0..1; NCTHW for the models that read several frames), .scale, .inch, .outch, .frames, .name, .half, .mult
# The architectures come from spandrel (MIT, chaiNNer) and spandrel_extra_arches (their own licences); the ones spandrel does not know are below:
#   SOF-VSR for traiNNer (victorca25, Apache-2.0, after L. Wang et al.), TSCUNet and its SCUNet blocks (aaf6aa, Apache-2.0, after K. Zhang et al.),
#   HMA (korouuuuu, MIT), EDSR and SRResNet (written for FFmpeg Forge after the papers and the key names of BasicSR).
import math, re, os
import numpy as np
import torch
import torch.nn as nn
import torch.nn.functional as F


class Net:
    def __init__(self, model, scale, inch=3, outch=3, frames=1, name="?", half=True, mult=1, bf16=True):
        self.model, self.scale, self.inch, self.outch, self.frames, self.name, self.half, self.mult, self.bf16 = model.eval(), int(scale), inch, outch, frames, name, half, mult, bf16
        for p in self.model.parameters(): p.requires_grad_(False)


# ------------------------------------------------------------------------------------------------ EDSR, SRResNet
class _Res(nn.Module):
    def __init__(self, nf, k=1.0):
        super().__init__(); self.conv1 = nn.Conv2d(nf, nf, 3, 1, 1); self.conv2 = nn.Conv2d(nf, nf, 3, 1, 1); self.k = k
    def forward(self, x): return x + self.conv2(F.relu(self.conv1(x))) * self.k

class _Up(nn.Sequential):
    def __init__(self, s, nf):
        m = []
        if s & (s - 1) == 0:
            for _ in range(int(math.log2(s))): m += [nn.Conv2d(nf, 4 * nf, 3, 1, 1), nn.PixelShuffle(2)]
        else: m += [nn.Conv2d(nf, s * s * nf, 3, 1, 1), nn.PixelShuffle(s)]
        super().__init__(*m)

class EDSR(nn.Module):
    def __init__(self, sd):
        super().__init__(); nf, ci = sd["conv_first.weight"].shape[:2]; nb = 1 + max(int(k.split(".")[1]) for k in sd if k.startswith("body.")); co = sd["conv_last.weight"].shape[0]
        ups = [k for k in sd if k.startswith("upsample.") and k.endswith("weight")]; s = 1
        for k in ups: s *= int(round(math.sqrt(sd[k].shape[0] / nf)))
        self.scale = s; self.k = 0.1 if nf >= 256 else 1.0
        self.conv_first = nn.Conv2d(ci, nf, 3, 1, 1); self.body = nn.Sequential(*[_Res(nf, self.k) for _ in range(nb)]); self.conv_after_body = nn.Conv2d(nf, nf, 3, 1, 1); self.upsample = _Up(s, nf); self.conv_last = nn.Conv2d(nf, co, 3, 1, 1)
        self.register_buffer("mean", torch.tensor([0.4488, 0.4371, 0.4040]).view(1, 3, 1, 1), persistent=False)
        self.load_state_dict({k: v for k, v in sd.items() if k not in ("mean",)}, strict=True)
    def forward(self, x):
        x = (x - self.mean) * 255.0; f = self.conv_first(x); f = self.conv_after_body(self.body(f)) + f; return self.conv_last(self.upsample(f)) / 255.0 + self.mean

class SRResNet(nn.Module):
    """MSRResNet of BasicSR / traiNNer (keys conv_first, body or recon_trunk, upconv1, HRconv or conv_hr, conv_last)."""
    def __init__(self, sd):
        super().__init__(); sd = {k.replace("recon_trunk.", "body.").replace("HRconv.", "conv_hr."): v for k, v in sd.items()}
        nf, ci = sd["conv_first.weight"].shape[:2]; nb = 1 + max(int(k.split(".")[1]) for k in sd if k.startswith("body.")); r = int(round(math.sqrt(sd["upconv1.weight"].shape[0] / nf))); self.two = "upconv2.weight" in sd; self.scale = r * (2 if self.two else 1)
        self.conv_first = nn.Conv2d(ci, nf, 3, 1, 1); self.body = nn.Sequential(*[_Res(nf) for _ in range(nb)]); self.upconv1 = nn.Conv2d(nf, nf * r * r, 3, 1, 1)
        if self.two: self.upconv2 = nn.Conv2d(nf, nf * 4, 3, 1, 1)
        self.conv_hr = nn.Conv2d(nf, nf, 3, 1, 1); self.conv_last = nn.Conv2d(nf, sd["conv_last.weight"].shape[0], 3, 1, 1); self.ps = nn.PixelShuffle(r); self.load_state_dict(sd, strict=True)
    def forward(self, x):
        l = lambda t: F.leaky_relu(t, 0.1); f = self.body(l(self.conv_first(x))); f = l(self.ps(self.upconv1(f)))
        if self.two: f = l(self.ps(self.upconv2(f)))
        return self.conv_last(l(self.conv_hr(f))) + F.interpolate(x, scale_factor=self.scale, mode="bilinear", align_corners=False)


# ------------------------------------------------------------------------------------------------ SOF-VSR (traiNNer)
def _warp(im, flow):
    b, _, h, w = im.shape; gy, gx = torch.meshgrid(torch.linspace(-1, 1, h, device=im.device, dtype=im.dtype), torch.linspace(-1, 1, w, device=im.device, dtype=im.dtype), indexing="ij")
    g = torch.stack((gx + flow[:, 0] * 31 / (w - 1), gy + flow[:, 1] * 31 / (h - 1)), 3)
    return F.grid_sample(im, g, padding_mode="border", mode="bilinear", align_corners=True)

class _ShufB(nn.Module):
    def __init__(self, c):
        super().__init__(); c //= 2; self.body = nn.Sequential(nn.Conv2d(c, c, 1, bias=False), nn.LeakyReLU(0.1), nn.Conv2d(c, c, 3, 1, 1, bias=False, groups=c), nn.Conv2d(c, c, 1, bias=False), nn.LeakyReLU(0.1))
    def forward(self, x):
        a, b = x.chunk(2, 1); y = torch.cat((a, self.body(b)), 1); n, c, h, w = y.shape; return y.view(n, 2, c // 2, h, w).transpose(1, 2).reshape(n, c, h, w)

class _Cas(nn.Module):
    def __init__(self, n, c): super().__init__(); self.body = nn.Sequential(*[_ShufB(c) for _ in range(n)])
    def forward(self, x): return self.body(x)

def _sofup(scale, c):
    r = {4: [2, 2], 3: [3], 2: [2], 1: []}[scale]; m = []; i = c
    for q in r: m += [nn.Conv2d(i, 64 * q * q, 1, bias=False), nn.PixelShuffle(q), nn.LeakyReLU(0.1)]; i = 64
    return m or [nn.Conv2d(c, 64, 1, bias=False), nn.LeakyReLU(0.1)]

class _Ofr(nn.Module):
    def __init__(self, scale, c, ic):
        super().__init__(); self.scale = scale; self.RNN1 = nn.Sequential(nn.Conv2d(2 * (ic + 1), c, 3, 1, 1, bias=False), nn.LeakyReLU(0.1), _Cas(3, c)); self.RNN2 = nn.Sequential(nn.Conv2d(c, 2 * ic, 3, 1, 1, bias=False))
        self.SR = nn.Sequential(_Cas(3, c), *_sofup(scale, c), nn.Conv2d(64, 2 * ic, 3, 1, 1, bias=False))
    def forward(self, x):
        a = F.avg_pool2d(x, 2); b, _, h, w = a.shape; f1 = self.RNN2(self.RNN1(torch.cat((a, torch.zeros(b, 2, h, w, device=x.device, dtype=x.dtype)), 1)))
        f1 = F.interpolate(f1, size=x.shape[2:], mode="bilinear", align_corners=False) * 2
        f2 = self.RNN2(self.RNN1(torch.cat((_warp(x[:, 0:1], f1), x[:, 1:2], f1), 1))) + f1
        return self.SR(self.RNN1(torch.cat((_warp(x[:, 0:1], f2), x[:, 1:2], f2), 1))) + F.interpolate(f2, scale_factor=self.scale, mode="bilinear", align_corners=False) * self.scale

class _SrNet(nn.Module):
    def __init__(self, inc, scale, c, ic): super().__init__(); self.body = nn.Sequential(nn.Conv2d(inc, c, 3, 1, 1, bias=False), nn.LeakyReLU(0.1), _Cas(8, c), *_sofup(scale, c), nn.Conv2d(64, ic, 3, 1, 1))
    def forward(self, x): return self.body(x)

class SOFVSR(nn.Module):
    def __init__(self, sd):
        super().__init__(); w = sd["OFR.RNN1.0.weight"]; c = w.shape[0]; ic = w.shape[1] // 2 - 1; ups = [sd[k].shape[0] for k in sd if re.match(r"OFR\.SR\.\d+\.weight$", k)]
        # sizes 64*q*q of the convolutions before each PixelShuffle; the last one gives the flows
        s = 1
        for n in ups[:-1]: s *= int(round(math.sqrt(n / 64)))
        self.scale = s; self.ic = ic; self.OFR = _Ofr(s, c, ic); sr = {k[3:]: v for k, v in sd.items() if k.startswith("SR.")}
        if "body.0.weight" in sr: inc = sr["body.0.weight"].shape[1]; self.SR = _SrNet(inc, s, c, ic); self.SR.load_state_dict(sr, strict=True); self.kind = "SOF-VSR"
        else:
            import spandrel
            d = spandrel.ModelLoader().load_from_state_dict(sr); inc = d.input_channels; self.SR = d.model; self.kind = "SOF-VSR " + d.architecture.name
            if d.scale != s: raise ValueError("SOF-VSR: unexpected scale %s / %s" % (d.scale, s))
        self.frames = (inc // ic - 1) // (s * s) + 1; self.OFR.load_state_dict({k[4:]: v for k, v in sd.items() if k.startswith("OFR.")}, strict=True)
    def forward(self, x):       # x: b c t h w
        x = x.transpose(1, 2); b, n, c, h, w = x.shape; m = n // 2; s = self.scale; oth = [i for i in range(n) if i != m]; fl = self.OFR(torch.cat([torch.cat((x[:, i], x[:, m]), 1) for i in oth], 0)).reshape(-1, b, 2, h * s, w * s); cube = [x[:, m]]
        for k, i in enumerate(oth):
            for a in range(s):
                for e in range(s): cube.append(_warp(x[:, i], fl[k][:, :, a::s, e::s] / s))
        return self.SR(torch.cat(cube, 1))

class _T5(nn.Module):
    """b c t h w -> b t c h w for TSCUNet"""
    def __init__(self, m): super().__init__(); self.m = m
    def forward(self, x): return self.m(x.transpose(1, 2).contiguous())


# ------------------------------------------------------------------------------------------------ TSCUNet
def _tscunet():
    from einops import rearrange
    from einops.layers.torch import Rearrange, Reduce
    import torch.utils.checkpoint as checkpoint
    try: from timm.layers import trunc_normal_, DropPath, to_2tuple
    except ImportError: from timm.models.layers import trunc_normal_, DropPath, to_2tuple


    class WMSA(nn.Module):
        """ Self-attention module in Swin Transformer
        """

        def __init__(self, input_dim, output_dim, head_dim, window_size, type):
            super(WMSA, self).__init__()
            self.input_dim = input_dim
            self.output_dim = output_dim
            self.head_dim = head_dim 
            self.scale = self.head_dim ** -0.5
            self.n_heads = input_dim//head_dim
            self.window_size = window_size
            self.type=type
            self.embedding_layer = nn.Linear(self.input_dim, 3*self.input_dim, bias=True)

            # TODO recover
            # self.relative_position_params = nn.Parameter(torch.zeros(self.n_heads, 2 * window_size - 1, 2 * window_size -1))
            self.relative_position_params = nn.Parameter(torch.zeros((2 * window_size - 1)*(2 * window_size -1), self.n_heads))

            self.linear = nn.Linear(self.input_dim, self.output_dim)

            trunc_normal_(self.relative_position_params, std=.02)
            self.relative_position_params = torch.nn.Parameter(self.relative_position_params.view(2*window_size-1, 2*window_size-1, self.n_heads).transpose(1,2).transpose(0,1))

        def generate_mask(self, h, w, p, shift):
            """ generating the mask of SW-MSA
            Args:
                shift: shift parameters in CyclicShift.
            Returns:
                attn_mask: should be (1 1 w p p),
            """
            # supporting sqaure.
            attn_mask = torch.zeros(h, w, p, p, p, p, dtype=torch.bool, device=self.relative_position_params.device)
            if self.type == 'W':
                return attn_mask

            s = p - shift
            attn_mask[-1, :, :s, :, s:, :] = True
            attn_mask[-1, :, s:, :, :s, :] = True
            attn_mask[:, -1, :, :s, :, s:] = True
            attn_mask[:, -1, :, s:, :, :s] = True
            attn_mask = rearrange(attn_mask, 'w1 w2 p1 p2 p3 p4 -> 1 1 (w1 w2) (p1 p2) (p3 p4)')
            return attn_mask

        def forward(self, x):
            """ Forward pass of Window Multi-head Self-attention module.
            Args:
                x: input tensor with shape of [b h w c];
                attn_mask: attention mask, fill -inf where the value is True; 
            Returns:
                output: tensor shape [b h w c]
            """
            if self.type!='W': x = torch.roll(x, shifts=(-(self.window_size//2), -(self.window_size//2)), dims=(1,2))
            x = rearrange(x, 'b (w1 p1) (w2 p2) c -> b w1 w2 p1 p2 c', p1=self.window_size, p2=self.window_size)
            h_windows = x.size(1)
            w_windows = x.size(2)
            # sqaure validation
            # assert h_windows == w_windows

            x = rearrange(x, 'b w1 w2 p1 p2 c -> b (w1 w2) (p1 p2) c', p1=self.window_size, p2=self.window_size)
            qkv = self.embedding_layer(x)
            q, k, v = rearrange(qkv, 'b nw np (threeh c) -> threeh b nw np c', c=self.head_dim).chunk(3, dim=0)
            sim = torch.einsum('hbwpc,hbwqc->hbwpq', q, k) * self.scale
            # Adding learnable relative embedding
            sim = sim + rearrange(self.relative_embedding(), 'h p q -> h 1 1 p q')
            # Using Attn Mask to distinguish different subwindows.
            if self.type != 'W':
                attn_mask = self.generate_mask(h_windows, w_windows, self.window_size, shift=self.window_size//2)
                sim = sim.masked_fill_(attn_mask, float("-inf"))

            probs = nn.functional.softmax(sim, dim=-1)
            output = torch.einsum('hbwij,hbwjc->hbwic', probs, v)
            output = rearrange(output, 'h b w p c -> b w p (h c)')
            output = self.linear(output)
            output = rearrange(output, 'b (w1 w2) (p1 p2) c -> b (w1 p1) (w2 p2) c', w1=h_windows, p1=self.window_size)

            if self.type!='W': output = torch.roll(output, shifts=(self.window_size//2, self.window_size//2), dims=(1,2))
            return output

        def relative_embedding(self):
            cord = torch.tensor(np.array([[i, j] for i in range(self.window_size) for j in range(self.window_size)]))
            relation = cord[:, None, :] - cord[None, :, :] + self.window_size -1
            # negative is allowed
            return self.relative_position_params[:, relation[:,:,0].long(), relation[:,:,1].long()]


    class Block(nn.Module):
        def __init__(self, input_dim, output_dim, head_dim, window_size, drop_path, type='W', input_resolution=None):
            """ SwinTransformer Block
            """
            super(Block, self).__init__()
            self.input_dim = input_dim
            self.output_dim = output_dim
            assert type in ['W', 'SW']
            self.type = type
            if input_resolution <= window_size:
                self.type = 'W'

            #print("Block Initial Type: {}, drop_path_rate:{:.6f}".format(self.type, drop_path))
            self.ln1 = nn.LayerNorm(input_dim)
            self.msa = WMSA(input_dim, input_dim, head_dim, window_size, self.type)
            self.drop_path = DropPath(drop_path) if drop_path > 0. else nn.Identity()
            self.ln2 = nn.LayerNorm(input_dim)
            self.mlp = nn.Sequential(
                nn.Linear(input_dim, 4 * input_dim),
                nn.GELU(),
                nn.Linear(4 * input_dim, output_dim),
            )

        def forward(self, x):
            x = x + self.drop_path(self.msa(self.ln1(x)))
            x = x + self.drop_path(self.mlp(self.ln2(x)))
            return x

    class GaussianNoise(nn.Module):
        def __init__(self, sigma=0.1):
            super().__init__()
            self.sigma = sigma

        def forward(self, x):
            if self.sigma != 0 and self.training:
                noise = torch.randn_like(x, device=x.device, dtype=x.dtype) * self.sigma
                x = ((noise + x).detach() - x).detach() + x
            return x

    class ConvTransBlock(nn.Module):
        def __init__(self, conv_dim, trans_dim, head_dim, window_size, drop_path, type='W', input_resolution=None, noise=True):
            """ SwinTransformer and Conv Block
            """
            super(ConvTransBlock, self).__init__()
            self.conv_dim = conv_dim
            self.trans_dim = trans_dim
            self.head_dim = head_dim
            self.window_size = window_size
            self.drop_path = drop_path
            self.type = type
            self.input_resolution = input_resolution

            assert self.type in ['W', 'SW']
            if self.input_resolution <= self.window_size:
                self.type = 'W'

            self.trans_block = Block(self.trans_dim, self.trans_dim, self.head_dim, self.window_size, self.drop_path, self.type, self.input_resolution)
            self.conv1_1 = nn.Conv2d(self.conv_dim+self.trans_dim, self.conv_dim+self.trans_dim, 1, 1, 0, bias=True)
            self.conv1_2 = nn.Conv2d(self.conv_dim+self.trans_dim, self.conv_dim+self.trans_dim, 1, 1, 0, bias=True)

            self.conv_block = nn.Sequential(
                    nn.Conv2d(self.conv_dim, self.conv_dim, 3, 1, 1, bias=False),
                    nn.ReLU(True),
                    nn.Conv2d(self.conv_dim, self.conv_dim, 3, 1, 1, bias=False)
                    )
        
            self.noise = nn.Identity()
            if noise:
                self.noise = GaussianNoise(0.05)

        def forward(self, x):
            conv_x, trans_x = torch.split(self.conv1_1(x), (self.conv_dim, self.trans_dim), dim=1)
            conv_x = self.conv_block(conv_x) + conv_x
            trans_x = Rearrange('b c h w -> b h w c')(trans_x)
            trans_x = self.trans_block(trans_x)
            trans_x = Rearrange('b h w c -> b c h w')(trans_x)
            res = self.conv1_2(torch.cat((conv_x, trans_x), dim=1))
            x = self.noise(x + res)

            return x


    class Upconv(nn.Module):
        def __init__(self, dim, out_dim, scale=2, a=0, b=0, bias=False, blur=False):
            super(Upconv, self).__init__()
            self.scale = scale

            self.up = []
            for _ in range(int(math.log2(self.scale))):
                self.up += [nn.Upsample(scale_factor=2, mode='nearest'), nn.Conv2d(dim, dim, 3, 1, 1), nn.LeakyReLU(0.2, True)]
                if blur:
                    self.up += [nn.ReplicationPad2d((1,0,1,0)), nn.AvgPool2d(2, stride=1)]
            self.up += [nn.Conv2d(dim, out_dim, 3, 1, 1), nn.LeakyReLU(0.2, True)]
            self.up = nn.Sequential(*self.up)
    
        def forward(self, x):
            x = self.up(x)
            return x

    class ResidualDenseBlock_(nn.Module):
        """Residual Dense Block.

        Used in RRDB block in ESRGAN.

        Args:
            num_feat (int): Channel number of intermediate features.
            num_grow_ch (int): Channels for each growth.
        """

        def __init__(self, num_feat=64, num_grow_ch=32):
            super(ResidualDenseBlock_, self).__init__()
            self.conv1 = nn.Conv2d(num_feat, num_grow_ch, 3, 1, 1)
            self.conv2 = nn.Conv2d(num_feat + num_grow_ch, num_grow_ch, 3, 1, 1)
            self.conv3 = nn.Conv2d(num_feat + 2 * num_grow_ch, num_grow_ch, 3, 1, 1)
            self.conv4 = nn.Conv2d(num_feat + 3 * num_grow_ch, num_grow_ch, 3, 1, 1)
            self.conv5 = nn.Conv2d(num_feat + 4 * num_grow_ch, num_feat, 3, 1, 1)
            self.lrelu = nn.LeakyReLU(negative_slope=0.2, inplace=True)

        def forward(self, x):
            x1 = self.lrelu(self.conv1(x))
            x2 = self.lrelu(self.conv2(torch.cat((x, x1), 1)))
            x3 = self.lrelu(self.conv3(torch.cat((x, x1, x2), 1)))
            x4 = self.lrelu(self.conv4(torch.cat((x, x1, x2, x3), 1)))
            x5 = self.conv5(torch.cat((x, x1, x2, x3, x4), 1))
            # Empirically, we use 0.2 to scale the residual for better performance
            return x5 * 0.2 + x

    class RRDB_(nn.Module):
        """Residual in Residual Dense Block.

        Used in RRDB-Net in ESRGAN.

        Args:
            num_feat (int): Channel number of intermediate features.
            num_grow_ch (int): Channels for each growth.
        """

        def __init__(self, num_feat, num_grow_ch=32):
            super(RRDB_, self).__init__()
            self.rdb1 = ResidualDenseBlock_(num_feat, num_grow_ch)
            self.rdb2 = ResidualDenseBlock_(num_feat, num_grow_ch)
            self.rdb3 = ResidualDenseBlock_(num_feat, num_grow_ch)

        def forward(self, x):
            out = self.rdb1(x)
            out = self.rdb2(out)
            out = self.rdb3(out)
            # Empirically, we use 0.2 to scale the residual for better performance
            return out * 0.2 + x

    class RRDBUpsample(nn.Module):
        def __init__(self, dim, nb=2, scale=2, blur=False):
            super(RRDBUpsample, self).__init__()
            self.scale = scale

            self.up = [RRDB_(dim, 32) for _ in range(nb)]
            for _ in range(int(math.log2(self.scale))):
                self.up += [nn.Upsample(scale_factor=2, mode='nearest'), nn.Conv2d(dim, dim, 3, 1, 1), nn.LeakyReLU(0.2, True)]
                if blur:
                    self.up += [nn.ReplicationPad2d((1,0,1,0)), nn.AvgPool2d(2, stride=1)]
            self.up += [nn.Conv2d(dim, dim, 3, 1, 1), nn.LeakyReLU(0.2, True)]
            self.up = nn.Sequential(*self.up)
    
        def forward(self, x):
            x = self.up(x)
            return x


    class SCUNet(nn.Module):

        def __init__(self, in_nc=3, out_nc=3, config=[2,2,2,2,2,2,2], dim=64, drop_path_rate=0.0, input_resolution=256, scale=1, residual=True, state=None):
            super(SCUNet, self).__init__()

            if state:
                in_nc =  state['m_head.0.weight'].shape[1]
                dim =    state['m_head.0.weight'].shape[0]
                out_nc = state['m_tail.0.weight'].shape[0]

                scale = 2 ** max(0, len([k for k in state.keys() if re.match(re.compile(r'm_upsample\.0\.up\.[0-9]+\.weight'), k)])-1)

                # TODO: obtain this parameter without assuming
                input_resolution = 64 if scale > 1 else 256 
                residual = "m_res.0.weight" in state.keys()

                config = []
                for i in range(1,4):
                    config.append(len([k for k in state.keys() if re.match(re.compile(fr'm_down{i}\..\.trans_block\.mlp\.0\.weight'), k)]))
                config.append(len([k for k in state.keys() if re.match(re.compile(r'm_body\..\.trans_block\.mlp\.0\.weight'), k)]))
                for i in range(1,4):
                    config.append(len([k for k in state.keys() if re.match(re.compile(fr'm_up{i}\..\.trans_block\.mlp\.0\.weight'), k)]))
                config.append(len([k for k in state.keys() if re.match(re.compile(r'm_upsample\.0\.up\.[0-9]+\.rdb1\.conv1\.weight'), k)]))

        
            self.config = config
            self.dim = dim
            self.head_dim = 32
            self.window_size = 8
            self.scale = scale
            self.residual = residual

            unet_up = Upconv if scale > 1 else nn.ConvTranspose2d

            # drop path rate for each layer
            dpr = [x.item() for x in torch.linspace(0, drop_path_rate, sum(config))]

            self.m_head = [nn.Conv2d(in_nc, dim, 3, 1, 1, bias=False)]
        
            begin = 0
            self.m_down1 = [ConvTransBlock(dim//2, dim//2, self.head_dim, self.window_size, dpr[i+begin], 'W' if not i%2 else 'SW', input_resolution) 
                          for i in range(config[0])] + \
                          [nn.Conv2d(dim, 2*dim, 2, 2, 0, bias=False)]

            begin += config[0]
            self.m_down2 = [ConvTransBlock(dim, dim, self.head_dim, self.window_size, dpr[i+begin], 'W' if not i%2 else 'SW', input_resolution//2)
                          for i in range(config[1])] + \
                          [nn.Conv2d(2*dim, 4*dim, 2, 2, 0, bias=False)]

            begin += config[1]
            self.m_down3 = [ConvTransBlock(2*dim, 2*dim, self.head_dim, self.window_size, dpr[i+begin], 'W' if not i%2 else 'SW',input_resolution//4)
                          for i in range(config[2])] + \
                          [nn.Conv2d(4*dim, 8*dim, 2, 2, 0, bias=False)]

            begin += config[2]
            self.m_body = [ConvTransBlock(4*dim, 4*dim, self.head_dim, self.window_size, dpr[i+begin], 'W' if not i%2 else 'SW', input_resolution//8)
                        for i in range(config[3])]

            begin += config[3]
            self.m_up3 = [unet_up(8*dim, 4*dim, 2, 2, bias=False),] + \
                          [ConvTransBlock(2*dim, 2*dim, self.head_dim, self.window_size, dpr[i+begin], 'W' if not i%2 else 'SW',input_resolution//4)
                          for i in range(config[4])]
                      
            begin += config[4]
            self.m_up2 = [unet_up(4*dim, 2*dim, 2, 2, bias=False),] + \
                          [ConvTransBlock(dim, dim, self.head_dim, self.window_size, dpr[i+begin], 'W' if not i%2 else 'SW', input_resolution//2)
                          for i in range(config[5])]
                      
            begin += config[5]
            self.m_up1 = [unet_up(2*dim, dim, 2, 2, bias=False),] + \
                        [ConvTransBlock(dim//2, dim//2, self.head_dim, self.window_size, dpr[i+begin], 'W' if not i%2 else 'SW', input_resolution) 
                          for i in range(config[6])]

            if self.residual:
                self.m_res = [nn.Conv2d(dim, dim, 3, 1, 1, bias=False)]
            if self.scale > 1:
                self.m_upsample = [RRDBUpsample(dim, nb=config[7], scale=self.scale)]

            self.m_tail = [nn.Conv2d(dim, out_nc, 3, 1, 1, bias=False)]


            self.m_head = nn.Sequential(*self.m_head)
            self.m_down1 = nn.Sequential(*self.m_down1)
            self.m_down2 = nn.Sequential(*self.m_down2)
            self.m_down3 = nn.Sequential(*self.m_down3)
            self.m_body = nn.Sequential(*self.m_body)
            self.m_up3 = nn.Sequential(*self.m_up3)
            self.m_up2 = nn.Sequential(*self.m_up2)
            self.m_up1 = nn.Sequential(*self.m_up1)

            if self.residual:
                self.m_res = nn.Sequential(*self.m_res)
            if scale > 1:
                self.m_upsample = nn.Sequential(*self.m_upsample)

            self.m_tail = nn.Sequential(*self.m_tail)

            if state:
                self.load_state_dict(state, strict=True)
            #self.apply(self._init_weights)

        def forward(self, x0):

            h, w = x0.size()[-2:]

            paddingH = int(np.ceil(h/64)*64-h)
            paddingW = int(np.ceil(w/64)*64-w)
            if not self.training:
                paddingH += 64
                paddingW += 64

            paddingLeft = math.ceil(paddingW / 2)
            paddingRight = math.floor(paddingW / 2)
            paddingTop = math.ceil(paddingH / 2)
            paddingBottom = math.floor(paddingH / 2)

            x0 = nn.ReflectionPad2d((paddingLeft, paddingRight, paddingTop, paddingBottom))(x0)

            x1 = self.m_head(x0)
            x2 = self.m_down1(x1)
            x3 = self.m_down2(x2)
            x4 = self.m_down3(x3)
            x = self.m_body(x4)
            x = self.m_up3(x+x4)
            x = self.m_up2(x+x3)
            x = self.m_up1(x+x2)

            if self.residual:
                x1 = self.m_res(x1)

            x = x + x1
            if self.scale > 1:
                x = self.m_upsample(x)
            x = self.m_tail(x)

            x = x[..., paddingTop*self.scale:paddingTop*self.scale+h*self.scale, paddingLeft*self.scale:paddingLeft*self.scale+w*self.scale]
        
            return x


        def _init_weights(self, m):
            if isinstance(m, nn.Linear):
                trunc_normal_(m.weight, std=.02)
                if m.bias is not None:
                    nn.init.constant_(m.bias, 0)
            elif isinstance(m, nn.LayerNorm):
                nn.init.constant_(m.bias, 0)
                nn.init.constant_(m.weight, 1.0)


    class TSCUNetBlock(nn.Module):
        def __init__(self, in_nc=3, out_nc=3, config=[2,2,2,2,2,2,2], dim=64, drop_path_rate=0.0, input_resolution=256):
            super(TSCUNetBlock, self).__init__()

            self.head_dim = 32
            self.window_size = 8
            self.config = config
            self.dim = dim

            # drop path rate for each layer
            dpr = [x.item() for x in torch.linspace(0, drop_path_rate, sum(config))]

            self.m_head = [nn.Conv2d(in_nc, dim, 3, 1, 1, bias=False)]
        
            begin = 0
            self.m_down1 = [ConvTransBlock(dim//2, dim//2, self.head_dim, self.window_size, dpr[i+begin], 'W' if not i%2 else 'SW', input_resolution) 
                          for i in range(config[0])] + \
                          [nn.Conv2d(dim, 2*dim, 2, 2, 0, bias=False)]

            begin += config[0]
            self.m_down2 = [ConvTransBlock(dim, dim, self.head_dim, self.window_size, dpr[i+begin], 'W' if not i%2 else 'SW', input_resolution//2)
                          for i in range(config[1])] + \
                          [nn.Conv2d(2*dim, 4*dim, 2, 2, 0, bias=False)]

            begin += config[1]
            self.m_down3 = [ConvTransBlock(2*dim, 2*dim, self.head_dim, self.window_size, dpr[i+begin], 'W' if not i%2 else 'SW',input_resolution//4)
                          for i in range(config[2])] + \
                          [nn.Conv2d(4*dim, 8*dim, 2, 2, 0, bias=False)]

            begin += config[2]
            self.m_body = [ConvTransBlock(4*dim, 4*dim, self.head_dim, self.window_size, dpr[i+begin], 'W' if not i%2 else 'SW', input_resolution//8)
                        for i in range(config[3])]

            begin += config[3]
            self.m_up3 = [Upconv(8*dim, 4*dim, 2, 2, bias=False),] + \
                          [ConvTransBlock(2*dim, 2*dim, self.head_dim, self.window_size, dpr[i+begin], 'W' if not i%2 else 'SW',input_resolution//4)
                          for i in range(config[4])]
                      
            begin += config[4]
            self.m_up2 = [Upconv(4*dim, 2*dim, 2, 2, bias=False),] + \
                          [ConvTransBlock(dim, dim, self.head_dim, self.window_size, dpr[i+begin], 'W' if not i%2 else 'SW', input_resolution//2)
                          for i in range(config[5])]
                      
            begin += config[5]
            self.m_up1 = [Upconv(2*dim, dim, 2, 2, bias=False),] + \
                        [ConvTransBlock(dim//2, dim//2, self.head_dim, self.window_size, dpr[i+begin], 'W' if not i%2 else 'SW', input_resolution) 
                          for i in range(config[6])]

            self.m_res = [nn.Conv2d(dim, dim, 3, 1, 1, bias=False)]
            self.m_tail = [nn.Conv2d(dim, out_nc, 3, 1, 1, bias=False), nn.LeakyReLU(0.2, True)]

            self.m_head = nn.Sequential(*self.m_head)
            self.m_down1 = nn.Sequential(*self.m_down1)
            self.m_down2 = nn.Sequential(*self.m_down2)
            self.m_down3 = nn.Sequential(*self.m_down3)
            self.m_body = nn.Sequential(*self.m_body)
            self.m_up3 = nn.Sequential(*self.m_up3)
            self.m_up2 = nn.Sequential(*self.m_up2)
            self.m_up1 = nn.Sequential(*self.m_up1)

            self.m_res = nn.Sequential(*self.m_res)
            self.m_tail = nn.Sequential(*self.m_tail)

        def forward(self, x0):
            x1 = self.m_head(x0)

            x2 = self.m_down1(x1)
            x3 = self.m_down2(x2)
            x4 = self.m_down3(x3)
            x = self.m_body(x4)
            x = self.m_up3(x+x4)
            x = self.m_up2(x+x3)
            x = self.m_up1(x+x2)

            x = x + self.m_res(x1)
            x = self.m_tail(x)
        
            return x


    class TSCUNet(nn.Module):
        def __init__(self, in_nc=3, out_nc=3, clip_size=5, nb=2, dim=64, drop_path_rate=0.0, input_resolution=256, scale=2, residual=True, sigma=False, state=None):
            super(TSCUNet, self).__init__()

            if state:
                in_nc =  state['m_head.0.weight'].shape[1]
                dim =    state['m_head.0.weight'].shape[0]
                out_nc = state['m_tail.0.weight'].shape[0]

                clip_size = len([k for k in state.keys() if re.match(re.compile(fr'm_layers\..\.m_body\.0\.trans_block\.mlp\.0\.weight'), k)]) * 2 + 1
                nb = len([k for k in state.keys() if re.match(re.compile(fr'm_layers\.0\.m_body\..\.trans_block\.mlp\.0\.weight'), k)])

                scale = 2 ** max(0, len([k for k in state.keys() if re.match(re.compile(r'm_upsample\.0\.up\.[0-9]+\.weight'), k)])-1)
                input_resolution = 64 if scale > 1 else 256 
                residual = "m_res.0.weight" in state.keys()
                sigma = "m_sigma.0.weight" in state.keys()

            if clip_size % 2 == 0:
                raise ValueError('TSCUNet clip_size must be odd')

            self.clip_size = clip_size
            self.dim = dim
            self.scale = scale
            self.residual = residual
            self.sigma = sigma

            self.m_head = [nn.Conv2d(in_nc, dim, 3, 1, 1, bias=False)]
            self.m_tail = [nn.Conv2d(dim, out_nc, 3, 1, 1, bias=False)]

            self.m_layers = [TSCUNetBlock(dim * 3, dim, [nb] * 7, dim, drop_path_rate, input_resolution) for _ in range((clip_size-1)//2)]

            if self.residual:
                self.m_res = [nn.Conv2d(dim, dim, 3, 1, 1, bias=False)]
            self.m_upsample = [RRDBUpsample(dim, nb=2, scale=self.scale)]

            if self.sigma:
                # https://arxiv.org/abs/2201.10084
                # Revisiting L1 Loss in Super-Resolution: A Probabilistic View and Beyond
                self.m_sigma = []
                for _ in range(4):
                    self.m_sigma += [nn.Conv2d(dim, dim, 3, 1, 1, bias=True), nn.PReLU()]
                self.m_sigma_tail = [nn.Conv2d(dim, out_nc, 3, 1, 1, bias=False)]


            self.m_head = nn.Sequential(*self.m_head).to(memory_format=torch.channels_last)
            self.m_tail = nn.Sequential(*self.m_tail).to(memory_format=torch.channels_last)
            self.m_layers = nn.ModuleList(self.m_layers).to(memory_format=torch.channels_last)

            if self.residual:
                self.m_res = nn.Sequential(*self.m_res)
            self.m_upsample = nn.Sequential(*self.m_upsample).to(memory_format=torch.channels_last)

            if self.sigma:
                self.m_sigma = nn.Sequential(*self.m_sigma).to(memory_format=torch.channels_last)
                self.m_sigma_tail = nn.Sequential(*self.m_sigma_tail).to(memory_format=torch.channels_last)
        
            if state:
                self.load_state_dict(state, strict=True)

        def forward(self, x):
            b, t, c, h, w = x.size()
            if t != self.clip_size:
                raise ValueError(f'input clip size {t} does not match model clip size {self.clip_size}')

            paddingH = int(np.ceil(h/64)*64-h)
            paddingW = int(np.ceil(w/64)*64-w)
        
            if not self.training:
                paddingH += 64
                paddingW += 64

            paddingLeft = math.ceil(paddingW / 2)
            paddingRight = math.floor(paddingW / 2)
            paddingTop = math.ceil(paddingH / 2)
            paddingBottom = math.floor(paddingH / 2)

            x = self.m_head(nn.ReflectionPad2d((paddingLeft, paddingRight, paddingTop, paddingBottom))(x.view(-1, c, h, w)).to(memory_format=torch.channels_last)).to(memory_format=torch.contiguous_format).view(b, -1, self.dim, h + paddingH, w + paddingW)
            x1 = x

            for layer in self.m_layers:
                temp = [None] * (t - 2)
        
                for i in range(t - 2):
                    temp[i] = layer(x1[:, i:i+3, ...].reshape(b, -1, h + paddingH, w + paddingW).to(memory_format=torch.channels_last)).to(memory_format=torch.contiguous_format)

                x1 = torch.stack(temp, dim=1)
                t = x1.size(1)

            x1 = x1.squeeze(1).to(memory_format=torch.channels_last)
        
            if self.residual:
                x1 = x1 + self.m_res(x[:, self.clip_size//2, ...].to(memory_format=torch.channels_last))
                
            x1 = self.m_upsample(x1)

            if self.sigma and self.training:
                sigma = self.m_sigma(x1)
                sigma = self.m_sigma_tail(sigma + x1).to(memory_format=torch.contiguous_format)
                sigma = sigma[..., paddingTop*self.scale:paddingTop*self.scale+h*self.scale, paddingLeft*self.scale:paddingLeft*self.scale+w*self.scale]

            x1 = self.m_tail(x1).to(memory_format=torch.contiguous_format)
            x1 = x1[..., paddingTop*self.scale:paddingTop*self.scale+h*self.scale, paddingLeft*self.scale:paddingLeft*self.scale+w*self.scale]
        
            if self.sigma and self.training:
                return x1, sigma
            return x1




    return TSCUNet

# ------------------------------------------------------------------------------------------------ HMA
def _hma_def():
    from einops import rearrange
    from einops.layers.torch import Rearrange, Reduce
    import torch.utils.checkpoint as checkpoint
    try: from timm.layers import trunc_normal_, DropPath, to_2tuple
    except ImportError: from timm.models.layers import trunc_normal_, DropPath, to_2tuple




    def drop_path(x, drop_prob: float = 0., training: bool = False):
        """Drop paths (Stochastic Depth) per sample (when applied in main path of residual blocks).

        From: https://github.com/rwightman/pytorch-image-models/blob/master/timm/models/layers/drop.py
        """
        if drop_prob == 0. or not training:
            return x
        keep_prob = 1 - drop_prob
        shape = (x.shape[0],) + (1,) * (x.ndim - 1)  # work with diff dim tensors, not just 2D ConvNets
        random_tensor = keep_prob + torch.rand(shape, dtype=x.dtype, device=x.device)
        random_tensor.floor_()  # binarize
        output = x.div(keep_prob) * random_tensor
        return output


    class DropPath(nn.Module):
        """Drop paths (Stochastic Depth) per sample  (when applied in main path of residual blocks).

        From: https://github.com/rwightman/pytorch-image-models/blob/master/timm/models/layers/drop.py
        """

        def __init__(self, drop_prob=None):
            super(DropPath, self).__init__()
            self.drop_prob = drop_prob

        def forward(self, x):
            return drop_path(x, self.drop_prob, self.training)


    class Mlp(nn.Module):

        def __init__(self, in_features, hidden_features=None, out_features=None, act_layer=nn.GELU, drop=0.):
            super().__init__()
            out_features = out_features or in_features
            hidden_features = hidden_features or in_features
            self.fc1 = nn.Linear(in_features, hidden_features)
            self.act = act_layer()
            self.fc2 = nn.Linear(hidden_features, out_features)
            self.drop = nn.Dropout(drop)

        def forward(self, x):
            x = self.fc1(x)
            x = self.act(x)
            x = self.drop(x)
            x = self.fc2(x)
            x = self.drop(x)
            return x


    def window_partition(x, window_size):
        """
        Args:
            x: (b, h, w, c)
            window_size (int): window size

        Returns:
            windows: (num_windows*b, window_size, window_size, c)
        """
        b, h, w, c = x.shape
        x = x.view(b, h // window_size, window_size, w // window_size, window_size, c)
        windows = x.permute(0, 1, 3, 2, 4, 5).contiguous().view(-1, window_size, window_size, c)
        return windows


    def window_reverse(windows, window_size, h, w):
        """
        Args:
            windows: (num_windows*b, window_size, window_size, c)
            window_size (int): Window size
            h (int): Height of image
            w (int): Width of image

        Returns:
            x: (b, h, w, c)
        """
        b = int(windows.shape[0] / (h * w / window_size / window_size))
        x = windows.view(b, h // window_size, w // window_size, window_size, window_size, -1)
        x = x.permute(0, 1, 3, 2, 4, 5).contiguous().view(b, h, w, -1)
        return x


    def grid_shuffle(x, h, w, c, interval_size):
        """
        Args:
            x: (b, h, w, c)
            h (int): Height of image
            w (int): Width of image
            c (int): Channel of feature map
            interval_size (int): interval size
        Returns:
            windows: (h*w*b // interval_size*interval_size, h // interval_size, w // interval_size, c)
        """
        x = x.view(-1, h // interval_size, interval_size, w // interval_size, interval_size, c)
        x = x.permute(0, 2, 4, 1, 3, 5).contiguous()
        x = x.view(-1, h // interval_size, w // interval_size, c)

        return x


    def grid_unshuffle(x, b, h, w, interval_size):
        """
            Args:
                x: (h*w*b // interval_size*interval_size, h // interval_size, w // interval_size, c)
                b: Batch size
                h (int): Height of image
                w (int): Width of image
                interval_size (int): interval size
            Returns:
                x: (b, h, w, c)
            """
        x = x.view(b, interval_size, interval_size, h // interval_size, w // interval_size, -1)
        x = x.permute(0, 3, 1, 4, 2, 5).contiguous().view(b, h, w, -1)
        return x


    class DynamicPosBias(nn.Module):
        def __init__(self, dim, num_heads):
            super().__init__()
            self.num_heads = num_heads
            self.pos_dim = dim // 4
            self.pos_proj = nn.Linear(2, self.pos_dim)
            self.pos1 = nn.Sequential(
                nn.LayerNorm(self.pos_dim),
                nn.ReLU(inplace=True),
                nn.Linear(self.pos_dim, self.pos_dim),
            )
            self.pos2 = nn.Sequential(
                nn.LayerNorm(self.pos_dim),
                nn.ReLU(inplace=True),
                nn.Linear(self.pos_dim, self.pos_dim)
            )
            self.pos3 = nn.Sequential(
                nn.LayerNorm(self.pos_dim),
                nn.ReLU(inplace=True),
                nn.Linear(self.pos_dim, self.num_heads)
            )

        def forward(self, biases):
            pos = self.pos3(self.pos2(self.pos1(self.pos_proj(biases))))
            return pos


    class WindowAttention(nn.Module):
        r""" Window based multi-head self attention (W-MSA) module with relative position bias.
        It supports both of shifted and non-shifted window.

        Args:
            dim (int): Number of input channels.
            window_size (tuple[int]): The height and width of the window.
            num_heads (int): Number of attention heads.
            qkv_bias (bool, optional):  If True, add a learnable bias to query, key, value. Default: True
            qk_scale (float | None, optional): Override default qk scale of head_dim ** -0.5 if set
            attn_drop (float, optional): Dropout ratio of attention weight. Default: 0.0
            proj_drop (float, optional): Dropout ratio of output. Default: 0.0
        """

        def __init__(self, dim, window_size, num_heads, qkv_bias=True, qk_scale=None, attn_drop=0., proj_drop=0.):

            super().__init__()
            self.dim = dim
            self.window_size = window_size  # Wh, Ww
            self.num_heads = num_heads
            head_dim = dim // num_heads
            self.scale = qk_scale or head_dim ** -0.5

            # define a parameter table of relative position bias
            self.relative_position_bias_table = nn.Parameter(
                torch.zeros((2 * window_size[0] - 1) * (2 * window_size[1] - 1), num_heads))  # 2*Wh-1 * 2*Ww-1, nH

            # self.qkv = nn.Linear(dim, dim * 3, bias=qkv_bias)
            self.attn_drop = nn.Dropout(attn_drop)
            self.proj = nn.Linear(dim, dim)

            self.proj_drop = nn.Dropout(proj_drop)

            trunc_normal_(self.relative_position_bias_table, std=.02)
            self.softmax = nn.Softmax(dim=-1)

        def forward(self, x, rpi, mask=None):
            """
            Args:
                x: input features with shape of (num_windows*b, n, c)
                rpi: relative position index
                mask: (0/-inf) mask with shape of (num_windows, Wh*Ww, Wh*Ww) or None
            """
            b_, n, c = x.shape
            qkv = x.reshape(b_, n, 3, self.num_heads, c // self.num_heads // 3).permute(2, 0, 3, 1, 4)
            q, k, v = qkv[0], qkv[1], qkv[2]  # make torchscript happy (cannot use tensor as tuple)

            q = q * self.scale
            attn = (q @ k.transpose(-2, -1))

            relative_position_bias = self.relative_position_bias_table[rpi.view(-1)].view(
                self.window_size[0] * self.window_size[1], self.window_size[0] * self.window_size[1], -1)  # Wh*Ww,Wh*Ww,nH
            relative_position_bias = relative_position_bias.permute(2, 0, 1).contiguous()  # nH, Wh*Ww, Wh*Ww
            attn = attn + relative_position_bias.unsqueeze(0)

            if mask is not None:
                nw = mask.shape[0]
                attn = attn.view(b_ // nw, nw, self.num_heads, n, n) + mask.unsqueeze(1).unsqueeze(0)
                attn = attn.view(-1, self.num_heads, n, n)
                attn = self.softmax(attn)
            else:
                attn = self.softmax(attn)

            attn = self.attn_drop(attn)

            x = (attn @ v).transpose(1, 2).reshape(b_, n, c // 3)
            x = self.proj(x)
            x = self.proj_drop(x)
            return x


    class FAB(nn.Module):
        r""" Fused Attention Block.

        Args:
            dim (int): Number of input channels.
            input_resolution (tuple[int]): Input resolution.
            num_heads (int): Number of attention heads.
            window_size (int): Window size.
            shift_size (int): Shift size for SW-MSA.
            mlp_ratio (float): Ratio of mlp hidden dim to embedding dim.
            qkv_bias (bool, optional): If True, add a learnable bias to query, key, value. Default: True
            qk_scale (float | None, optional): Override default qk scale of head_dim ** -0.5 if set.
            drop (float, optional): Dropout rate. Default: 0.0
            attn_drop (float, optional): Attention dropout rate. Default: 0.0
            drop_path (float, optional): Stochastic depth rate. Default: 0.0
            act_layer (nn.Module, optional): Activation layer. Default: nn.GELU
            norm_layer (nn.Module, optional): Normalization layer.  Default: nn.LayerNorm
        """

        def __init__(self,
                     dim,
                     input_resolution,
                     num_heads,
                     window_size=7,
                     shift_size=0,
                     mlp_ratio=4.,
                     qkv_bias=True,
                     qk_scale=None,
                     drop=0.,
                     attn_drop=0.,
                     drop_path=0.,
                     act_layer=nn.GELU,
                     norm_layer=nn.LayerNorm):
            super().__init__()
            self.dim = dim
            self.input_resolution = input_resolution
            self.num_heads = num_heads
            self.window_size = window_size
            self.shift_size = shift_size
            self.mlp_ratio = mlp_ratio
            if min(self.input_resolution) <= self.window_size:
                # if window size is larger than input resolution, we don't partition windows
                self.shift_size = 0
                self.window_size = min(self.input_resolution)
            assert 0 <= self.shift_size < self.window_size, 'shift_size must in 0-window_size'

            self.norm1 = norm_layer(dim)
            self.qkv = nn.Linear(dim, dim * 3, bias=qkv_bias)
            self.attn = WindowAttention(
                dim,
                window_size=to_2tuple(self.window_size),
                num_heads=num_heads,
                qkv_bias=qkv_bias,
                qk_scale=qk_scale,
                attn_drop=attn_drop,
                proj_drop=drop)

            self.drop_path = DropPath(drop_path) if drop_path > 0. else nn.Identity()
            self.norm2 = norm_layer(dim)
            mlp_hidden_dim = int(dim * mlp_ratio)
            self.mlp = Mlp(in_features=dim, hidden_features=mlp_hidden_dim, act_layer=act_layer, drop=drop)

        def forward(self, x, x_size, rpi_sa, attn_mask):
            h, w = x_size
            b, _, c = x.shape
            # assert seq_len == h * w, "input feature has wrong size"

            shortcut = x
            x = self.norm1(x)
            x = x.view(b, h, w, c)

            # cyclic shift
            if self.shift_size > 0:
                shifted_x = torch.roll(x, shifts=(-self.shift_size, -self.shift_size), dims=(1, 2))
                attn_mask = attn_mask
            else:
                shifted_x = x
                attn_mask = None

            # partition windows
            x_windows = window_partition(shifted_x, self.window_size)  # nw*b, window_size, window_size, c
            x_windows = x_windows.view(-1, self.window_size * self.window_size, c)  # nw*b, window_size*window_size, c

            # W-MSA/SW-MSA (to be compatible for testing on images whose shapes are the multiple of window size
            attn_windows = self.attn(self.qkv(x_windows), rpi=rpi_sa, mask=attn_mask)

            # merge windows
            attn_windows = attn_windows.view(-1, self.window_size, self.window_size, c)
            shifted_x = window_reverse(attn_windows, self.window_size, h, w)  # b h' w' c

            # reverse cyclic shift
            if self.shift_size > 0:
                attn_x = torch.roll(shifted_x, shifts=(self.shift_size, self.shift_size), dims=(1, 2))
            else:
                attn_x = shifted_x
            attn_x = attn_x.view(b, h * w, c)

            # FFN
            x = shortcut + self.drop_path(attn_x)
            x = x + self.drop_path(self.mlp(self.norm2(x)))

            return x


    class PatchMerging(nn.Module):
        r""" Patch Merging Layer.

        Args:
            input_resolution (tuple[int]): Resolution of input feature.
            dim (int): Number of input channels.
            norm_layer (nn.Module, optional): Normalization layer.  Default: nn.LayerNorm
        """

        def __init__(self, input_resolution, dim, norm_layer=nn.LayerNorm):
            super().__init__()
            self.input_resolution = input_resolution
            self.dim = dim
            self.reduction = nn.Linear(4 * dim, 2 * dim, bias=False)
            self.norm = norm_layer(4 * dim)

        def forward(self, x):
            """
            x: b, h*w, c
            """
            h, w = self.input_resolution
            b, seq_len, c = x.shape
            assert seq_len == h * w, 'input feature has wrong size'
            assert h % 2 == 0 and w % 2 == 0, f'x size ({h}*{w}) are not even.'

            x = x.view(b, h, w, c)

            x0 = x[:, 0::2, 0::2, :]  # b h/2 w/2 c
            x1 = x[:, 1::2, 0::2, :]  # b h/2 w/2 c
            x2 = x[:, 0::2, 1::2, :]  # b h/2 w/2 c
            x3 = x[:, 1::2, 1::2, :]  # b h/2 w/2 c
            x = torch.cat([x0, x1, x2, x3], -1)  # b h/2 w/2 4*c
            x = x.view(b, -1, 4 * c)  # b h/2*w/2 4*c

            x = self.norm(x)
            x = self.reduction(x)

            return x


    class SEModule(nn.Module):
        def __init__(self, channels, rd_channels=None, bias=True):
            super(SEModule, self).__init__()
            self.fc1 = nn.Conv2d(channels, rd_channels, kernel_size=1, bias=bias)
            self.act = nn.SiLU(inplace=True)
            self.fc2 = nn.Conv2d(rd_channels, channels, kernel_size=1, bias=bias)
            self.gate = nn.Sigmoid()

        def forward(self, x):
            x_se = x.mean((2, 3), keepdim=True)
            x_se = self.fc1(x_se)
            x_se = self.act(x_se)
            x_se = self.fc2(x_se)
            return x * self.gate(x_se)


    class FusedConv(nn.Module):
        """ Fused Conv Block.
            Args:
                num_feat (int): Number of input channels.
                expand_size (int): expand size
                attn_ratio (int): Ratio of attention hidden dim to embedding dim.
        """

        def __init__(self, num_feat, expand_size=4, attn_ratio=4):
            super(FusedConv, self).__init__()
            mid_feat = num_feat * expand_size
            # groups = mid_feat
            rd_feat = int(mid_feat / attn_ratio)
            self.pre_norm = nn.LayerNorm(num_feat)
            # kxk
            self.fused_conv = nn.Conv2d(num_feat, mid_feat, 3, 1, 1)
            self.norm1 = nn.LayerNorm(mid_feat)
            self.act1 = nn.GELU()
            self.se = SEModule(mid_feat, rd_feat, bias=True)
            self.conv3_1x1 = nn.Conv2d(mid_feat, num_feat, 1, 1)

        def forward(self, x, x_size, rpi, mask):
            shortcut = x
            h, w = x_size
            b, _, c = x.shape
            x = x.view(b, h, w, c)
            x = self.pre_norm(x).permute(0, 3, 1, 2)
            x = self.fused_conv(x).permute(0, 2, 3, 1).contiguous()
            x = self.act1(self.norm1(x).permute(0, 3, 1, 2).contiguous())
            x = self.se(x)
            x = self.conv3_1x1(x).permute(0, 2, 3, 1).contiguous().view(b, h * w, c)

            return x + shortcut


    class AffineTransform(nn.Module):
        r""" Window based multi-head self attention (W-MSA) module with relative position bias.
        It supports both of shifted and non-shifted window.

        Args:
            dim (int): Number of input channels.
            window_size (tuple[int]): The height and width of the window.
            num_heads (int): Number of attention heads.
            qkv_bias (bool, optional):  If True, add a learnable bias to query, key, value. Default: True
            qk_scale (float | None, optional): Override default qk scale of head_dim ** -0.5 if set
            attn_drop (float, optional): Dropout ratio of attention weight. Default: 0.0
            proj_drop (float, optional): Dropout ratio of output. Default: 0.0
        """

        def __init__(self, dim,
                     window_size,
                     num_heads,
                     qk_scale=None,
                     attn_drop=0.,
                     position_bias=True):
            super().__init__()
            self.dim = dim
            self.window_size = window_size  # Wh, Ww
            self.num_heads = num_heads
            head_dim = dim // num_heads
            self.scale = qk_scale or head_dim ** -0.5

            # define a parameter table of relative position bias
            self.position_bias = position_bias
            if self.position_bias:
                self.pos = DynamicPosBias(self.dim // 4, self.num_heads)

            self.attn_drop = nn.Dropout(attn_drop)

            self.softmax = nn.Softmax(dim=-1)

        def forward(self, q, k, v, h, w):
            """
            Args:
                x: input features with shape of (num_windows*b, n, c)
                rpi: relative position index
                mask: (0/-inf) mask with shape of (num_windows, Wh*Ww, Wh*Ww) or None
            """
            q = q * self.scale
            attn = (q @ k.transpose(-2, -1))
            group_size = (h, w)
            if self.position_bias:
                # generate mother-set
                position_bias_h = torch.arange(1 - group_size[0], group_size[0], device=attn.device)
                position_bias_w = torch.arange(1 - group_size[1], group_size[1], device=attn.device)
                biases = torch.stack(torch.meshgrid([position_bias_h, position_bias_w]))  # 2, 2Gh-1, 2W2-1
                biases = biases.flatten(1).transpose(0, 1).contiguous().float()  # (2h-1)*(2w-1) 2

                # get pair-wise relative position index for each token inside the window
                coords_h = torch.arange(group_size[0], device=attn.device)
                coords_w = torch.arange(group_size[1], device=attn.device)
                coords = torch.stack(torch.meshgrid([coords_h, coords_w]))  # 2, Gh, Gw
                coords_flatten = torch.flatten(coords, 1)  # 2, Gh*Gw
                relative_coords = coords_flatten[:, :, None] - coords_flatten[:, None, :]  # 2, Gh*Gw, Gh*Gw
                relative_coords = relative_coords.permute(1, 2, 0).contiguous()  # Gh*Gw, Gh*Gw, 2
                relative_coords[:, :, 0] += group_size[0] - 1  # shift to start from 0
                relative_coords[:, :, 1] += group_size[1] - 1
                relative_coords[:, :, 0] *= 2 * group_size[1] - 1
                relative_position_index = relative_coords.sum(-1)  # Gh*Gw, Gh*Gw

                pos = self.pos(biases)  # 2Gh-1 * 2Gw-1, heads
                # select position bias
                relative_position_bias = pos[relative_position_index.view(-1)].view(
                    group_size[0] * group_size[1], group_size[0] * group_size[1], -1)  # Gh*Gw,Gh*Gw,nH
                relative_position_bias = relative_position_bias.permute(2, 0, 1).contiguous()  # nH, Gh*Gw, Gh*Gw
                attn = attn + relative_position_bias.unsqueeze(0)

            attn = self.softmax(attn)


            x = self.attn_drop(attn)
            x = x @ v

            return x


    class GridAttention(nn.Module):
        r""" Grid based multi-head self attention (G-MSA) module with relative position bias.
            It supports both of shifted and non-shifted window.

            Args:
                dim (int): Number of input channels.
                num_heads (int): Number of attention heads.
                qkv_bias (bool, optional):  If True, add a learnable bias to query, key, value. Default: True
                qk_scale (float | None, optional): Override default qk scale of head_dim ** -0.5 if set
                attn_drop (float, optional): Dropout ratio of attention weight. Default: 0.0
                proj_drop (float, optional): Dropout ratio of output. Default: 0.0
            """

        def __init__(self, window_size, dim, num_heads, qk_scale=None, attn_drop=0., position_bias=True):
            super().__init__()
            self.window_size = window_size
            self.dim = dim
            self.num_heads = num_heads
            self.attn_transform1 = AffineTransform(dim,
                                                   window_size=to_2tuple(self.window_size),
                                                   num_heads=num_heads,
                                                   qk_scale=qk_scale,
                                                   attn_drop=attn_drop,
                                                   position_bias=position_bias)
            self.attn_transform2 = AffineTransform(dim,
                                                   window_size=to_2tuple(self.window_size),
                                                   num_heads=num_heads,
                                                   qk_scale=qk_scale,
                                                   attn_drop=attn_drop,
                                                   position_bias=position_bias)

        def forward(self, qkv, grid, h, w):
            """
            Args:
                x: input features with shape of (num_windows*b, n, c)
                h (int): Height of image
                w (int): Width of image
            """

            b_, n, c = grid.shape
            qkv = qkv.reshape(b_, n, 3, self.num_heads, c // self.num_heads).permute(2, 0, 3, 1, 4)
            grid = grid.reshape(b_, n, self.num_heads, -1).permute(0, 2, 1, 3)

            q, k, v = qkv[0], qkv[1], qkv[2]  # make torchscript happy (cannot use tensor as tuple)
            x = self.attn_transform1(grid, k, v, h, w)
            x = self.attn_transform2(q, grid, x, h, w)
            x = x.transpose(1, 2).reshape(b_, n, c)

            return x


    class GAB(nn.Module):
        r""" Grid Attention Block.

            Args:
                dim (int): Number of input channels.
                grid_size (int): Grid size.
                num_heads (int): Number of attention heads.
                mlp_ratio (float): Ratio of mlp hidden dim to embedding dim.
                qkv_bias (bool, optional): If True, add a learnable bias to query, key, value. Default: True
                qk_scale (float | None, optional): Override default qk scale of head_dim ** -0.5 if set.
                drop (float, optional): Dropout rate. Default: 0.0
                attn_drop (float, optional): Attention dropout rate. Default: 0.0
                drop_path (float, optional): Stochastic depth rate. Default: 0.0
            """

        def __init__(self,
                     window_size,
                     interval_size,
                     dim,
                     num_heads,
                     qkv_bias=True,
                     qk_scale=None,
                     attn_drop=0.,
                     drop=0.,
                     drop_path=0.,
                     mlp_ratio=2):
            super().__init__()
            self.window_size = window_size
            self.interval_size = interval_size
            self.norm1 = nn.LayerNorm(dim)
            self.qkv = nn.Linear(dim, dim * 3, bias=qkv_bias)
            self.grid_proj = nn.Linear(dim, dim // 2)
            self.shift_size = window_size // 2

            self.grid_attn = GridAttention(
                window_size,
                dim // 2,
                num_heads=num_heads // 2,
                qk_scale=qk_scale,
                attn_drop=attn_drop,
            )
            self.window_attn = WindowAttention(
                dim // 4,
                window_size=to_2tuple(self.window_size),
                num_heads=num_heads // 2,
                qkv_bias=qkv_bias,
                qk_scale=qk_scale,
                attn_drop=attn_drop,
                proj_drop=drop)
            self.window_attn_s = WindowAttention(
                dim // 4,
                window_size=to_2tuple(self.window_size),
                num_heads=num_heads // 2,
                qkv_bias=qkv_bias,
                qk_scale=qk_scale,
                attn_drop=attn_drop,
                proj_drop=drop)
            self.drop_path = DropPath(drop_path) if drop_path > 0. else nn.Identity()
            self.fc = nn.Linear(dim, dim)
            self.norm2 = nn.LayerNorm(dim)
            mip_hidden_dim = int(dim * mlp_ratio)
            self.mlp = Mlp(in_features=dim, hidden_features=mip_hidden_dim, act_layer=nn.GELU, drop=drop)

        def forward(self, x, x_size, rpi_sa, mask):
            h, w = x_size
            b, _, c = x.shape
            shortcut = x

            qkv = self.qkv(x)
            x_window, x_qkv = torch.split(qkv, c * 3 // 2, dim=-1)

            x = x.view(b, h, w, c)
            Gh, Gw = h // self.interval_size, w // self.interval_size
            x_grid = self.grid_proj(grid_shuffle(x, h, w, c, self.interval_size).view(-1, Gh * Gw, c))
            x_qkv = grid_shuffle(x_qkv, h, w, c * 3 // 2, self.interval_size).view(-1, Gh * Gw, c * 3 // 2)

            # GSA
            x_grid_attn = self.grid_attn(x_qkv, x_grid, Gh, Gw).view(-1, Gh, Gw, c // 2)
            x_grid_attn = grid_unshuffle(x_grid_attn, b, h, w, self.interval_size).view(b, h * w, c // 2)  # b h' w' c

            x_window, x_window_s = torch.split(x_window.view(b, h, w, c * 3 // 2), c * 3 // 4, dim=-1)
            x_window = window_partition(x_window, self.window_size)  # nw*b, window_size, window_size, c
            x_window = x_window.view(-1, self.window_size * self.window_size, c * 3 // 4)  # nw*b, window_size*window_size, c

            x_window_s = torch.roll(x_window_s, shifts=(-self.shift_size, -self.shift_size), dims=(1, 2))
            x_window_s = x_window_s.view(-1, self.window_size * self.window_size, c * 3 // 4)
            # MSA
            x_win_attn = self.window_attn(x_window, rpi=rpi_sa, mask=None).view(-1, self.window_size, self.window_size,
                                                                                c // 4)
            x_win_attn = window_reverse(x_win_attn, self.window_size, h, w).view(b, h * w, c // 4)  # b h' w' c

            x_win_s_attn = self.window_attn_s(x_window_s, rpi=rpi_sa, mask=mask).view(-1, self.window_size,
                                                                                      self.window_size,c // 4)
            x_win_s_attn = window_reverse(x_win_s_attn, self.window_size, h, w).view(b, h * w, c // 4)  # b h' w' c
            x_win_s_attn = torch.roll(x_win_s_attn, shifts=(self.shift_size, self.shift_size), dims=(1, 2))

            x_win_attn = torch.cat([x_win_attn, x_win_s_attn], dim=-1)
            x = torch.cat([x_win_attn, x_grid_attn], dim=-1)
            # torch.save(x_win_attn.to(torch.device('cpu')), "x_win_attn.pth")
            # torch.save(x_win_s_attn.to(torch.device('cpu')), "_win_s_attn.pth")
            # torch.save(x_grid_attn.to(torch.device('cpu')), "x_grid_attn.pth")
            x = self.norm1(self.fc(x))

            # FFN
            x = shortcut + self.drop_path(x)
            x = x + self.drop_path(self.norm2(self.mlp(x)))

            return x


    class AttenBlocks(nn.Module):
        """ A series of attention blocks for one RHAG.

        Args:
            dim (int): Number of input channels.
            input_resolution (tuple[int]): Input resolution.
            depth (int): Number of blocks.
            num_heads (int): Number of attention heads.
            window_size (int): Local window size.
            mlp_ratio (float): Ratio of mlp hidden dim to embedding dim.
            qkv_bias (bool, optional): If True, add a learnable bias to query, key, value. Default: True
            qk_scale (float | None, optional): Override default qk scale of head_dim ** -0.5 if set.
            drop (float, optional): Dropout rate. Default: 0.0
            attn_drop (float, optional): Attention dropout rate. Default: 0.0
            drop_path (float | tuple[float], optional): Stochastic depth rate. Default: 0.0
            norm_layer (nn.Module, optional): Normalization layer. Default: nn.LayerNorm
            downsample (nn.Module | None, optional): Downsample layer at the end of the layer. Default: None
            use_checkpoint (bool): Whether to use checkpointing to save memory. Default: False.
        """

        def __init__(self,
                     dim,
                     input_resolution,
                     depth,
                     num_heads,
                     window_size,
                     interval_size,
                     mlp_ratio=4.,
                     qkv_bias=True,
                     qk_scale=None,
                     drop=0.,
                     attn_drop=0.,
                     drop_path=0.,
                     norm_layer=nn.LayerNorm,
                     downsample=None,
                     use_checkpoint=False):

            super().__init__()
            self.dim = dim
            self.input_resolution = input_resolution
            self.depth = depth
            self.use_checkpoint = use_checkpoint
            blk = []

            for i in range(depth):
                if i % 2 == 0:
                    blk.append(
                        FusedConv(
                            num_feat=dim,
                            expand_size=6,
                            attn_ratio=2
                        )
                    )
                    blk.append(
                        FAB(
                            dim=dim,
                            input_resolution=input_resolution,
                            num_heads=num_heads,
                            window_size=window_size,
                            shift_size=0,
                            mlp_ratio=mlp_ratio,
                            qkv_bias=qkv_bias,
                            qk_scale=qk_scale,
                            drop=drop,
                            attn_drop=attn_drop,
                            drop_path=drop_path[i] if isinstance(drop_path, list) else drop_path,
                            norm_layer=norm_layer)
                    )
                else:
                    blk.append(
                        FAB(
                            dim=dim,
                            input_resolution=input_resolution,
                            num_heads=num_heads,
                            window_size=window_size,
                            shift_size=window_size // 2,
                            mlp_ratio=mlp_ratio,
                            qkv_bias=qkv_bias,
                            qk_scale=qk_scale,
                            drop=drop,
                            attn_drop=attn_drop,
                            drop_path=drop_path[i] if isinstance(drop_path, list) else drop_path,
                            norm_layer=norm_layer)
                    )
            self.blocks = nn.ModuleList(blk)
            self.gab = GAB(
                window_size=window_size,
                interval_size=interval_size,
                dim=dim,
                num_heads=num_heads,
                qkv_bias=qkv_bias,
                qk_scale=qk_scale,
                attn_drop=attn_drop,
                drop=drop,
                drop_path=0.,
                mlp_ratio=mlp_ratio
            )

            self.scale = nn.Parameter(torch.empty(dim))
            trunc_normal_(self.scale, std=.02)
            # patch merging layer
            if downsample is not None:
                self.downsample = downsample(input_resolution, dim=dim, norm_layer=norm_layer)
            else:
                self.downsample = None

        def forward(self, x, x_size, params):

            for blk in self.blocks:
                x = blk(x, x_size, params['rpi_sa'], params['attn_mask'])

            y = self.gab(x, x_size, params['rpi_sa'], params['attn_mask'])
            x = x + y * self.scale

            if self.downsample is not None:
                x = self.downsample(x)
            return x


    class RHTB(nn.Module):
        """Residual Hybrid Transformer Block (RHTB).

        Args:
            dim (int): Number of input channels.
            input_resolution (tuple[int]): Input resolution.
            depth (int): Number of blocks.
            num_heads (int): Number of attention heads.
            window_size (int): Local window size.
            mlp_ratio (float): Ratio of mlp hidden dim to embedding dim.
            qkv_bias (bool, optional): If True, add a learnable bias to query, key, value. Default: True
            qk_scale (float | None, optional): Override default qk scale of head_dim ** -0.5 if set.
            drop (float, optional): Dropout rate. Default: 0.0
            attn_drop (float, optional): Attention dropout rate. Default: 0.0
            drop_path (float | tuple[float], optional): Stochastic depth rate. Default: 0.0
            norm_layer (nn.Module, optional): Normalization layer. Default: nn.LayerNorm
            downsample (nn.Module | None, optional): Downsample layer at the end of the layer. Default: None
            use_checkpoint (bool): Whether to use checkpointing to save memory. Default: False.
            img_size: Input image size.
            patch_size: Patch size.
            resi_connection: The convolutional block before residual connection.
        """

        def __init__(self,
                     dim,
                     input_resolution,
                     depth,
                     num_heads,
                     window_size,
                     interval_size,
                     mlp_ratio=4.,
                     qkv_bias=True,
                     qk_scale=None,
                     drop=0.,
                     attn_drop=0.,
                     drop_path=0.,
                     norm_layer=nn.LayerNorm,
                     downsample=None,
                     use_checkpoint=False,
                     img_size=224,
                     patch_size=4,
                     resi_connection='1conv'):
            super(RHTB, self).__init__()

            self.dim = dim
            self.input_resolution = input_resolution

            self.residual_group = AttenBlocks(
                dim=dim,
                input_resolution=input_resolution,
                depth=depth,
                num_heads=num_heads,
                window_size=window_size,
                interval_size=interval_size,
                mlp_ratio=mlp_ratio,
                qkv_bias=qkv_bias,
                qk_scale=qk_scale,
                drop=drop,
                attn_drop=attn_drop,
                drop_path=drop_path,
                norm_layer=norm_layer,
                downsample=downsample,
                use_checkpoint=use_checkpoint)

            if resi_connection == '1conv':
                self.conv = nn.Conv2d(dim, dim, 3, 1, 1)
            elif resi_connection == 'identity':
                self.conv = nn.Identity()

            self.patch_embed = PatchEmbed(
                img_size=img_size, patch_size=patch_size, in_chans=0, embed_dim=dim, norm_layer=None)

            self.patch_unembed = PatchUnEmbed(
                img_size=img_size, patch_size=patch_size, in_chans=0, embed_dim=dim, norm_layer=None)

        def forward(self, x, x_size, params):
            return self.patch_embed(self.conv(self.patch_unembed(self.residual_group(x, x_size, params), x_size))) + x


    class PatchEmbed(nn.Module):
        r""" Image to Patch Embedding

        Args:
            img_size (int): Image size.  Default: 224.
            patch_size (int): Patch token size. Default: 4.
            in_chans (int): Number of input image channels. Default: 3.
            embed_dim (int): Number of linear projection output channels. Default: 96.
            norm_layer (nn.Module, optional): Normalization layer. Default: None
        """

        def __init__(self, img_size=224, patch_size=4, in_chans=3, embed_dim=96, norm_layer=None):
            super().__init__()
            img_size = to_2tuple(img_size)
            patch_size = to_2tuple(patch_size)
            patches_resolution = [img_size[0] // patch_size[0], img_size[1] // patch_size[1]]
            self.img_size = img_size
            self.patch_size = patch_size
            self.patches_resolution = patches_resolution
            self.num_patches = patches_resolution[0] * patches_resolution[1]

            self.in_chans = in_chans
            self.embed_dim = embed_dim

            if norm_layer is not None:
                self.norm = norm_layer(embed_dim)
            else:
                self.norm = None

        def forward(self, x):
            x = x.flatten(2).transpose(1, 2)  # b Ph*Pw c
            if self.norm is not None:
                x = self.norm(x)
            return x


    class PatchUnEmbed(nn.Module):
        r""" Image to Patch Unembedding

        Args:
            img_size (int): Image size.  Default: 224.
            patch_size (int): Patch token size. Default: 4.
            in_chans (int): Number of input image channels. Default: 3.
            embed_dim (int): Number of linear projection output channels. Default: 96.
            norm_layer (nn.Module, optional): Normalization layer. Default: None
        """

        def __init__(self, img_size=224, patch_size=4, in_chans=3, embed_dim=96, norm_layer=None):
            super().__init__()
            img_size = to_2tuple(img_size)
            patch_size = to_2tuple(patch_size)
            patches_resolution = [img_size[0] // patch_size[0], img_size[1] // patch_size[1]]
            self.img_size = img_size
            self.patch_size = patch_size
            self.patches_resolution = patches_resolution
            self.num_patches = patches_resolution[0] * patches_resolution[1]

            self.in_chans = in_chans
            self.embed_dim = embed_dim

        def forward(self, x, x_size):
            x = x.transpose(1, 2).contiguous().view(x.shape[0], self.embed_dim, x_size[0], x_size[1])  # b Ph*Pw c
            return x


    class Upsample(nn.Sequential):
        """Upsample module.

        Args:
            scale (int): Scale factor. Supported scales: 2^n and 3.
            num_feat (int): Channel number of intermediate features.
        """

        def __init__(self, scale, num_feat):
            m = []
            if (scale & (scale - 1)) == 0:  # scale = 2^n
                for _ in range(int(math.log(scale, 2))):
                    m.append(nn.Conv2d(num_feat, 4 * num_feat, 3, 1, 1))
                    m.append(nn.PixelShuffle(2))
            elif scale == 3:
                m.append(nn.Conv2d(num_feat, 9 * num_feat, 3, 1, 1))
                m.append(nn.PixelShuffle(3))
            else:
                raise ValueError(f'scale {scale} is not supported. ' 'Supported scales: 2^n and 3.')
            super(Upsample, self).__init__(*m)


    class HMANet(nn.Module):
        r""" Multi-axis Blocking Hybrid Network
            A PyTorch implementation of : `Activating More Pixels in Image Super-Resolution Transformer`.
            Some codes are based on SwinIR.
        Args:
            img_size (int | tuple(int)): Input image size. Default 64
            patch_size (int | tuple(int)): Patch size. Default: 1
            in_chans (int): Number of input image channels. Default: 3
            embed_dim (int): Patch embedding dimension. Default: 96
            depths (tuple(int)): Depth of each Swin Transformer layer.
            num_heads (tuple(int)): Number of attention heads in different layers.
            window_size (int): Window size. Default: 7
            mlp_ratio (float): Ratio of mlp hidden dim to embedding dim. Default: 4
            qkv_bias (bool): If True, add a learnable bias to query, key, value. Default: True
            qk_scale (float): Override default qk scale of head_dim ** -0.5 if set. Default: None
            drop_rate (float): Dropout rate. Default: 0
            attn_drop_rate (float): Attention dropout rate. Default: 0
            drop_path_rate (float): Stochastic depth rate. Default: 0.1
            norm_layer (nn.Module): Normalization layer. Default: nn.LayerNorm.
            ape (bool): If True, add absolute position embedding to the patch embedding. Default: False
            patch_norm (bool): If True, add normalization after patch embedding. Default: True
            use_checkpoint (bool): Whether to use checkpointing to save memory. Default: False
            upscale: Upscale factor. 2/3/4/8 for image SR, 1 for denoising and compress artifact reduction
            img_range: Image range. 1. or 255.
            upsampler: The reconstruction reconstruction module. 'pixelshuffle'/'pixelshuffledirect'/'nearest+conv'/None
            resi_connection: The convolutional block before residual connection. '1conv'/'3conv'
        """

        def __init__(self,
                     img_size=64,
                     patch_size=1,
                     in_chans=3,
                     embed_dim=96,
                     depths=(6, 6, 6, 6),
                     num_heads=(6, 6, 6, 6),
                     window_size=7,
                     interval_size=4,
                     mlp_ratio=4.,
                     qkv_bias=True,
                     qk_scale=None,
                     drop_rate=0.,
                     attn_drop_rate=0.,
                     drop_path_rate=0.1,
                     norm_layer=nn.LayerNorm,
                     ape=False,
                     patch_norm=True,
                     use_checkpoint=False,
                     upscale=2,
                     img_range=1.,
                     upsampler='',
                     resi_connection='1conv',
                     **kwargs):
            super(HMANet, self).__init__()

            self.window_size = window_size
            self.shift_size = window_size // 2

            num_in_ch = in_chans
            num_out_ch = in_chans
            num_feat = 64
            self.img_range = img_range
            if in_chans == 3:
                rgb_mean = (0.4488, 0.4371, 0.4040)
                self.mean = torch.Tensor(rgb_mean).view(1, 3, 1, 1)
            else:
                self.mean = torch.zeros(1, 1, 1, 1)
            self.upscale = upscale
            self.upsampler = upsampler

            # relative position index
            relative_position_index_SA = self.calculate_rpi_sa()
            self.register_buffer('relative_position_index_SA', relative_position_index_SA)

            # ------------------------- 1, shallow feature extraction ------------------------- #
            self.conv_first = nn.Conv2d(num_in_ch, embed_dim, 3, 1, 1)

            # ------------------------- 2, deep feature extraction ------------------------- #
            self.num_layers = len(depths)
            self.embed_dim = embed_dim
            self.ape = ape
            self.patch_norm = patch_norm
            self.num_features = embed_dim
            self.mlp_ratio = mlp_ratio

            # split image into non-overlapping patches
            self.patch_embed = PatchEmbed(
                img_size=img_size,
                patch_size=patch_size,
                in_chans=embed_dim,
                embed_dim=embed_dim,
                norm_layer=norm_layer if self.patch_norm else None)
            num_patches = self.patch_embed.num_patches
            patches_resolution = self.patch_embed.patches_resolution
            self.patches_resolution = patches_resolution

            # merge non-overlapping patches into image
            self.patch_unembed = PatchUnEmbed(
                img_size=img_size,
                patch_size=patch_size,
                in_chans=embed_dim,
                embed_dim=embed_dim,
                norm_layer=norm_layer if self.patch_norm else None)

            # absolute position embedding
            if self.ape:
                self.absolute_pos_embed = nn.Parameter(torch.zeros(1, num_patches, embed_dim))
                trunc_normal_(self.absolute_pos_embed, std=.02)

            self.pos_drop = nn.Dropout(p=drop_rate)

            # stochastic depth
            dpr = [x.item() for x in torch.linspace(0, drop_path_rate, sum(depths))]  # stochastic depth decay rule

            # build Residual Hybrid Attention Groups (RHAG)
            self.layers = nn.ModuleList()
            for i_layer in range(self.num_layers):
                layer = RHTB(
                    dim=embed_dim,
                    input_resolution=(patches_resolution[0], patches_resolution[1]),
                    depth=depths[i_layer],
                    num_heads=num_heads[i_layer],
                    window_size=window_size,
                    interval_size=interval_size,
                    mlp_ratio=mlp_ratio,
                    qkv_bias=qkv_bias,
                    qk_scale=qk_scale,
                    drop=drop_rate,
                    attn_drop=attn_drop_rate,
                    drop_path=dpr[sum(depths[:i_layer]):sum(depths[:i_layer + 1])],  # no impact on SR results
                    norm_layer=norm_layer,
                    downsample=None,
                    use_checkpoint=use_checkpoint,
                    img_size=img_size,
                    patch_size=patch_size,
                    resi_connection=resi_connection)
                self.layers.append(layer)
            self.norm = norm_layer(self.num_features)

            # build the last conv layer in deep feature extraction
            if resi_connection == '1conv':
                self.conv_after_body = nn.Conv2d(embed_dim, embed_dim, 3, 1, 1)
            elif resi_connection == 'identity':
                self.conv_after_body = nn.Identity()

            # ------------------------- 3, high quality image reconstruction ------------------------- #
            if self.upsampler == 'pixelshuffle':
                # for classical SR
                self.conv_before_upsample = nn.Sequential(
                    nn.Conv2d(embed_dim, num_feat, 3, 1, 1), nn.LeakyReLU(inplace=True))
                self.upsample = Upsample(upscale, num_feat)
                self.conv_last = nn.Conv2d(num_feat, num_out_ch, 3, 1, 1)

            self.apply(self._init_weights)

        def _init_weights(self, m):
            if isinstance(m, nn.Linear):
                trunc_normal_(m.weight, std=.02)
                if isinstance(m, nn.Linear) and m.bias is not None:
                    nn.init.constant_(m.bias, 0)
            elif isinstance(m, nn.LayerNorm):
                nn.init.constant_(m.bias, 0)
                nn.init.constant_(m.weight, 1.0)

        def calculate_rpi_sa(self):
            # calculate relative position index for SA
            coords_h = torch.arange(self.window_size)
            coords_w = torch.arange(self.window_size)
            coords = torch.stack(torch.meshgrid([coords_h, coords_w]))  # 2, Wh, Ww
            coords_flatten = torch.flatten(coords, 1)  # 2, Wh*Ww
            relative_coords = coords_flatten[:, :, None] - coords_flatten[:, None, :]  # 2, Wh*Ww, Wh*Ww
            relative_coords = relative_coords.permute(1, 2, 0).contiguous()  # Wh*Ww, Wh*Ww, 2
            relative_coords[:, :, 0] += self.window_size - 1  # shift to start from 0
            relative_coords[:, :, 1] += self.window_size - 1
            relative_coords[:, :, 0] *= 2 * self.window_size - 1
            relative_position_index = relative_coords.sum(-1)  # Wh*Ww, Wh*Ww
            return relative_position_index

        def calculate_mask(self, x_size):
            # calculate attention mask for SW-MSA
            h, w = x_size
            img_mask = torch.zeros((1, h, w, 1))  # 1 h w 1
            h_slices = (slice(0, -self.window_size), slice(-self.window_size,
                                                           -self.shift_size), slice(-self.shift_size, None))
            w_slices = (slice(0, -self.window_size), slice(-self.window_size,
                                                           -self.shift_size), slice(-self.shift_size, None))
            cnt = 0
            for h in h_slices:
                for w in w_slices:
                    img_mask[:, h, w, :] = cnt
                    cnt += 1

            mask_windows = window_partition(img_mask, self.window_size)  # nw, window_size, window_size, 1
            mask_windows = mask_windows.view(-1, self.window_size * self.window_size)
            attn_mask = mask_windows.unsqueeze(1) - mask_windows.unsqueeze(2)
            attn_mask = attn_mask.masked_fill(attn_mask != 0, float(-100.0)).masked_fill(attn_mask == 0, float(0.0))

            return attn_mask

        @torch.jit.ignore
        def no_weight_decay(self):
            return {'absolute_pos_embed'}

        @torch.jit.ignore
        def no_weight_decay_keywords(self):
            return {'relative_position_bias_table'}

        def forward_features(self, x):
            x_size = (x.shape[2], x.shape[3])

            # Calculate attention mask and relative position index in advance to speed up inference.
            # The original code is very time-cosuming for large window size.
            attn_mask = self.calculate_mask(x_size).to(x.device)
            params = {'attn_mask': attn_mask, 'rpi_sa': self.relative_position_index_SA}

            x = self.patch_embed(x)
            if self.ape:
                x = x + self.absolute_pos_embed
            x = self.pos_drop(x)

            for layer in self.layers:
                x = layer(x, x_size, params)

            x = self.norm(x)  # b seq_len c
            x = self.patch_unembed(x, x_size)

            return x

        def forward(self, x):

            self.mean = self.mean.type_as(x)
            x = (x - self.mean) * self.img_range

            if self.upsampler == 'pixelshuffle':
                # for classical SR
                x = self.conv_first(x)
                x = self.conv_after_body(self.forward_features(x)) + x
                x = self.conv_before_upsample(x)
                x = self.conv_last(self.upsample(x))

            x = x / self.img_range + self.mean

            return x

    return HMANet


# ------------------------------------------------------------------------------------------------ loading
def _read(path):
    if path.lower().endswith(".safetensors"):
        from safetensors.torch import load_file
        return load_file(path)
    try: d = torch.load(path, map_location="cpu", weights_only=True)
    except Exception:
        import pickle
        class U(pickle.Unpickler):        # tensors and plain containers only: nothing else of the file is ever run
            def find_class(self, mod, name):
                if (mod, name) in (("collections", "OrderedDict"), ("torch._utils", "_rebuild_tensor_v2"), ("torch._utils", "_rebuild_parameter")) or (mod == "torch" and (name.endswith("Storage") or name in ("Size", "device", "float16", "float32"))): return super().find_class(mod, name)
                return type(name, (), {"__init__": lambda s, *a, **k: None, "__setstate__": lambda s, st: None})
        d = torch.load(path, map_location="cpu", weights_only=False, pickle_module=type("P", (), {"Unpickler": U, "load": staticmethod(lambda f, **k: U(f, **k).load())}))
    for k in ("params_ema", "params", "model_state_dict", "state_dict", "model", "net", "params-ema"):
        if isinstance(d, dict) and k in d and isinstance(d[k], dict): d = d[k]; break
    if not isinstance(d, dict): raise ValueError("this file does not hold the weights of a network")
    d = {k: v for k, v in d.items() if torch.is_tensor(v)}
    if d and all(k.startswith("module.") for k in d): d = {k[7:]: v for k, v in d.items()}
    return d

def _hma(sd):
    H = _hma_cls(); e = sd["conv_first.weight"].shape[0]; lay = sorted({int(k.split(".")[1]) for k in sd if k.startswith("layers.")}); dep = [1 + max([int(m.group(1)) for k in sd for m in [re.match(r"layers\.%d\.residual_group\.(?:blocks|layers)\.(\d+)\." % i, k)] if m] or [8]) for i in lay]; dep = [max(1, round(n * 2 / 3)) for n in dep]     # a fused convolution stands after every second block
    ups = [k for k in sd if re.match(r"upsample\.\d+\.weight", k)]; s = 1
    for k in ups: s *= int(round(math.sqrt(sd[k].shape[0] / 64)))
    ws = int(round(math.sqrt(sd["relative_position_index_SA"].shape[0]))); last = None
    for heads in (6, 4, 8):
        for ratio in (2, 4):
            try:
                n = H(img_size=64, embed_dim=e, depths=dep, num_heads=[heads] * len(dep), window_size=ws, interval_size=4, mlp_ratio=ratio, upscale=s, upsampler="pixelshuffle", resi_connection="1conv", drop_path_rate=0.0)
                n.load_state_dict(sd, strict=True); return n, s
            except Exception as x: last = x
    raise last
def _hma_cls():
    global _HMA
    try: return _HMA
    except NameError: _HMA = _hma_def(); return _HMA

def load(path):
    sd = _read(path)
    if "OFR.RNN1.0.weight" in sd: m = SOFVSR(sd); return Net(m, m.scale, m.ic, m.ic, m.frames, m.kind, half=False, mult=2, bf16=False)
    if any(k.startswith("m_layers.") for k in sd) and "m_head.0.weight" in sd:
        m = _tscunet()(state=sd); return Net(_T5(m), m.scale, 3, 3, m.clip_size, "TSCUNet", half=True)
    if "relative_position_index_SA" in sd and any("affine" in k or "gab" in k.lower() or "grid" in k.lower() for k in sd): m, s = _hma(sd); return Net(m, s, name="HMA", half=False, mult=16)
    if "conv_first.weight" in sd and "conv_after_body.weight" in sd and "body.0.conv1.weight" in sd and any(k.startswith("upsample.") for k in sd) and "relative_position_index" not in "".join(sd): m = EDSR(sd); return Net(m, m.scale, name="EDSR")
    if "conv_first.weight" in sd and "upconv1.weight" in sd and ("body.0.conv1.weight" in sd or "recon_trunk.0.conv1.weight" in sd): m = SRResNet(sd); return Net(m, m.scale, m.conv_first.in_channels, m.conv_last.out_channels, name="SRResNet")
    import spandrel
    try:
        import spandrel_extra_arches; spandrel_extra_arches.install()
    except Exception: pass
    d = spandrel.ModelLoader().load_from_state_dict(sd)
    class W(nn.Module):         # size requirements (window attention) are handled by the descriptor
        def __init__(self, d): super().__init__(); self.m = d.model; self.d = d
        def forward(self, x):
            h, w = x.shape[2:]; r = self.d.size_requirements; q, mn = max(1, r.multiple_of), max(1, r.minimum); H, W_ = max(mn, (h + q - 1) // q * q), max(mn, (w + q - 1) // q * q)
            if r.square: H = W_ = max(H, W_)
            if (H, W_) != (h, w): x = F.pad(x, (0, W_ - w, 0, H - h), mode="reflect" if H - h < h and W_ - w < w else "replicate")
            y = self.d._call_fn(self.m, x); return y[:, :, :h * s, :w * s]
    s = int(d.scale)
    return Net(W(d), d.scale, d.input_channels, d.output_channels, 1, d.architecture.name, d.supports_half, 1, d.supports_bfloat16)


class Rgb(nn.Module):
    """Any model as an RGB one: grey models get the luminance and keep the colours of the source, 4-channel ones an opaque alpha."""
    def __init__(self, n): super().__init__(); self.n = n; self.m = n.model
    def forward(self, x):       # b 3 h w, or b 3 t h w
        n = self.n; h, w = x.shape[-2:]; q = n.mult
        if q > 1 and (h % q or w % q):
            H, W_ = (h + q - 1) // q * q, (w + q - 1) // q * q; f = x.reshape(x.shape[0], -1, h, w); f = F.pad(f, (0, W_ - w, 0, H - h), mode="replicate"); return self(f.reshape(*x.shape[:-2], H, W_))[..., :h * n.scale, :w * n.scale]
        if n.inch == 3: y = self.m(x)
        elif n.inch == 1:
            k = x.new_tensor([0.299, 0.587, 0.114]).view(*([1, 3] + [1] * (x.dim() - 2))); g = (x * k).sum(1, keepdim=True); y = self.m(g)
            if n.outch == 1:
                c = x if x.dim() == 4 else x[:, :, x.shape[2] // 2]; g = g if x.dim() == 4 else g[:, :, x.shape[2] // 2]; d = c - g
                if n.scale > 1: d = F.interpolate(d.float(), scale_factor=n.scale, mode="bicubic", align_corners=False).to(y.dtype)
                y = y + d
        elif n.inch == 4: y = self.m(torch.cat((x, torch.ones_like(x[:, :1])), 1))
        else: raise ValueError("a model with %d input channels is not a picture model" % n.inch)
        return y if y.shape[1] == 3 else y[:, :3] if y.shape[1] > 3 else y.expand(-1, 3, -1, -1)
