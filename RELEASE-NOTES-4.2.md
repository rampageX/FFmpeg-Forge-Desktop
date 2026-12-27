# FFmpeg Forge 4.2

Universal video, audio and image converter for Windows, built on FFmpeg. Free software under the GNU GPL v3.

Two portable packages, nothing to install: extract the whole archive with WinRAR or a recent 7-Zip, then run
`FFmpegForge.exe`.

| Package | For | FFmpeg |
| --- | --- | --- |
| `FFmpegForge-4.2-Portable-Windows-x64.rar` | Windows 10 / 11, 64-bit Intel and AMD processors | 9.1 full build (gyan.dev) |
| `FFmpegForge-4.2-Portable-Windows-ARM64.rar` | Windows 11 on ARM (Snapdragon X and others) | 9.1 for ARM64 (BtbN) |
| `FFmpegForge-4.2-Portable-macOS-AppleSilicon.zip` | Macs with Apple Silicon, macOS 14 or newer (experimental) | from Homebrew (not included) |

## What's new

### Process engine in Rust

- `bin\forge-engine.exe` is a new process engine written in Rust. Its source is in `Source\engine`.
- It runs:
  - FFmpeg for the conversions;
  - the Python AI and audio engines (SeedVR2, Demucs, Whisper and others);
  - the yt-dlp and FFmpeg steps of Download a video.
- It reads the progress of each tool and keeps its error messages. Command lines reach the tools exactly as before: any length, any character.
- On Windows each tool runs inside a job object. Cancelling, or closing FFmpeg Forge (even after a crash), stops the tool and every process it started, so no FFmpeg is left running in the background.
- It uses no library besides the Rust standard library. Rebuilds are byte-identical: see `Source\engine\build_engine.sh`.
- If the engine is missing or blocked, FFmpeg Forge falls back to its built-in C# runner, so nothing stops working. Setting `FORGE_ENGINE=csharp` forces the C# runner.
- The startup log shows which engine is in use.
- The interface itself does not change.

### Forge Smart Encode

Smart Encode (VIDEO SETTINGS) finds the encoder settings for a quality or size target before the export.

- **How it works:** representative samples of the video (2 s each, spread over the whole video, made with your filters, size and frame rate) are encoded losslessly, then encoded again at several quality values and scored with VMAF (libvmaf, Netflix model) against the lossless copy. A search over the quality value converges in 3 to 6 tests per codec.
- **Targets:** a VMAF score (the smallest file that still reaches it), a file size (the best picture that fits, audio counted), or best quality / size (VMAF 95).
- **Codecs:** H.264 (x264), HEVC 10-bit (x265), AV1 10-bit (SVT-AV1), VVC (VVenC, when the FFmpeg build has it), and NVIDIA NVENC H.264 / HEVC / AV1 when the GPU is present. Only the chosen codec is tuned, or every codec the container accepts with "Try other codecs".
- **Log:** every measured point, the chosen setting, and after the export the real video size against the estimate.
- **Limits:** not used with SeedVR2, LTX 2.5, LoRAs, AI Upscale, image sequences, stream copy or SDR to HDR, which write the final file themselves; the Quality setting is used there.

### Forge Encoding Lab

A laboratory for your own video (left bar > Encoding Lab, or the Tools menu). Everything is measured on the video, nothing is simulated.

| Feature | What it shows |
| --- | --- |
| Codec comparison | Estimated size and score of each codec at the target; the best one in green |
| Optimal quality value | CRF / CQ / QP search per codec |
| Rate / quality curves | Every measured point, with the target line |
| CPU / GPU comparison | Encoding speed measured on the samples, size, score |
| Grain analysis | Noise sigma of the samples and the noisiest part, with the AV1 film-grain option for grainy sources |
| Quality across the video | Score of each sample (different parts of the video) and the frame-by-frame curve |
| Compression defect map | Weakest frame of each codec: encoded picture and heat map of the difference |
| HTML report | Tables, charts and defect maps in one file |

