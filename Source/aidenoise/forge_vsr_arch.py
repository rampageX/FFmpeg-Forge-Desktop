# FFmpeg Forge 4.2 - temporal video restoration networks for the "Python / ONNX AI" library (forge_custom_ai.py):
#   BasicVSR++ (Chan et al., CVPR 2022)  and  RealBasicVSR (Chan et al., CVPR 2022)
# Network code ported from OpenMMLab MMagic 1.2.0 (Apache-2.0, github.com/open-mmlab/mmagic) without its mmcv / mmengine
# dependencies: the modulated deformable convolution of mmcv is replaced by torchvision.ops.deform_conv2d (same maths,
# same offset layout). Parameter names are unchanged, so the official OpenMMLab checkpoints load as they are.
import os
import torch
import torch.nn as nn
import torch.nn.functional as F

try:
    from torchvision.ops import deform_conv2d as _deform_conv2d
except Exception:      # very old torchvision
    _deform_conv2d = None


def flow_warp(x, flow, interpolation="bilinear", padding_mode="zeros", align_corners=True):
    _, _, h, w = x.size()
    gy, gx = torch.meshgrid(torch.arange(0, h, device=flow.device, dtype=x.dtype),
                            torch.arange(0, w, device=flow.device, dtype=x.dtype), indexing="ij")
    grid = torch.stack((gx, gy), 2) + flow
    gfx = 2.0 * grid[:, :, :, 0] / max(w - 1, 1) - 1.0
    gfy = 2.0 * grid[:, :, :, 1] / max(h - 1, 1) - 1.0
    grid = torch.stack((gfx, gfy), dim=3).type(x.type())
    return F.grid_sample(x, grid, mode=interpolation, padding_mode=padding_mode, align_corners=align_corners)


def make_layer(block, num_blocks, **kw):
    return nn.Sequential(*[block(**kw) for _ in range(num_blocks)])


class ResidualBlockNoBN(nn.Module):
    def __init__(self, mid_channels=64, res_scale=1.0):
        super().__init__()
        self.res_scale = res_scale
        self.conv1 = nn.Conv2d(mid_channels, mid_channels, 3, 1, 1, bias=True)
        self.conv2 = nn.Conv2d(mid_channels, mid_channels, 3, 1, 1, bias=True)
        self.relu = nn.ReLU(inplace=True)

    def forward(self, x):
        return x + self.conv2(self.relu(self.conv1(x))) * self.res_scale


class ResidualBlocksWithInputConv(nn.Module):
    def __init__(self, in_channels, out_channels=64, num_blocks=30):
        super().__init__()
        self.main = nn.Sequential(nn.Conv2d(in_channels, out_channels, 3, 1, 1, bias=True),
                                  nn.LeakyReLU(negative_slope=0.1, inplace=True),
                                  make_layer(ResidualBlockNoBN, num_blocks, mid_channels=out_channels))

    def forward(self, feat):
        return self.main(feat)


