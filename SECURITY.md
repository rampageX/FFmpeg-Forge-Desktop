# FFmpeg Forge — security, transparency and build provenance

This document describes what FFmpeg Forge does on your computer, what it never does, where every binary in the
portable package comes from, and how to rebuild the program yourself and get exactly the same file.
It reflects the security review made for version 3.0.1.2.

## What FFmpeg Forge does

- It converts files with FFmpeg and FFprobe (started directly with an argument list, never through a shell).
- It runs its optional helpers only when you use the matching feature: `ForgeRTX.exe` (NVIDIA RTX Video),
  `ForgeOptiX.exe` (OptiX Denoiser), `winky\ForgeWinky.exe` (WinkyUpscaler 2), `dovi_tool.exe` (Dolby Vision), the Python helpers of the AI engines, Monkey's
  Audio `MAC.exe`, and Visual Enhancer's `VE_CLI.exe` if you point it to your own installation.
- When you click an **Install …** button of an optional AI engine, it copies the matching plain-text script from the
  `installers` folder into that engine's folder and runs it in a visible console window. You can read these scripts
  before using them.
- It stops its own child processes (`taskkill /T /F` on their process id) when you cancel a conversion.
- It opens web pages (FFmpeg filter documentation, the Monkey's Audio download page) in your browser when you click them.

## What FFmpeg Forge never does

- No telemetry, no analytics, no update check, no background network connection. Network access
  happens only when you ask for something: an installer script, a model you choose (since 2027.0, `FFmpegForge.exe`
  downloads the OpenModelDB and Stem Studio models itself), a stream, a video link, or the optional render nodes.
- No collection or transmission of personal data. It does not read your user name, computer name, hardware identifiers,
  browser data or clipboard (it only writes to the clipboard when you click "Copy").
- No autostart entries, no scheduled tasks, no services, no firewall or Defender changes. The registry is changed
  only if you tick **Explorer right-click menu** (OUTPUT page): see below.
- No administrator rights: the manifest requests `asInvoker`, and the installers work in FFmpeg Forge's own folder.
- No obfuscation, no packer (no UPX), no anti-debugging, no virtual-machine or sandbox detection, no encrypted strings,
  no code downloaded and executed by the program itself.

## Explorer right-click menu (optional, off by default)

When you tick **Explorer right-click menu**, FFmpeg Forge adds, for your Windows account
only (no administrator rights):

- `HKEY_CURRENT_USER\Software\Classes\SystemFileAssociations\.<extension>\shell\FFmpegForge.Convert` for each video,
  audio and image extension FFmpeg Forge reads (the menu entry and its icon);
- `HKEY_CURRENT_USER\Software\Classes\FFmpegForge.QuickConvert.Video`, `.Image` and `.Audio` (the entries of the
  menu, which start `FFmpegForge.exe` with the selected file).

It also writes the icons of the menu into `Settings/menu`, and your last choice of each kind into `Settings/explorer.ini`
("Same as last time").

Unticking the option or running `FFmpegForge.exe --unregister-shell`
removes exactly these keys and the icons. Before a conversion, FFmpeg Forge runs a tiny local FFmpeg test encode to find the GPU encoder
(NVENC, AMF, Quick Sync or Vulkan Video); nothing is sent over the network. The menu starts a
small progress window that converts the selected files next to the originals, never over them; the copies started by
Explorer for each selected file hand their file to the first one through a local named pipe (no network).
With the SeedVR2 1.4B model (3.0.1.5), the menu writes `forge_seedvr2_stream.py` (embedded in FFmpegForge.exe,
readable in `Source/aidenoise`) into a temporary folder and runs it with the Python of your SeedVR2 installation; it
starts SeedVR2's official command line (adding the 1.4B model, downloaded from huggingface.co/lvladikov/SeedVR2-1.4B)
and pipes the frames to FFmpeg. The temporary folder is deleted afterwards.

## Data stored on your computer (portable mode: the `Settings` folder)

| File | Content |
| --- | --- |
| `Settings/settings.ini` | your choices in the interface and the folders you selected |
| `Settings/formats.cache` | the list of formats of your FFmpeg build |
| `FFmpegForge-error.log` | only after an unexpected error: program folder, Windows version, technical error details |
| `Kandinsky/last_run.log` | log of the last Kandinsky Upscaler run |
| `Settings/player.ini` | Forge Player choices (picture quality, audio device, equalizer, compressor and pitch values) |

Nothing of this leaves your computer.

## Network access (only after you click an Install button or use an AI engine)

| Host | Why | Integrity |
| --- | --- | --- |
| github.com (astral-sh/uv) | uv 0.13.10, the Python installer | SHA-256 checked |
| github.com (cszn/KAIR) | SCUNet denoiser model | SHA-256 checked |
| github.com (source archives) | VOSR, WanGP, SeedVR2, RelayVSR, kandinsky-6-sr; 4.2: BiRefNet, SAM 2, ProPainter | pinned to a commit |
| download.openmmlab.com | 4.2: BasicVSR++ and RealBasicVSR weights (AI Models) | SHA-256 prefix published in the file name checked |
| download.pytorch.org, pypi.org | PyTorch and Python packages | official indexes, HTTPS |
| github.com, huggingface.co, drive.google.com, mega.nz, mediafire.com, pcloud, OneDrive, dropbox.com, objectstorage.us-phoenix-1.oraclecloud.com | 2027.0: the OpenModelDB model you choose, from the addresses its author gave | size and SHA-256 of the OpenModelDB catalogue checked |
| github.com (nomadkaraoke/python-audio-separator, ZFTurbo/Music-Source-Separation-Training) | 2027.0: the Stem Studio models | SHA-256 checked |
| huggingface.co | AI model weights | HTTPS; RelayVSR and Kandinsky VSR 2.0 pinned to a commit |
| iptv-org.github.io | Forge Player, Online TV and radio > TV channels: the public channel lists of the iptv-org project, only when you click Load | HTTPS; the streams themselves come from each broadcaster |
| all.api.radio-browser.info | Forge Player, Online TV and radio > Web radio: the station search of the radio-browser.info community directory, only when you click Search (sends the name, country and genre typed) | HTTPS |
| github.com (yt-dlp/yt-dlp, denoland/deno) | Download a video: the latest yt-dlp and Deno releases, only when you accept their installation (also `install_tools.bat ytdlp`) | SHA-256 checked against the checksum files published with each release |
| the addresses you type or open | Forge Player streams and playlist URLs | as given; nothing is sent besides the request itself |
| the video links you paste | Download a video and Forge Player site links: yt-dlp (`Tools\yt-dlp\yt-dlp.exe`) contacts that site, and for YouTube runs the site's player JavaScript inside Deno to read the video addresses; it runs only when you click Analyse or Download, or play such a link | yt-dlp is started with `--ignore-config`; files go to a temporary folder, then to the folder you chose |

Downloads use `curl.exe` and `tar.exe`, both built into Windows 10 (1803+) and 11; no PowerShell is used.

## Security notes for users

- **Python / ONNX AI (your own models):** a Python script (`.py`) you import runs as a program with your user rights,
  and TorchScript files (`.pt`, `.ckpt`) can contain code. FFmpeg Forge asks for confirmation before importing them.
  `.onnx` and `.safetensors` files contain only data. Pickle files (`.pth`, `.bin`) are loaded by spandrel with a
  restricted unpickler.
- **Visual Enhancer:** FFmpeg Forge only calls your own installation of Visual Enhancer and does not contain any of its files.

## Provenance of the binaries (Windows portable package)

| File | Origin | SHA-256 | Verified |
| --- | --- | --- | --- |
| `FFmpegForge.exe` | this source code, `Source/build.sh` (Roslyn 4.8, deterministic) | see `SHA256SUMS.txt` | rebuilt: byte-identical |
| `ForgeDownloader.exe` | this source code, `Source/downloader` + `Source/build.sh` (Roslyn, deterministic; references FFmpegForge.exe) | see `SHA256SUMS.txt` | rebuilt: byte-identical |
| `bin/forge-engine.exe` (x64) | this source code, `Source/engine` (Rust, no crates), `Source/engine/build_engine.sh x64`: rustc 1.97.0 with the standard library built from its source, mingw-w64 GCC 13 | `ca1f1354e6a4e0dfb3626fd004a6d4213d142ae3f39164d59333403384fd46dc` | rebuilt twice: byte-identical (path prefixes mapped out, PE time stamp 0) |
| `bin/forge-engine.exe` (ARM64 package) | same source, `build_engine.sh arm64`: rustc 1.97.0, llvm-mingw 20261020 (static libunwind) | `1be865d79b1a71b437ad6a604e0d68345dbed7b3c4e9474403c8392cd00335af` | rebuilt twice: byte-identical |
| `ForgeRTX.exe` | `Source/rtxhelper/ForgeRTX.c`, `Source/build-helpers.sh` (MinGW-w64) | see `SHA256SUMS.txt` | rebuilt: byte-identical |
| `ForgeOptiX.exe` | `Source/optixhelper/ForgeOptiX.cpp` + NVIDIA OptiX SDK headers (github.com/NVIDIA/optix-dev) | see `SHA256SUMS.txt` | rebuilt: byte-identical |
| `winky/ForgeWinky.exe` | `Source/winkyhelper/ForgeWinky.cpp`, `Source/build-winky.sh win` (Zig 0.17.1) | see `SHA256SUMS.txt` | rebuilt: byte-identical |
| `winky/WinkyUpscaler2-Detailed_x4_dynamic.onnx` | github.com/zyromay/WinkyUpscaler-2, folder `weights` | `e971b4d5b189054df60dd7ee37850a4f6739a61c091d8418158fdd240eaf86cf` | identical to the hash published by the author |
| `winky/WinkyUpscaler2-Fast_x4_dynamic.onnx` | same | `cb4e1763405fd6eab7cefb734814badb68733643ee656f69d7791e03a8a79479` | identical |
| `steppe/steppe.safetensors` | tensors of `ayvae_2d.safetensors` and `steppe_ayvae_recursive_100M_1step.safetensors`, huggingface.co/TensorForger | `eb9428abeb239cc4bb9907f0a5cd2cebdf071f4ad5b8cbcb75a3ae4aaf96efae` | compared byte for byte with the two files |
| `steppe/steppe_x2.onnx`, `steppe/steppe_x4.onnx` | written by `Source/steppehelper/export_steppe.py`, no weights | `1ff3877d8ed508784b4eed288545953ae53db25f0dd49b38a6ea2b42d5395375`, `26ca953c5abd6ef5307465faa7601cbde947a39651085cd1f53f70d95702699f` | same result as the official code away from the borders |
| `mirnet/MIRNetv2-SR_x2.onnx` | weights of the release v1.0.0 of github.com/swz30/MIRNetv2, converted by `Source/mirnethelper/export_mirnet.py` | `d29686af695a0bef8fe3eb9fc450592d1ae96086a06efe5e85aa76221cff6f0b` | compared with the original network on real pictures |
| `mirnet/MIRNetv2-SR_x3.onnx` | weights of the release v1.0.0 of github.com/swz30/MIRNetv2, converted by `Source/mirnethelper/export_mirnet.py` | `ac6ffd87a0003204796c74db0433a9c7bd0082e785718aa5604e27bb7f13ecf5` | compared with the original network on real pictures |
| `mirnet/MIRNetv2-SR_x4.onnx` | weights of the release v1.0.0 of github.com/swz30/MIRNetv2, converted by `Source/mirnethelper/export_mirnet.py` | `93d77941702fec0699e5f6ffcd38968a54067948c1539950cb101aa4070ee876` | compared with the original network on real pictures |
| `mirnet/MIRNetv2-Denoise.onnx` | weights of the release v1.0.0 of github.com/swz30/MIRNetv2, converted by `Source/mirnethelper/export_mirnet.py` | `3005b8ce2a830fcb92a75374aaf2944d9ef48eface3b74149efc658035fc9f0d` | compared with the original network on real pictures |
| `winky/onnxruntime.dll`, `winky/DirectML.dll` | Microsoft, npm package `onnxruntime-node` 1.24.3 | `4bc168111012971ae1ffef36c1f29c06b026d17e9063bd17f6390359fbe32a84`, `aba1999d6f7af246fc032105a6498722eb4af8a70f04c7441b7608e17deec72f` | files unchanged |
| `winky/msvcp140*.dll`, `winky/vcruntime140*.dll` | Microsoft Visual C++ runtime 14.51, PyPI package `msvc-runtime` | see `SHA256SUMS.txt` | files unchanged, signed by Microsoft |
| `bin/ffmpeg.exe` | FFmpeg 9.1 full build by Gyan Doshi (gyan.dev), GPL v3 | `3ab4a9c404504ebff6662d6a48661db952f88ee7fb7d5949a711cad7a763b2cf` | identical to the official release `GyanD/codexffmpeg` 9.1 `ffmpeg-9.1-full_build.zip` (package SHA-256 `f9a83be8f97b8989a223a15e4af234accd0842bacf7c126af5a3aae759785e48`) |
| `bin/ffprobe.exe` | same release | `ff181a5b52664aae7a9f673c3a718440706b33511e8a3e38064ff4f21f1a7bed` | identical |
| `bin/ffplay.exe` | same release | `35fa7c57b0c9e7fe64991f70dff52c5a273fce47d0fc329e7820362108590700` | identical |
| `dovi_tool.exe` | dovi_tool 2.3.1 by quietvoid (MIT), `dovi_tool-2.3.1-x86_64-pc-windows-msvc.zip` | `b8f4c53f92c97952f5f51cf59e9e609de2642ae8266c9ef8f7b4fb1b404570d9` | identical to the official release |
| `bin/mpv/libmpv-2.dll` (x64) | libmpv, mpv v0.42.0-269-gafd386480 built by zhongfly, GPL v2+, `mpv-dev-x86_64-20261209-git-afd386480c.7z` | `5e3d11ca5ed8dba0ae4b22acfaa1ef313e8be0a09cb51c9d2218b860a88bdd17` | identical to the file of the release package (package SHA-256 `92aa8a4e11e30a6c978186502f36dea99afd60e9ff590b0322ecc47dcf7e2cc8`) |
| `bin/mpv/libmpv-2.dll` (ARM64 package) | same mpv version, `mpv-dev-aarch64-20261209-git-afd386480c.7z` | `bb8bea45e40eb2dbc45c991d2b78a469bced5c2579e55309e4d3ae540e9b1212` | identical to the file of the release package (package SHA-256 `4bd043c78f08d5786d31d4e6f50b307471e28b4d870a28bf5a5130ebc23ccf84`) |
| `bin/ffmpeg.exe`, `ffprobe.exe`, `ffplay.exe` (ARM64 package) | FFmpeg 9.1 for Windows ARM64 by BtbN, GPL, `ffmpeg-n9.1-latest-winarm64-gpl-9.1.zip` of 2026-12-09 | package `8b33e6ae13a23de1bd6c7a1e7bbfa82cc69692dd450aaca97db4e543fb273e8a` | files unchanged |

## Reproducible build

```
# Linux / macOS (needs the .NET SDK 8 and Mono's reference assemblies: sudo apt install dotnet-sdk-8.0 mono-devel)
Source/build.sh                                   # -> ../FFmpegForge.exe and its SHA-256
OPTIX_DEV=/path/to/optix-dev Source/build-helpers.sh   # -> ../ForgeRTX.exe, ../ForgeOptiX.exe

# Windows (needs the .NET SDK 8)
powershell -File Source\build.ps1
```

- Compiler: Roslyn, the official Microsoft C# compiler, from the .NET SDK (version 4.8.0-7.25569.25 for 3.0.1.2), with
  `-deterministic` and `-pathmap`: the same sources and the same compiler version give a byte-identical executable,
  whatever the folder or the date. All options are in `Source/build.rsp`.
- Language C# 5, target .NET Framework 4.5 (runs on the .NET Framework 4.x built into Windows, and on Mono).
- The executable is not obfuscated, packed or modified after compilation. It embeds an application manifest (asInvoker,
  DPI awareness, supported Windows versions) and version information (company, product, copyright).
- The PE "timestamp" of a deterministic build is a hash of the content, not a date: this is normal for Roslyn builds.

## Code signing

The executables are prepared for Authenticode signing (manifest, version resources, no post-processing). Signing needs
a code-signing certificate that belongs to the publisher, so it is done by the publisher, for example:

```
signtool sign /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 /a FFmpegForge.exe ForgeRTX.exe ForgeOptiX.exe
signtool verify /pa /v FFmpegForge.exe
```

Sign only FFmpeg Forge's own files (`FFmpegForge.exe`, `ForgeRTX.exe`, `ForgeOptiX.exe`), never the third-party
binaries (FFmpeg, dovi_tool). Options: an OV/EV certificate from a certificate authority, Microsoft Trusted Signing
(Azure), or SignPath Foundation (free for open-source projects).

## Antivirus false positives

Unsigned programs from new publishers are often flagged by machine-learning or reputation engines. If your copy is
flagged, check that its SHA-256 matches `SHA256SUMS.txt`, and report the false positive to the antivirus vendor with a
link to the source code. Never disable your antivirus to run FFmpeg Forge.

## Reporting a security problem

Please open an issue on the project's repository (without exploit details), or contact the maintainer privately.

## 4.0 additions

- **Hardware load (status bar):** every 1.5 s FFmpeg Forge reads the CPU and RAM load (Windows performance counters) and
  the GPU load / video memory: with an NVIDIA GPU by running `nvidia-smi.exe` (installed with the NVIDIA driver, started
  by its full path), otherwise with the Windows "GPU Engine" counters. Nothing is sent or written anywhere.
- **Watch folders (Tools > Watch folders):** the list is stored in `watchfolders.ini` (Settings folder in portable mode,
  `%APPDATA%\FFmpegForge` otherwise). While FFmpeg Forge is open, each new video or picture in a watched folder starts
  `FFmpegForge.exe --quick <preset> --out <output folder> "<file>"` (the Explorer-menu conversion). The watched folders
  are not scanned recursively and the output folder must differ from the watched folder.
- **Quality check, lossless cut / merge / crop:** they only run FFmpeg / FFprobe locally on the files you choose; the
  merge writes a temporary list file in `%TEMP%` (FFmpeg concat format).

## 4.1 additions

- **Timeline:** the frames shown are decoded by FFmpeg into a temporary folder (`%TEMP%\FFmpegForge-timeline-<id>`,
  deleted when the window closes); "Test the settings on this frame" renders a few frames to `%TEMP%` and deletes them.
- **Loudness (EBU R128 / ATSC A/85):** one extra local FFmpeg pass per file measures the loudness before the conversion.
- **Subtitle tools:** local FFmpeg / FFprobe commands on the files you choose; outputs are written next to them.
- **AviSynth:** FFmpeg Forge does not include or download AviSynth. For each video it writes a small script in
  `%TEMP%\FFmpegForge\avs` (your script with `%SOURCE%` replaced by the file path, or a source line followed by your
  script) and FFmpeg reads it through its avisynth demuxer, which loads the `AviSynth.dll` you installed. The script
  runs with your rights, like any AviSynth script you open: only import scripts you trust. "Get AviSynth+" opens the
  official releases page in your browser, nothing is downloaded by FFmpeg Forge.
- **Interface (5.0):** there is one interface. The size of the window and of its panels is kept in `settings.ini` (`ui_*`), and
  the presets you save in `Settings/presets`. The viewer, the scopes, the timeline and the QC page read your files with
  local FFmpeg commands; nothing is sent anywhere.
- **Forge AutoPilot:** reads a few seconds of the video with local FFmpeg commands (idet, blurdetect, blockdetect,
  signalstats, raw gray frames through a pipe) and a thumbnail in `%TEMP%`; nothing is sent anywhere.
- **Restoration Studio:** FFmpeg filters only; stabilisation writes its motion file and, with AI engines, a lossless
  intermediate in `%TEMP%\FFmpegForge\restore`. Faces / colorization write `forge_restore_*.py` into `models\custom`
  and run it with the Python / ONNX AI engine.
- **AI Model Manager:** two new plain-text installers. `install_rife.bat` downloads rife-ncnn-vulkan 20221029 (GitHub
  release, SHA-256 checked). `install_ai_extras.bat` installs Demucs, Whisper, facexlib / spandrel_extra_arches /
  OpenCV into the AI runtime with uv (versions pinned; Demucs without its dependency pins so the CUDA PyTorch is never
  replaced), and downloads CodeFormer, GFPGAN v1.4 and Real-ESRGAN weights from their GitHub releases (SHA-256 checked)
  and the ECCV16 colorization weights from the authors' storage (no published hash: HTTPS only). facexlib, Demucs and
  Whisper download their own detector / model files on first use. Uninstall deletes files only after you confirm it.
- **Demucs / Whisper:** the audio is converted to a temporary WAV in `%TEMP%`, processed locally, and the results are
  written next to your file.
- **Color Studio:** frames are read through FFmpeg pipes; LUTs (ACES, OpenColorIO, colour match, Hald bake) are written to
  `%TEMP%\FFmpegForge\luts`. OpenColorIO runs in its own Python environment (`Tools\venv`) only to bake LUTs.
- **HDR10+ / Dolby Vision tools:** dovi_tool (bundled) and hdr10plus_tool work on a temporary copy of the HEVC stream in
  `%TEMP%\FFmpegForge\hdrtools`; the result is a new MKV next to the video, the original is never changed.
- **Audio Lab:** the AI pass writes temporary WAV files in `%TEMP%\FFmpegForge\audiolab`, deleted after the export.
  New plain-text installers: `install_tools.bat` (OpenColorIO 2.4.2 with uv; hdr10plus_tool 1.7.0, DeepFilterNet 0.5.6
  and three RNNoise models, all SHA-256 checked) and `install_audiosr.bat` (AudioSR 0.0.7 in its own Python 3.10
  environment with PyTorch 2.5.1 CUDA). `install_ai_extras.bat` adds `wpe` (nara_wpe) and `clap` (transformers; the
  CLAP model downloads from Hugging Face on first use).
- **Forge Toolbox:** analyses and exports run FFmpeg / ffprobe; temporary files go to `%TEMP%\FFmpegForge\toolbox`,
  `vision`, `compare`, `multitrack`, `resume`, `node`, `distributed` and are cleaned automatically (Toolbox > Smart cache management).
  New plain-text installer steps: `install_ai_extras.bat vision` (OpenCV contrib 4.10.0.84, transformers 4.46.3, Robust Video
  Matting weights, SHA-256 checked), `install_tools.bat media` (pymediainfo 7.0.1, OpenImageIO 3.2.3.0, rawpy 0.28.0 with uv)
  and `install_tools.bat exiftool` (official exiftool.org package, checked against the SHA-256 published by exiftool.org).
  MKVToolNix is never downloaded: FFmpeg Forge uses your own installation.
- **Process engine in Rust (4.2):** `bin/forge-engine.exe` runs the tools of the conversions and of the processing engines for
  FFmpegForge.exe (FFmpeg, the Python AI and audio engines, Demucs, Whisper...) and the yt-dlp / FFmpeg steps of Download a video.
  It opens no network connection, writes no file except what the tool writes, and reads the tool's command line from a
  temporary file in `%TEMP%\FFmpegForge\engine` (deleted after the run). On Windows it puts the tool in a job object, so the
  tool and every process it starts stop on cancel or when FFmpeg Forge closes. It is an ordinary console program, not
  packed and not obfuscated; if it is missing or blocked, FFmpeg Forge uses its built-in C# runner (`FORGE_ENGINE=csharp`
  forces that runner).
