# FFmpeg Forge Lite 3.1.0

Portable Windows desktop toolkit for video, audio and image conversion and processing. Based on Lite 2.3.5 with conventional local GUI features from upstream 4.1, a compact main workspace and square Graphite Aurora controls.

**Download:** [FFMpegForgeLite.v3.1.0.zip](https://github.com/rampageX/FFmpeg-Forge-Desktop/releases/download/v3.1.0/FFMpegForgeLite.v3.1.0.zip)

Extract the ZIP, run **FFmpegForge.exe**, then select your own **FFmpeg location...** (ffmpeg.exe with ffprobe.exe alongside). No FFmpeg binaries are bundled.

The native VMAF v1 helper is included under `tools/vmaf` for Encoding Lab; keep that directory beside the executable.

## Features

- **Convert & Batch Processing:** video, audio and images; per-file settings, filters, metadata, subtitles, DVD/Blu-ray RIP and local watch folders.
- **Encoding Lab:** SDR/HDR VMAF, VFR comparison, batch parameter matrices, budgeted search, local resume and HTML reports.
- **AutoPilot & Restoration:** source diagnostics and repair, deinterlacing, crop and restoration workflows.
- **Color Studio & Audio Lab:** color grading, HDR/color tools, audio processing and channel routing.
- **Toolbox:** local media inspection, editing, verification and auxiliary tools.
- **Pipeline & Multitrack:** local processing graphs and timeline editing.

Optional engines require compatible hardware and configured local dependencies. No new AI, CLI, network, OFX or Photoshop features are introduced.

## Development

Run **build.bat** on Windows with the .NET Framework C# compiler to generate `dist/FFmpegForge.exe`.

[Release notes](docs/RELEASE-3.1.0.md) · [Development guidance](docs/DEVELOPMENT.md)

Original project: https://github.com/Aaronstanley78/FFmpeg-Forge-Desktop
