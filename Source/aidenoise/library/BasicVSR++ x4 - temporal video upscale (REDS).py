# FFmpeg Forge 4.2 - BasicVSR++ (Chan et al., CVPR 2022, Apache-2.0): temporal video super-resolution x4. Each frame is rebuilt from its
# neighbours (second-order propagation, flow-guided deformable alignment). Weights: OpenMMLab, trained on REDS.
# Temporal model (option C of the Python / ONNX AI library): FFmpeg Forge streams the video in clips of CLIP frames
# with CONTEXT frames on each side. The network code is in forge_vsr_arch.py (AI runtime folder), the weights in
# restore-weights\ next to this file (AI Models > BasicVSR++ / RealBasicVSR installs them).
import os
SCALE = 4
CLIP = 20
CONTEXT = 4
WEIGHTS = "basicvsr_plusplus_c64n7_8x1_600k_reds4_20210217-db622b2f.pth"


def load_seq(device):
    from forge_vsr_arch import build
    return build("basicvsrpp_x4", os.path.join(os.path.dirname(os.path.abspath(__file__)), "restore-weights", WEIGHTS), device)