"Use the best in the conversion" selects that codec and the same Smart Encode target in the main window.

### Forge AutoPilot 2.0

Treatment per scene (left bar > AutoPilot, or the Tools menu).

- **Analysis:** the video is cut into its scenes (FFmpeg scdet, scenes of 1 s or more). Each scene is measured: noise (Immerkaer sigma on grey frames, so camera motion is not counted), blur (blurdetect) and compression (blockdetect).
- **Treatments:** high noise gets the AI Denoiser (if installed) or FFmpeg denoise; a blurry picture gets SeedVR2 restoration at the same size (if installed) or FFmpeg sharpen; compression artefacts get FFmpeg deblock; a clean picture gets no filter. Every treatment can be changed in the window, which shows the scene timeline, the plan and the measures of each scene.
- **Assembly:** the AI scenes are processed one by one and laid over their own frames; the whole video is rebuilt frame-exactly in one lossless pass with the FFmpeg treatments switched on scene by scene. Smart Encode then picks the codec and quality, and the final MKV / MP4 is written with the audio.
- **Disk space:** the temporary lossless copy needs free space in the temp folder; the amount is shown before the start and checked before the processing.

### LoRAs for videos

A new LoRAs section in VIDEO SETTINGS (and IMAGE SETTINGS for pictures) applies LoRA files made for Lightricks' LTX-2 video model while the video is encoded. Video enhancer and restoration LoRAs are typical examples.

- **How it works:** tick "Apply LoRAs during the encode", add one or more `.safetensors` LoRA files (button or drag and drop) and set each one's weight. The source video guides an LTX-2 video-to-video generation run by WanGP, the same WanGP install as LTX 2.5 Upscale, with the LoRAs loaded at their weights. Long videos are processed in overlapping windows. FFmpeg Forge then encodes the result with your format, codec, audio, trim, Denoiser and filters; the audio comes from the source and the frame count and sync are kept.
- **Checks before the encode:** each LoRA's file header is read first. A file that is not a LoRA, or a LoRA for another model (Wan, Flux, HunyuanVideo, Stable Diffusion / SDXL, Qwen-Image), is refused with the reason instead of failing during the encode.

| Setting | Choices |
| --- | --- |
| Base model | Auto (read from the LoRA file name: `ltx2.5-...`, `ltx-2.3-...`, `ltx-2-19b-...`; LTX-2.5 22B Distilled otherwise), LTX-2.5 22B, LTX-2.3 22B, LTX-2 19B (distilled) |
| Prompt | The LoRA's trigger words, if any; empty means a neutral prompt |
| Source video strength | 1 = closest to the source (enhancement LoRAs); lower values give the LoRA more freedom |
| Output size | x1, x1.5, x2 (generation up to about 2 megapixels, or 4K with tiled passes) |
| Passes | 1 pass at full resolution (most faithful), 2 passes (half resolution + refine), or 2 passes with tiled refine (up to 4K) |
| Window | 481, 241 or 121 frames per window (smaller windows need less VRAM) |
| Memory profile, attention, seed | As for LTX 2.5 Upscale |

- **Requirements:** NVIDIA GPU with CUDA; 16 GB VRAM and 32 GB RAM or more recommended. The LTX-2 model files (tens of GB) download on the first conversion. Processing is slow: minutes for a few seconds of video.
- **Licences:** LTX-2 models are under the LTX-2 Community License (Lightricks); WanGP under the WanGP Community License. LoRA files are not included, and each LoRA keeps its own licence.

### Restoration Studio 2.0

Each video is measured before it is restored, and the results are written in the conversion log.

