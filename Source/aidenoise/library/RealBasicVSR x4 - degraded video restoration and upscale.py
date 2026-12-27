# FFmpeg Forge 4.2 - RealBasicVSR (Chan et al., CVPR 2022, Apache-2.0): real-world video super-resolution x4 for degraded sources
# (noise, blur, compression): an image-cleaning stage, then BasicVSR propagation. Weights: OpenMMLab (GAN model).
# Temporal model (option C of the Python / ONNX AI library): FFmpeg Forge streams the video in clips of CLIP frames
# with CONTEXT frames on each side. The network code is in forge_vsr_arch.py (AI runtime folder), the weights in
# restore-weights\ next to this file (AI Models > BasicVSR++ / RealBasicVSR installs them).
import os
SCALE = 4
CLIP = 20
CONTEXT = 4
WEIGHTS = "realbasicvsr_c64b20_1x30x8_lr5e-5_150k_reds_20211104-52f77c2c.pth"


def load_seq(device):
    from forge_vsr_arch import build
    return build("realbasicvsr_x4", os.path.join(os.path.dirname(os.path.abspath(__file__)), "restore-weights", WEIGHTS), device)