- **4.2 AI models (AI Models):** installed by FFmpegForge.exe itself (ModelInstall.cs: HTTPS download, SHA-256 check, the AI
  runtime's own uv for the Python packages, every message shown in the installation window); the same steps are in
  install_ai_extras.bat for manual use. Components: `srmodels` (SwinIR from its official GitHub release; HAT and DAT from
  Hugging Face mirrors of the authors' Google Drive files), `vsr` (BasicVSR++ / RealBasicVSR from download.openmmlab.com),
  `film`, `lama`, `deblur` (Restormer, official GitHub release), `gmfss` (PyPI wheel `vsgmfss_fortuna` 1.0.0 installed with `--require-hashes`), `birefnet`, `sam2`, `propainter`
  (source code pinned to a commit, weights from the official releases; SAM 2.1 from Meta's own Hugging Face repository).
  Every weight file is checked against its SHA-256 before use (OpenMMLab files: the SHA-256 prefix in their name). The
  network code of BasicVSR++ / RealBasicVSR (`forge_vsr_arch.py`, ported from MMagic, Apache-2.0) and the pure PyTorch
  "softsplat" of GMFSS (`forge_interp.py`, replacing a CUDA kernel compiled at run time) are part of FFmpeg Forge's source.
  BiRefNet, SAM 2 and ProPainter run from their own source folders in the AI runtime; nothing is loaded from the network at
  run time except the Depth Anything V2 models (Hugging Face, first use).
- **Download a video (4.2):** the Download window (or `install_tools.bat ytdlp`) downloads the latest official yt-dlp (`yt-dlp.exe`, or `yt-dlp_arm64.exe`
  on Windows on ARM) and Deno releases from github.com, checks them against `SHA2-256SUMS` and the `.sha256sum` file of the
  same release (a file that does not match is deleted), and puts them in `Tools\yt-dlp`. In the window this runs inside
  FFmpegForge.exe (HTTPS with TLS 1.2 / 1.3, no console, no PowerShell); every step and error is shown in its log. yt-dlp is a separate program started by FFmpeg Forge (no code of it is
  loaded into FFmpegForge.exe); the download goes to `%TEMP%\FFmpegForge-download-*`, deleted after the copy or conversion.
- **REST API / LAN encoding server:** off by default. Plain `TcpListener`, no administrator rights, no URL reservation, no
  firewall rule created by FFmpeg Forge (Windows asks you the first time the LAN server listens). Every request needs the
  random access key (`X-Forge-Key`, compared in constant time; "New key" revokes the old one). The control API answers
  `127.0.0.1` only unless you allow the network. The encoding node accepts only a whitelist of encoder settings (codec,
  quality, preset, pixel format, height) and builds the FFmpeg command itself; uploaded segments stay in its temporary folder.
- **Pipeline Studio:** pipelines are JSON files (.forgepipe). Python and VapourSynth nodes contain code: before it runs the
  first time, FFmpeg Forge shows it and asks you to allow it (remembered by its SHA-256; the CLI needs `--trust`).
  Pipelines are downloaded over HTTPS only, from the address you type. Intermediates are written to
  `%TEMP%\FFmpegForge\pipeline-cache` (Clear cache, or Toolbox > Smart cache management).
- **Plugins:** a plugin is a folder with a plain-text `plugin.ini`. Filter plugins only describe FFmpeg filters. A tool plugin
  can start a program only from its own folder (or FFmpeg / ffprobe), after you allow it; the approval is tied to the
  program's SHA-256 and asked again if the file changes. No DLL or script is ever loaded into FFmpeg Forge.
- **Presets:** plain-text key = value lists; only output / encoding settings are applied (never paths, servers, keys or plugin
  approvals). Online catalogues are downloaded over HTTPS only, from the address you type.
- **Forge CLI:** `forge.cmd` starts `FFmpegForge.exe --cli` (same program, attached to your console).
- **Autosave:** `autosave.forgeproj` and `session.lock` in the settings folder (queue paths and settings only).
- **32K pictures:** FFmpeg renders the picture at 16K into a pipe (no temporary file); FFmpeg Forge enlarges it and
  writes the PNG itself (standard zlib / CRC-32 / Adler-32, no external library), next to the original.
- **Explorer menu:** the same per-user registry keys as before (HKCU\Software\Classes), rewritten once for the new
  entries (menu version 4.1-r6); "Uninstall" still removes all of them.

## 5.0

- **Render Manager:** each render is a child process of FFmpeg Forge (`FFmpegForge.exe --cli task <file>`), started without a
  shell and stopped with the program. The queue is a JSON file in `Settings` (`render-queue.json`).
- **Renders shared on the network:** off by default. It uses the encoding node of 4.1 (port 48791, key required). A node accepts
  only a fixed list of render types, reads their values again with its own parsers, chooses its own file paths, and never runs a
  command line received from the network. The traffic is not encrypted: use it on a network you trust.
- **GPU Engine 2.0:** `install_gpu_engine.bat` installs DirectML, OpenVINO or TensorRT packages from PyPI into the AI runtime, only
  when you click Install.
- **Projects:** a `.forgeproject` is JSON (file paths, times, effect names and amounts). Effects are looked up by name in a fixed
  list: a project cannot contain an FFmpeg command.
- **AI engines:** their downloads (uv cache) and their Python are shared in `AI-Shared`. The caches left in the engine folders by
  earlier versions are moved there. "Store identical files once" replaces a file with a hard link only when its size and its
  SHA-256 are the same, and only in the Python environments made by FFmpeg Forge.
- **Start:** the answers of `ffmpeg.exe` to `-version`, `-encoders` and `-filters` are kept in `Settings/ffmpeg-*.cache` until
  `ffmpeg.exe` changes. `Settings/startup` holds the .NET start-up profile (names of the methods to compile first, no user data).
- **Explorer menu:** same per-user registry keys, rewritten once for the new entries (5.0). There is no "Uninstall" entry any
  more: untick the option on the OUTPUT page.

## 5.1

- **WinkyUpscaler 2:** `winky\ForgeWinky.exe` reads raw frames from FFmpeg on its standard input and writes raw frames on its
  standard output. It opens only the files of its folder and `Settings/winky-gpu.txt` (names and driver versions of the graphics
  cards that passed the check). It makes no network connection.
- **Steppe 2.1 and MIRNet-v2:** the same `ForgeWinky.exe` with the files of the `steppe` and `mirnet` folders.
- **LTX 2.5 CQ Enhancer:** runs `forge_ltx_cq.py` in the WanGP environment. The LoRA comes from huggingface.co/CQdesign at the first use and is
  used only if its SHA-256 is `bc092447...b730` (videos) or `c62abb5e...ee96` (pictures), see `src/CqEnhancer.cs`. Temporary files stay in
  the `cq-temp` folder of WanGP and are deleted after each conversion.
- **ONNX Runtime:** the version is 1.24.3 on purpose (1.23.2 on macOS). Newer official builds contain a module that sends usage data
  to Microsoft over the network. The Windows builds can also write usage events for Windows itself (ETW): ForgeWinky turns them off.
- The libraries are loaded from the `winky` folder, by full path.

## 2027.0

- **OpenModelDB:** the catalogue is inside the program (`Source/openmodeldb/openmodeldb.json`), so browsing it uses no network. A
  model is downloaded only when you choose it, and kept only if its size and SHA-256 are those of the catalogue. No password or
  account is used. "Download in the browser" opens the page of the model, then looks in your Downloads folder for a file with the
  expected size and SHA-256; nothing else there is changed.
- **Stem Studio:** the models are checked the same way. The temporary sound files are deleted when the window closes.
- **Model files** (`.pth`, `.ckpt`) are read by a restricted loader that accepts numbers and names, not programs.