| Treatment | What it does |
| --- | --- |
| Smart deinterlacing | Measures the fields (FFmpeg idet on three samples): progressive, interlaced TFF / BFF, telecine or mixed. A progressive video flagged as interlaced is no longer deinterlaced, and mixed videos only get their interlaced frames deinterlaced. |
| Auto IVTC | Telecine (3:2 pull-down) sources get back their film frames at 23.976 fps, through field matching and decimation. |
| Frame repair | Spots, as before, plus whole damaged frames, which are rebuilt from the frames before and after. |
| Temporal deflicker | Brightness flicker smoothed over a longer window. |
| Chroma shift repair | Measures the shift of the colour planes against the picture (edge alignment, up to 6 px) and undoes it. |
| Film gate stabilization | Removes the weave of scanned film while keeping pans and camera moves. |
| Grain reconstruction | Measures the grain of the source and rebuilds it after the clean-up. |
| Duplicate frame repair | Rebuilds isolated repeated frames by motion interpolation; the frame count and sync are kept. |
| AI deblur | Restormer motion deblurring (MIT), tiled; installed from AI Models. |
| Temporal consistency | Blends the AI results along the optical flow where the picture did not change, so there is less flicker. |
| Scene adaptive restoration | Gives each scene its own exposure and saturation correction, and a stronger denoise in dark scenes. |
| Face tracking restoration | Follows each face from frame to frame, steadies its alignment and blends its restored picture over time. |

### New AI models (step 1)

All of these models are installed from AI Models.

- **Installation:** each model is installed by FFmpeg Forge itself, in a window that shows every step, the download progress and the exact error. Files come from each model's official release or source and are checked against their SHA-256. None of them is included in the package.
- **Requirements:** they need the AI runtime, and a graphics card with CUDA is strongly recommended.

| Model | What it does | Where | Licence |
| --- | --- | --- | --- |
| HAT | Upscaling x4 of pictures and video frames | Python / ONNX AI model list | Apache-2.0 |
| DAT | Super-resolution x4 | Python / ONNX AI model list | Apache-2.0 |
| SwinIR | Real-world upscaling x4, colour denoising x1 | Python / ONNX AI model list | Apache-2.0 |
| BasicVSR++ | Temporal video restoration: upscale x4, and compressed-video restoration x1 | Python / ONNX AI model list | Apache-2.0 |
| RealBasicVSR | Restoration and upscale x4 of degraded videos | Python / ONNX AI model list | Apache-2.0 |
| FILM | Frame interpolation x2, large motion | Restoration > Interpolation | Apache-2.0 |
| GMFSS Fortuna | Frame interpolation x2, anime and cartoons | Restoration > Interpolation | MIT |
| SAM 2 | Segmentation and tracking of an object chosen with a box | Toolbox > Object | Apache-2.0 |
| ProPainter | Removal of an object from a video | Toolbox > Object | S-Lab 1.0, non-commercial |
| LaMa | Removal of an object from a picture | Toolbox > Object | Apache-2.0 |
| BiRefNet | Background removal of any subject | Toolbox > Remove the background | MIT |
| Depth Anything V2 | Depth maps: Small, and now Base / Large | Toolbox > Depth maps | Small Apache-2.0, Base / Large CC-BY-NC-4.0 |

- **BasicVSR++ and RealBasicVSR:** the video is processed in overlapping clips, and big frames are tiled.
  - Their network code is ported from OpenMMLab MMagic (Apache-2.0) without its compiled dependencies, so the official OpenMMLab weights load as they are.
- **GMFSS:** runs without its CUDA-only "softsplat" kernel, thanks to an equivalent pure PyTorch version.
- **Interpolation:** scene cuts are never interpolated.
- **Still to come:** VRT, RVRT and SUPIR, in a next step.

### Model licences: what you may do with the results

FFmpeg Forge now tells you, for every AI model, whether its results can be used commercially.