class PixelShufflePack(nn.Module):
    def __init__(self, in_channels, out_channels, scale_factor, upsample_kernel):
        super().__init__()
        self.scale_factor = scale_factor
        self.upsample_conv = nn.Conv2d(in_channels, out_channels * scale_factor * scale_factor, upsample_kernel,
                                       padding=(upsample_kernel - 1) // 2)

    def forward(self, x):
        return F.pixel_shuffle(self.upsample_conv(x), self.scale_factor)


class ConvModule(nn.Module):
    """mmcv ConvModule (conv + optional ReLU), same parameter names."""
    def __init__(self, cin, cout, k, s, p, act=True):
        super().__init__()
        self.conv = nn.Conv2d(cin, cout, k, s, p, bias=True)
        self.activate = nn.ReLU(inplace=True) if act else None

    def forward(self, x):
        x = self.conv(x)
        return self.activate(x) if self.activate is not None else x


class SPyNetBasicModule(nn.Module):
    def __init__(self):
        super().__init__()
        self.basic_module = nn.Sequential(ConvModule(8, 32, 7, 1, 3), ConvModule(32, 64, 7, 1, 3), ConvModule(64, 32, 7, 1, 3),
                                          ConvModule(32, 16, 7, 1, 3), ConvModule(16, 2, 7, 1, 3, act=False))

    def forward(self, x):
        return self.basic_module(x)


class SPyNet(nn.Module):
    def __init__(self):
        super().__init__()
        self.basic_module = nn.ModuleList([SPyNetBasicModule() for _ in range(6)])
        self.register_buffer("mean", torch.Tensor([0.485, 0.456, 0.406]).view(1, 3, 1, 1))
        self.register_buffer("std", torch.Tensor([0.229, 0.224, 0.225]).view(1, 3, 1, 1))

    def compute_flow(self, ref, supp):
        n, _, h, w = ref.size()
        ref = [(ref - self.mean) / self.std]
        supp = [(supp - self.mean) / self.std]
        for _ in range(5):
            ref.append(F.avg_pool2d(ref[-1], kernel_size=2, stride=2, count_include_pad=False))
            supp.append(F.avg_pool2d(supp[-1], kernel_size=2, stride=2, count_include_pad=False))
        ref, supp = ref[::-1], supp[::-1]
        flow = ref[0].new_zeros(n, 2, h // 32, w // 32)
        for level in range(len(ref)):
            flow_up = flow if level == 0 else F.interpolate(flow, scale_factor=2, mode="bilinear", align_corners=True) * 2.0
            flow = flow_up + self.basic_module[level](torch.cat(
                [ref[level], flow_warp(supp[level], flow_up.permute(0, 2, 3, 1), padding_mode="border"), flow_up], 1))
        return flow

    def forward(self, ref, supp):
        h, w = ref.shape[2:4]
        w_up = w if w % 32 == 0 else 32 * (w // 32 + 1)
        h_up = h if h % 32 == 0 else 32 * (h // 32 + 1)
        ref = F.interpolate(ref, size=(h_up, w_up), mode="bilinear", align_corners=False)
        supp = F.interpolate(supp, size=(h_up, w_up), mode="bilinear", align_corners=False)
        flow = F.interpolate(self.compute_flow(ref, supp), size=(h, w), mode="bilinear", align_corners=False)
        flow[:, 0, :, :] *= float(w) / float(w_up)
        flow[:, 1, :, :] *= float(h) / float(h_up)
        return flow


class SecondOrderDeformableAlignment(nn.Module):
    """mmcv ModulatedDeformConv2d + the second-order offsets of BasicVSR++ (parameters: weight, bias, conv_offset)."""
    def __init__(self, in_channels, out_channels, kernel_size=3, padding=1, deform_groups=16, max_residue_magnitude=10):
        super().__init__()
        self.in_channels, self.out_channels = in_channels, out_channels
        self.kernel_size, self.stride, self.padding, self.dilation = kernel_size, 1, padding, 1
        self.deform_groups = deform_groups
        self.max_residue_magnitude = max_residue_magnitude
        self.weight = nn.Parameter(torch.zeros(out_channels, in_channels, kernel_size, kernel_size))
        self.bias = nn.Parameter(torch.zeros(out_channels))
        self.conv_offset = nn.Sequential(
            nn.Conv2d(3 * out_channels + 4, out_channels, 3, 1, 1), nn.LeakyReLU(negative_slope=0.1, inplace=True),
            nn.Conv2d(out_channels, out_channels, 3, 1, 1), nn.LeakyReLU(negative_slope=0.1, inplace=True),
            nn.Conv2d(out_channels, out_channels, 3, 1, 1), nn.LeakyReLU(negative_slope=0.1, inplace=True),
            nn.Conv2d(out_channels, 27 * deform_groups, 3, 1, 1))

    def forward(self, x, extra_feat, flow_1, flow_2):
        out = self.conv_offset(torch.cat([extra_feat, flow_1, flow_2], dim=1))
        o1, o2, mask = torch.chunk(out, 3, dim=1)
        offset = self.max_residue_magnitude * torch.tanh(torch.cat((o1, o2), dim=1))
        offset_1, offset_2 = torch.chunk(offset, 2, dim=1)
        offset_1 = offset_1 + flow_1.flip(1).repeat(1, offset_1.size(1) // 2, 1, 1)
        offset_2 = offset_2 + flow_2.flip(1).repeat(1, offset_2.size(1) // 2, 1, 1)
        offset = torch.cat([offset_1, offset_2], dim=1)
        mask = torch.sigmoid(mask)
        if _deform_conv2d is None:
            raise RuntimeError("torchvision with deform_conv2d is needed for BasicVSR++")
        return _deform_conv2d(x, offset.to(x.dtype), self.weight, self.bias, stride=self.stride, padding=self.padding,
                              dilation=self.dilation, mask=mask.to(x.dtype))


class BasicVSRPlusPlusNet(nn.Module):
    def __init__(self, mid_channels=64, num_blocks=7, max_residue_magnitude=10, is_low_res_input=True, cpu_cache_length=100):
        super().__init__()
        self.mid_channels = mid_channels
        self.is_low_res_input = is_low_res_input
        self.cpu_cache_length = cpu_cache_length
        self.spynet = SPyNet()
        if is_low_res_input:
            self.feat_extract = ResidualBlocksWithInputConv(3, mid_channels, 5)
        else:
            self.feat_extract = nn.Sequential(nn.Conv2d(3, mid_channels, 3, 2, 1), nn.LeakyReLU(negative_slope=0.1, inplace=True),
                                              nn.Conv2d(mid_channels, mid_channels, 3, 2, 1), nn.LeakyReLU(negative_slope=0.1, inplace=True),
                                              ResidualBlocksWithInputConv(mid_channels, mid_channels, 5))
        self.deform_align = nn.ModuleDict()
        self.backbone = nn.ModuleDict()
        for i, module in enumerate(["backward_1", "forward_1", "backward_2", "forward_2"]):
            self.deform_align[module] = SecondOrderDeformableAlignment(2 * mid_channels, mid_channels, 3, padding=1, deform_groups=16,
                                                                       max_residue_magnitude=max_residue_magnitude)
            self.backbone[module] = ResidualBlocksWithInputConv((2 + i) * mid_channels, mid_channels, num_blocks)
        self.reconstruction = ResidualBlocksWithInputConv(5 * mid_channels, mid_channels, 5)
        self.upsample1 = PixelShufflePack(mid_channels, mid_channels, 2, upsample_kernel=3)
        self.upsample2 = PixelShufflePack(mid_channels, 64, 2, upsample_kernel=3)
        self.conv_hr = nn.Conv2d(64, 64, 3, 1, 1)
        self.conv_last = nn.Conv2d(64, 3, 3, 1, 1)
        self.img_upsample = nn.Upsample(scale_factor=4, mode="bilinear", align_corners=False)
        self.lrelu = nn.LeakyReLU(negative_slope=0.1, inplace=True)

    def check_if_mirror_extended(self, lqs):
        self.is_mirror_extended = False
        if lqs.size(1) % 2 == 0:
            a, b = torch.chunk(lqs, 2, dim=1)
            if torch.norm(a - b.flip(1)) == 0:
                self.is_mirror_extended = True

    def _dev(self, t):
        return t.to(self.device_) if self.cpu_cache else t

    def compute_flow(self, lqs):
        n, t, c, h, w = lqs.size()
        l1 = lqs[:, :-1].reshape(-1, c, h, w)
        l2 = lqs[:, 1:].reshape(-1, c, h, w)
        fb = self.spynet(l1, l2).view(n, t - 1, 2, h, w)
        ff = None if self.is_mirror_extended else self.spynet(l2, l1).view(n, t - 1, 2, h, w)
        if self.cpu_cache:
            fb = fb.cpu()
            ff = ff.cpu() if ff is not None else None
        return ff, fb

    def propagate(self, feats, flows, module_name):
        n, t, _, h, w = flows.size()
        frame_idx = list(range(0, t + 1))
        flow_idx = list(range(-1, t))
        mapping_idx = list(range(0, len(feats["spatial"])))
        mapping_idx += mapping_idx[::-1]
        if "backward" in module_name:
            frame_idx = frame_idx[::-1]
            flow_idx = frame_idx
        feat_prop = flows.new_zeros(n, self.mid_channels, h, w)
        feat_prop = self._dev(feat_prop)
        for i, idx in enumerate(frame_idx):
            feat_current = self._dev(feats["spatial"][mapping_idx[idx]])
            if i > 0:
                flow_n1 = self._dev(flows[:, flow_idx[i]])
                cond_n1 = flow_warp(feat_prop, flow_n1.permute(0, 2, 3, 1))
                feat_n2 = torch.zeros_like(feat_prop)
                flow_n2 = torch.zeros_like(flow_n1)
                cond_n2 = torch.zeros_like(cond_n1)
                if i > 1:
                    feat_n2 = self._dev(feats[module_name][-2])
                    flow_n2 = self._dev(flows[:, flow_idx[i - 1]])
                    flow_n2 = flow_n1 + flow_warp(flow_n2, flow_n1.permute(0, 2, 3, 1))
                    cond_n2 = flow_warp(feat_n2, flow_n2.permute(0, 2, 3, 1))
                cond = torch.cat([cond_n1, feat_current, cond_n2], dim=1)
                feat_prop = torch.cat([feat_prop, feat_n2], dim=1)
                feat_prop = self.deform_align[module_name](feat_prop, cond, flow_n1, flow_n2)
            feat = [feat_current] + [self._dev(feats[k][idx]) for k in feats if k not in ["spatial", module_name]] + [feat_prop]
            feat = torch.cat(feat, dim=1)
            feat_prop = feat_prop + self.backbone[module_name](feat)
            feats[module_name].append(feat_prop.cpu() if self.cpu_cache else feat_prop)
        if "backward" in module_name:
            feats[module_name] = feats[module_name][::-1]
        return feats

    def upsample(self, lqs, feats):
        outputs = []
        num_outputs = len(feats["spatial"])
        mapping_idx = list(range(0, num_outputs))
        mapping_idx += mapping_idx[::-1]
        for i in range(0, lqs.size(1)):
            hr = [feats[k].pop(0) for k in feats if k != "spatial"]
            hr.insert(0, feats["spatial"][mapping_idx[i]])
            hr = self._dev(torch.cat(hr, dim=1))
            hr = self.reconstruction(hr)
            hr = self.lrelu(self.upsample1(hr))
            hr = self.lrelu(self.upsample2(hr))
            hr = self.lrelu(self.conv_hr(hr))
            hr = self.conv_last(hr)
            if self.is_low_res_input:
                hr = hr + self.img_upsample(self._dev(lqs[:, i]))
            else:
                hr = hr + self._dev(lqs[:, i])
            outputs.append(hr.cpu() if self.cpu_cache else hr)
        return torch.stack(outputs, dim=1)

    def forward(self, lqs):
        n, t, c, h, w = lqs.size()
        self.device_ = lqs.device
        self.cpu_cache = t > self.cpu_cache_length and lqs.is_cuda
        if self.is_low_res_input:
            lqs_down = lqs.clone()
        else:
            lqs_down = F.interpolate(lqs.view(-1, c, h, w), scale_factor=0.25, mode="bicubic").view(n, t, c, h // 4, w // 4)
        self.check_if_mirror_extended(lqs)
        feats = {}
        f_ = self.feat_extract(lqs.view(-1, c, h, w))
        hh, ww = f_.shape[2:]
        f_ = f_.view(n, t, -1, hh, ww)
        feats["spatial"] = [f_[:, i] for i in range(0, t)]
        ff, fb = self.compute_flow(lqs_down)
        for it in [1, 2]:
            for direction in ["backward", "forward"]:
                module = "%s_%d" % (direction, it)
                feats[module] = []
                flows = fb if direction == "backward" else (ff if ff is not None else fb.flip(1))
                feats = self.propagate(feats, flows, module)
        return self.upsample(lqs, feats)


class BasicVSRNet(nn.Module):
    def __init__(self, mid_channels=64, num_blocks=30):
        super().__init__()
        self.mid_channels = mid_channels
        self.spynet = SPyNet()
        self.backward_resblocks = ResidualBlocksWithInputConv(mid_channels + 3, mid_channels, num_blocks)
        self.forward_resblocks = ResidualBlocksWithInputConv(mid_channels + 3, mid_channels, num_blocks)
        self.fusion = nn.Conv2d(mid_channels * 2, mid_channels, 1, 1, 0, bias=True)
        self.upsample1 = PixelShufflePack(mid_channels, mid_channels, 2, upsample_kernel=3)
        self.upsample2 = PixelShufflePack(mid_channels, 64, 2, upsample_kernel=3)
        self.conv_hr = nn.Conv2d(64, 64, 3, 1, 1)
        self.conv_last = nn.Conv2d(64, 3, 3, 1, 1)
        self.img_upsample = nn.Upsample(scale_factor=4, mode="bilinear", align_corners=False)
        self.lrelu = nn.LeakyReLU(negative_slope=0.1, inplace=True)

    def forward(self, lrs):
        n, t, c, h, w = lrs.size()
        mirror = False
        if t % 2 == 0:
            a, b = torch.chunk(lrs, 2, dim=1)
            mirror = bool(torch.norm(a - b.flip(1)) == 0)
        l1 = lrs[:, :-1].reshape(-1, c, h, w)
        l2 = lrs[:, 1:].reshape(-1, c, h, w)
        fb = self.spynet(l1, l2).view(n, t - 1, 2, h, w)
        ff = None if mirror else self.spynet(l2, l1).view(n, t - 1, 2, h, w)
        outputs = []
        feat_prop = lrs.new_zeros(n, self.mid_channels, h, w)
        for i in range(t - 1, -1, -1):
            if i < t - 1:
                feat_prop = flow_warp(feat_prop, fb[:, i].permute(0, 2, 3, 1))
            feat_prop = self.backward_resblocks(torch.cat([lrs[:, i], feat_prop], dim=1))
            outputs.append(feat_prop)
        outputs = outputs[::-1]
        feat_prop = torch.zeros_like(feat_prop)
        for i in range(0, t):
            lr_curr = lrs[:, i]
            if i > 0:
                flow = ff[:, i - 1] if ff is not None else fb[:, -i]
                feat_prop = flow_warp(feat_prop, flow.permute(0, 2, 3, 1))
            feat_prop = self.forward_resblocks(torch.cat([lr_curr, feat_prop], dim=1))
            out = torch.cat([outputs[i], feat_prop], dim=1)
            out = self.lrelu(self.fusion(out))
            out = self.lrelu(self.upsample1(out))
            out = self.lrelu(self.upsample2(out))
            out = self.lrelu(self.conv_hr(out))
            out = self.conv_last(out) + self.img_upsample(lr_curr)
            outputs[i] = out
        return torch.stack(outputs, dim=1)


class RealBasicVSRNet(nn.Module):
    def __init__(self, mid_channels=64, num_propagation_blocks=20, num_cleaning_blocks=20, dynamic_refine_thres=5):
        super().__init__()
        self.dynamic_refine_thres = dynamic_refine_thres / 255.0
        self.image_cleaning = nn.Sequential(ResidualBlocksWithInputConv(3, mid_channels, num_cleaning_blocks),
                                            nn.Conv2d(mid_channels, 3, 3, 1, 1, bias=True))
        self.basicvsr = BasicVSRNet(mid_channels, num_propagation_blocks)

    def forward(self, lqs):
        n, t, c, h, w = lqs.size()
        for _ in range(0, 3):          # cleaning stage, repeated while the residue is still large
            lqs = lqs.reshape(-1, c, h, w)
            residues = self.image_cleaning(lqs)
            lqs = (lqs + residues).view(n, t, c, h, w)
            if torch.mean(torch.abs(residues)) < self.dynamic_refine_thres:
                break
        return self.basicvsr(lqs)


# ---------------------------------------------------------------------------------------------------------------------
MODELS = {
    # name: (constructor, scale, minimum input size, input multiple)
    "basicvsrpp_x4":         (lambda: BasicVSRPlusPlusNet(64, 7, is_low_res_input=True), 4, 64, 1),
    "basicvsrpp_decompress": (lambda: BasicVSRPlusPlusNet(128, 25, is_low_res_input=False), 1, 256, 4),
    "realbasicvsr_x4":       (lambda: RealBasicVSRNet(64, 20, 20, 5), 4, 64, 1),
}


def weights_dir():
    here = os.path.dirname(os.path.abspath(__file__))
    for d in (os.environ.get("FORGE_WEIGHTS", ""), os.path.join(here, "restore-weights")):
        if d and os.path.isdir(d):
            return d
    return os.path.join(here, "restore-weights")


def load_state(path):
    sd = torch.load(path, map_location="cpu", weights_only=False)
    if isinstance(sd, dict) and "state_dict" in sd:
        sd = sd["state_dict"]
    if isinstance(sd, dict) and "params_ema" in sd:
        sd = sd["params_ema"]
    # MMagic keeps the training network under "generator." and, for RealBasicVSR, its moving average under
    # "generator_ema." - the one used for testing; that one is preferred when present
    pre = "generator_ema." if any(k.startswith("generator_ema.") for k in sd) else "generator."
    out = {}
    for k, v in sd.items():
        if k.startswith(pre):
            out[k[len(pre):]] = v
        elif not k.startswith(("generator", "discriminator", "perceptual")):
            out[k[7:] if k.startswith("module.") else k] = v
    return out


def build(name, weights, device):
    ctor, scale, minsize, mult = MODELS[name]
    net = ctor()
    path = weights if os.path.isabs(weights) else os.path.join(weights_dir(), weights)
    if not os.path.isfile(path):
        raise FileNotFoundError("weights not found: %s (AI Models > install this model)" % path)
    sd = load_state(path)
    missing, unexpected = net.load_state_dict(sd, strict=False)
    missing = [m for m in missing if not m.endswith(("spynet.mean", "spynet.std"))]
    if missing:
        raise RuntimeError("%s: %d parameters missing in %s (first: %s)" % (name, len(missing), os.path.basename(path), missing[0]))
    net.eval().to(device)
    for p in net.parameters():
        p.requires_grad_(False)
    return SeqRunner(net, scale, minsize, mult)


class SeqRunner:
    """Calls the network on a clip (1, T, 3, H, W, values 0..1), padding the frames to the size the network needs."""
    def __init__(self, net, scale, minsize, mult):
        self.net, self.scale, self.minsize, self.mult = net, scale, minsize, mult

    def __call__(self, x):
        n, t, c, h, w = x.shape
        ph = max(self.minsize, -(-h // self.mult) * self.mult) - h
        pw = max(self.minsize, -(-w // self.mult) * self.mult) - w
        if ph or pw:
            x = F.pad(x.view(n * t, c, h, w), (0, pw, 0, ph), mode="replicate").view(n, t, c, h + ph, w + pw)
        y = self.net(x)
        return y[:, :, :, :h * self.scale, :w * self.scale]
