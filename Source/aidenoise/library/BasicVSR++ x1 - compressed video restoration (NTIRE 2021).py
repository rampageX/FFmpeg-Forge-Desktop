# FFmpeg Forge 4.2 - BasicVSR++ (Chan et al., Apache-2.0), NTIRE 2021 video quality enhancement winner: removes compression artefacts
# (blocks, ringing, mosquito noise) of heavily compressed videos, same size out. Weights: OpenMMLab.
# Temporal model (option C of the Python / ONNX AI library): FFmpeg Forge streams the video in clips of CLIP frames
# with CONTEXT frames on each side. The network code is in forge_vsr_arch.py (AI runtime folder), the weights in
# restore-weights\ next to this file (AI Models > BasicVSR++ / RealBasicVSR installs them).
import os
SCALE = 1
CLIP = 12
CONTEXT = 3
WEIGHTS = "basicvsr_plusplus_c128n25_ntire_decompress_track1_20210223-7b2eba02.pth"


def load_seq(device):
    from forge_vsr_arch import build
    return build("basicvsrpp_decompress", os.path.join(os.path.dirname(os.path.abspath(__file__)), "restore-weights", WEIGHTS), device)
