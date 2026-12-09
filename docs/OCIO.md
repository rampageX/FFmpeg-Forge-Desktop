# Optional OpenColorIO (no AI runtime)

For portable installations, open PowerShell in the folder containing FFmpegForge.exe and run:

```powershell
py -3.11 -m venv Tools/ocio-venv
.\Tools\ocio-venv\Scripts\python.exe -m pip install opencolorio==2.4.2
```

For non-portable installations, use the same directory structure under %LOCALAPPDATA%/FFmpegForge. Forge never installs packages, searches PATH or downloads models. Keep the interpreter and packages trusted. The exact OpenColorIO version is checked when the helper executes.

Color Studio → Colour management → ACES — OpenColorIO studio config. ACES 1.3 Studio config v2.2.0 is embedded in OCIO 2.4.2: https://opencolorio.readthedocs.io/en/v2.4.2/configurations/aces_studio.html . This uses the official Rec.1886 Rec.709 display space → ACEScct and ACES 1.0 SDR Video output transforms baked to 65³ LUTs. The video path is bounded to native-size/rate tagged progressive limited-range Rec.709 8/10-bit; wheels and curves are supported between the two LUTs. The finite 0–1 integer working range and LUT interpolation mean this is not a full unclipped floating-point scene-linear ACES pipeline.

The generic OCIO selector also supports a bounded production path in the main Color Studio and Pipeline: tagged native-size progressive limited-range Rec.709 8/10-bit, Rec.1886 Rec.709 - Display input, the same output space or the Rec.709 display with ACES 1.0 - SDR Video / Un-tone-mapped view. Wheels and curves precede the baked transform. Other color spaces are preview-only, because their signal cannot be published with Rec.709 tags. External .ocio configurations remain gated because their FileTransforms may reference additional local or network paths. No network requests or external files are needed for the fixed built-in config. Generated LUTs are process-isolated; normal exit cleans them up.

OpenColorIO is BSD-3-Clause: https://github.com/AcademySoftwareFoundation/OpenColorIO .
