# Optional WPE audio restoration

Audio Lab → Restoration → WPE → WAV. This is statistical weighted prediction error (WPE), not a neural model. Install into a trusted dedicated Windows Python 3.11 environment if desired:

```powershell
py -3.11 -m venv .wpe
.\.wpe\Scripts\python.exe -m pip install numpy==1.26.4 scipy==1.13.1 soundfile==0.12.1 nara_wpe==0.0.11
```

Select that environment's python.exe when prompted. No packages are installed by Forge, no model download, no Python environment bundled. NARA-WPE is MIT: https://github.com/fgnt/nara_wpe. This integration uses its NumPy backend; no TensorFlow/PyTorch.

Initial bounded route: 1–30 seconds, local single native 48 kHz mono/stereo audio stream, float WAV export. WPE operates before the selected conventional Audio Lab treatments. Strength controls taps and wet/dry mix. Exact dual-mono stereo is processed as a rank-one observation and restored to two identical channels; genuine stereo uses multichannel prediction. Invalid output peaks or nonfinite samples fail closed. Existing Apply to conversion does not enable WPE. Long sources, main conversion, quality evaluation on natural dialogue and multitrack are pending.