- **AI Model Manager:** each model has a badge: *Free - commercial use OK*, *Non-commercial only*, *Free - with conditions* or *Check its licence*. The **Model licences...** button (also in Tools > Model licences) lists every model with its licence and what it allows.
- **Non-commercial models:** CodeFormer (faces), ProPainter (object removal in videos) and Depth Anything V2 Base / Large. A warning is shown before they are installed, and once per session before a conversion or a tool uses them. Free alternatives are named: GFPGAN v1.4 for faces, LaMa for pictures, Depth Anything V2 Small.
- **With conditions:** the LTX-2 / LTX 2.5 models used by LTX 2.5 Upscale and the LoRAs are free, also commercially, below US$10 million annual revenue (LTX-2 Community License). WanGP's results may be sold with a credit. The AI Denoiser models by Philip Hofmann are CC BY 4.0 (credit the author).
- **Every other model is free**, also for commercial work: SeedVR2, SCUNet, GFPGAN, Real-ESRGAN, HAT, DAT, SwinIR, RIFE, FILM, Whisper, Demucs, Restormer, SAM 2, LaMa, BiRefNet and the others.
- **Activity log:** each conversion lists the models it uses with their licence.

This is information about the licences published by each author, not legal advice.

### FFmpeg 9.1

- The x64 package moves from FFmpeg 9.0.2 to 9.1, the gyan.dev full build of 2026-11-20.
- Every library of 9.0.2 is still included. New ones: OpenColorIO, LCEVC decoding, ASTC and VapourSynth input.

### Download a video (Tools > Download a video)

- Paste a YouTube link, or a link from another site that yt-dlp supports, then click Analyse and Download.
- The source is always taken at the best quality the site offers. You can also pick a specific format: resolution, frame rate, codec, HDR.
- **Original codec:** an exact copy of what the site sends, with no re-encoding and no loss at all.
- **Resolution:** Original, a preset (360p to 16K, vertical sizes included) or any width x height.
  - FFmpeg Forge sets no upper limit. The only limits are those of the codecs themselves, and they are shown before you start.
  - The video always comes out at exactly the size chosen, and this is checked after the encoding.
  - When the shape of the source differs from the size chosen: black bars (no distortion), fill and crop the edges, or stretch.
  - Scalers: Lanczos, Spline, Bicubic or Nearest.
- **Video codecs:** H.264, H.265 8 / 10-bit, AV1 (SVT-AV1), VP9, ProRes 422 HQ, ProRes 4444 XQ, DNxHR HQX, FFV1, and the NVIDIA NVENC, Intel Quick Sync and AMD AMF encoders.
- **Odd sizes:** H.264, H.265, VP9 and FFV1 store any width and height (in 4:4:4), and so does ProRes 4444 XQ. The other codecs need an even size and say so before you start.
- **Quality:** Lossless, visually lossless, high or standard. The H.264, H.265 and VP9 lossless modes and FFV1 keep every decoded frame bit for bit.
- **HDR:** kept with the 10-bit codecs (PQ or HLG), otherwise tone-mapped to SDR.
- **Audio:**
  - original (exact copy, converted only when the container cannot hold it), AAC 320 kb/s, Opus 256 kb/s, FLAC, PCM 24-bit, or none;
  - containers: MKV, MP4, MOV or WebM.
- **Conversion list:** one option adds the downloaded file to the conversion list, for example to send it to the AI upscalers.
- **yt-dlp (Unlicense) and Deno (MIT)** are installed once, inside the window, with a progress bar:
  - they come from their official GitHub releases and are checked against the SHA-256 published with each release;
  - on Windows on ARM the native ARM64 builds are used;
  - if the installation fails, the reason is shown in the window.
- Download only videos you own or have the right to download. The terms of YouTube and of other sites may forbid downloading.
- **ForgeDownloader.exe:** the same window as its own program, with its own icon, for those who prefer to start it without the main window. It sits next to `FFmpegForge.exe` and uses the same FFmpeg, engine, settings and yt-dlp. `ForgeDownloader.exe <link>` opens it with that link, and `FFmpegForge.exe --download` does the same. The option in the Tools menu is unchanged.

### Forge Player (Tools > Forge Player)

- Video and audio player based on libmpv.
- **Video:**
  - decoded on the graphics card, and rendered by gpu-next on Direct3D 11;
  - HDR shown on HDR displays or tone-mapped;
  - transparent videos (alpha channel) are shown over a checkerboard;
  - choice of the graphics card.
