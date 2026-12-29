#!/usr/bin/env python3
"""FFmpeg Forge - converts the official MIRNet-v2 weights to ONNX files for ForgeWinky (ONNX Runtime).

  git clone https://github.com/swz30/MIRNetv2        weights: its release v1.0.0 (sr_x2, sr_x3, sr_x4, real_denoising .pth)
  pip install torch onnx onnxruntime
  python export_mirnet.py <MIRNetv2 folder> <folder of the .pth files> <output folder> <folder of test pictures (.png)>

The network is the authors' (Zamir et al., TPAMI 2022, Academic Public License, non-commercial). Same calculation, written with
fewer operations: the softmax of two values is a sigmoid of their difference, and the reshapes do not depend on the size.
The calculation is in 32 bits. The weights are stored in 16 bits when that makes no visible difference, else in 32 bits.
Each file is compared with the original network on real pictures (on pure random noise the network itself is not stable).
"""
import glob, hashlib, os, sys
from runpy import run_path
import cv2, numpy as np, onnx, onnxruntime, torch
from onnx import TensorProto, helper, numpy_helper

repo, weights, out, pictures = sys.argv[1:5]
M = run_path(os.path.join(repo, 'basicsr', 'models', 'archs', 'mirnet_v2_arch.py'))


def context(self, x):
    mask = self.softmax(self.conv_mask(x).flatten(2))                          # N 1 HW
    c = torch.matmul(x.flatten(2), mask.transpose(1, 2)).unsqueeze(3)          # N C 1 1
    return x + self.channel_add_conv(c)


def skff(self, f):
    a, b = f
    z = self.conv_du((a + b).mean((2, 3), keepdim=True))
    w = torch.sigmoid(self.fcs[0](z) - self.fcs[1](z))
    return a * w + b * (1 - w)


FILES = [('sr_x2', 'MIRNetv2-SR_x2'), ('sr_x3', 'MIRNetv2-SR_x3'), ('sr_x4', 'MIRNetv2-SR_x4'), ('real_denoising', 'MIRNetv2-Denoise')]
os.makedirs(out, exist_ok=True)
for src, dst in FILES:
    def net():
        n = M['MIRNet_v2'](); n.load_state_dict(torch.load(os.path.join(weights, src + '.pth'), map_location='cpu', weights_only=True)['params'], strict=True); return n.eval()
    ref, fast = net(), net()
    for m in fast.modules():
        if type(m).__name__ == 'ContextBlock': m.forward = context.__get__(m)
        if type(m).__name__ == 'SKFF': m.forward = skff.__get__(m)
    path = os.path.join(out, dst + '.onnx')
    with torch.inference_mode():
        torch.onnx.export(fast, torch.rand(1, 3, 64, 64), path, opset_version=17, input_names=['input'], output_names=['output'], dynamo=False,
                          dynamic_axes={'input': {0: 'batch', 2: 'height', 3: 'width'}, 'output': {0: 'batch', 2: 'height', 3: 'width'}})
    def measure():
        s = onnxruntime.InferenceSession(path, providers=['CPUExecutionProvider']); worst = mean = 0
        for p in sorted(glob.glob(os.path.join(pictures, '*.png'))):
            im = cv2.imread(p)[:, :, ::-1]; f = max(1, int(dst[-1]) if dst[-1].isdigit() else 1); h, w = 192, 256; y, x = (im.shape[0] - h // f) // 2, (im.shape[1] - w // f) // 2
            c = cv2.resize(im[y:y + h // f, x:x + w // f], (w, h), interpolation=cv2.INTER_CUBIC); t = torch.from_numpy(c.copy()).permute(2, 0, 1)[None].float() / 255
            with torch.inference_mode(): r = ref(t).clamp(0, 1).numpy()
            d = np.abs(s.run(None, {'input': t.numpy()})[0].clip(0, 1) - r) * 255; worst = max(worst, float(d.max())); mean = max(mean, float(d.mean()))
        return worst, mean

    full = open(path, 'rb').read(); g = onnx.load(path); casts = []
    for t in list(g.graph.initializer):
        if t.data_type != TensorProto.FLOAT or np.prod(t.dims) < 64: continue
        h = numpy_helper.from_array(numpy_helper.to_array(t).astype(np.float16), t.name + '_h'); g.graph.initializer.remove(t); g.graph.initializer.append(h)
        casts.append(helper.make_node('Cast', [t.name + '_h'], [t.name], to=TensorProto.FLOAT))
    nodes = casts + list(g.graph.node); del g.graph.node[:]; g.graph.node.extend(nodes)
    onnx.checker.check_model(g); onnx.save(g, path); worst, mean = measure(); bits = 16
    if worst > 0.5 or mean > 0.05:                 # too sensitive: the original 32-bit weights
        print('   16 bits refused for %s: max %.2f, mean %.3f' % (dst, worst, mean)); open(path, 'wb').write(full); worst, mean = measure(); bits = 32
        assert worst < 0.1, (dst, worst)
    print('%-18s %d bits %5.1f MB  difference max %.2f, mean %.3f of 255  %s' % (dst, bits, os.path.getsize(path) / 1e6, worst, mean, hashlib.sha256(open(path, 'rb').read()).hexdigest()))