- **Audio:** WASAPI, with automatic device list, exclusive mode and bitstreaming (passthrough).
- **Audio effects:** 12, 16 or 32-band equalizer with presets, compressor, and pitch shift that keeps the tempo. "Export to WAV with these effects" writes the processed sound to a WAV file.
- **Online TV and web radio:** the iptv-org channel lists and the radio-browser.info station directory.
- **Playlists:** M3U, M3U8, PLS, ASX and XSPF; any stream URL (HLS, DASH, RTSP, RTMP, SRT...); YouTube and other site links, once yt-dlp is installed.

### Record an audio input (Tools)

- Microphone, line in, USB interfaces or Stereo Mix, recorded to WAV.
- Formats: 16-bit, 24-bit or 32-bit float, from 44.1 to 192 kHz.
- RF64 above 4 GB, with a level and loudness meter.

### Windows ARM64 package

- `FFmpegForge.exe` runs natively on ARM, with FFmpeg 9.1, libmpv and forge-engine all built for ARM64.
- The NVIDIA engines are only in the x64 package: RTX Video, OptiX and the CUDA AI engines.

### macOS edition for Apple Silicon (experimental)

- `FFmpegForge-4.2-Portable-macOS-AppleSilicon.zip`: the same `FFmpegForge.exe` and `ForgeDownloader.exe`, with `FFmpeg Forge.app`, `Forge Downloader.app` and a launcher (`FFmpegForge.command`) for Macs with Apple Silicon, macOS 14 or newer. Intel Macs are not supported.
- It runs with Mono 6.14 (native Apple Silicon) and XQuartz, and uses the native FFmpeg from Homebrew. `./FFmpegForge.command --install-deps` installs them once with Homebrew.
- Download a video installs the macOS builds of yt-dlp and Deno, checked against their published SHA-256.
- Not available on macOS: the NVIDIA, CUDA and Python AI engines, WanGP (LTX 2.5, LoRAs), RIFE, QTGMC, Forge Player, audio recording and the Explorer menu. See `README-MACOS.txt`.

### Fixes and other changes

- **Logo:** the FFmpeg Forge logo now shows on the taskbar, in Alt+Tab and on every window, sharp at every display scaling.
- **Downloads:** a custom resolution in Download a video now produces exactly that size. Before, a 3840x2160 source asked for 4096x2160 stayed at 3840x2160.
- **yt-dlp installation:** the console installer stopped at once on some PCs. yt-dlp and Deno are now installed by FFmpeg Forge itself, with a visible error message if something goes wrong.
- **Pinned shortcut:** if a pinned shortcut still shows the old icon, unpin FFmpeg Forge and pin it again.

## Requirements

- **x64 package:** Windows 10 (1809 or later) or Windows 11, 64-bit, with .NET Framework 4.5 or later (included in Windows 10 and 11).
- **ARM64 package:** Windows 11 on ARM, with .NET Framework 4.8.1 (part of Windows 11).
- **Optional engines:** some need an NVIDIA graphics card (RTX Video, OptiX, the CUDA AI engines).
- **Not provided:** a 32-bit (x86) package. Neither FFmpeg nor libmpv is published for 32-bit Windows by the projects whose builds FFmpeg Forge uses.

## Security and verification

- Every file of each package is listed with its SHA-256 in `SHA256SUMS.txt`.
- `SECURITY.md` gives the origin of every binary. It also lists every network address FFmpeg Forge may contact, and when.
- `FFmpegForge.exe`, `ForgeDownloader.exe` and `forge-engine.exe` are built from the source in `Source`, without packing or obfuscation. Rebuilding them gives byte-identical files.
- Third-party components and their licences are listed in `THIRD-PARTY-NOTICES.txt`.

## Licence

FFmpeg Forge is free software under the GNU General Public License v3 (`LICENSE-GPL-3.0.txt`). The complete
source code is in the `Source` folder.
