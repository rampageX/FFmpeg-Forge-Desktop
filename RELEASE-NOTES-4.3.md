# FFmpeg Forge 4.3

Universal video, audio and image converter for Windows, built on FFmpeg. Free software under the GNU GPL v3.

Portable package, nothing to install: extract the whole archive with WinRAR or a recent 7-Zip, then run `FFmpegForge.exe`.

| Package | For | FFmpeg |
| --- | --- | --- |
| `FFmpegForge-4.3-Portable-Windows-x64.rar` | Windows 10 / 11, 64-bit Intel and AMD processors | 9.1 full build (gyan.dev) |

Everything of 4.2 is kept (see `RELEASE-NOTES-4.2.md`).

## What's new

### Forge HQ engine: CRF 0, GPU upscaling and sharpening for every conversion

- **Where:** VIDEO SETTINGS > **Encoding engine** > *Forge HQ (CRF 0, GPU upscale)*. *Standard* stays the default, so existing settings and presets give the same files as before.
- **Best quality of every codec:**

| Codec | Forge HQ |
| --- | --- |
| H.264 (x264) | CRF 0 (lossless, High 4:4:4 Predictive profile), medium preset in 8-bit (same picture as slow, about twice as fast) |
| H.265 (x265) | CRF 0 |
| AV1 (SVT-AV1) | CRF 1 (its minimum), 10-bit, preset 5 or lower, `tune=0` |
| VP9 / VP8 | CRF 0 in 10-bit / CRF 4 |
| NVIDIA NVENC | CQ 1 (CQ 0 means "automatic"), p7, tune hq |
| Intel Quick Sync / AMD AMF | global quality 1 / QP 1 |
| VVC (VVenC) | QP 0 |
| MPEG-4, MPEG-2, MJPEG / Theora | q 1 / q 10 |
| ProRes, DNxHR, FFV1, XDCAM | unchanged (fixed quality) |

- **NVIDIA graphics cards (CUDA, no Vulkan):** video enlargements are resized on the GPU with FFmpeg's `scale_cuda` (Lanczos kernel), then sharpened with contrast adaptive sharpening. Tested once with a tiny render; `FORGE_HQ_CUDA=0` turns it off.
- **FSR 1 for the other graphics cards (AMD / Intel):** AMD FidelityFX Super Resolution 1 (EASU edge-directed upscaling + RCAS sharpening, RCAS 0.75, 0.85 from 4K) on the graphics card through libplacebo / Vulkan, the same FSR 1 as the Scale section. It works on any recent NVIDIA, AMD or Intel GPU; a tiny test render decides once whether it can run, otherwise the Lanczos path below is used. `FORGE_HQ_FSR=0` turns it off. The exact size, black bars or crop are applied after it.
- **Other resizes, or no Vulkan GPU:** Lanczos with accurate rounding and full chroma interpolation, then FFmpeg's contrast adaptive sharpening (`cas`, strength 0.35 at the same size, 0.5 for a small enlargement, 0.6 from ×1.5; unsharp mask if the FFmpeg build has no `cas`). Pictures converted with Forge HQ get the same and their best format quality.
- **Not used with Forge HQ:** Quality, Bitrate and Smart Encode (the encode is already at the best quality).
- **Caveats:** files are very large (H.264 CRF 0 at 1080p: about 110 Mbit/s on the test video) and the encode is slower. H.264 at CRF 0 is lossless: some TVs, phones and web browsers cannot play it; H.265 or AV1 are safer for them.
- **Forge 4KHQ (fine 4K sharpness):** a second engine built on Forge HQ, in VIDEO SETTINGS > Encoding engine, as a Forge Downloader quality and as an Explorer menu model (command line `--engine 4khq`):
  - no denoise: the grain and texture of the source are kept;
  - before the resize: a light 5×5 luma unsharp mask at the source scale (`unsharp=5:5:0.5`), so the real detail is sharpened rather than the interpolation;
  - after the resize: CAS 0.6 after an enlargement, 0.4 at the same size (FSR 1: RCAS 0.9);
  - same CRF 0 encoding as Forge HQ. Choose 3840 × 2160 for a UHD file. It makes the picture crisper; it cannot add detail that the source does not have. Strong sharpening after a large upscale was tried and rejected: on low-quality sources it turned noise and compression blocks into ripples.
- **Forge Downloader:** new quality *Forge HQ — CRF 0, upscaling + sharpening*, now the default, with the same values, the same GPU enlargements (if they fail on the graphics card, the file is converted again with Lanczos + sharpening) and the same sharpening otherwise. Lossless, Visually lossless, High and Standard are still available. ProRes, DNxHR and FFV1 are kept untouched.
- **Explorer menu:** new upscaling model **Forge HQ Upscale** (right-click > FFmpeg Forge > codec or picture format > size > model) for videos, pictures and photos. It uses the same GPU upscaling + sharpening and encodes at CRF 0; without a GPU encoder it uses the CPU encoder of the codec (HEIC still needs a GPU HEVC encoder). Also offered in Watch folders.
- **Forge AutoPilot 2.0:** **Engine** choice, Forge HQ by default: the chosen codec (HEVC 10-bit in automatic) at its best quality, without the Smart Encode search (sharpening stays the per-scene choice of AutoPilot). The classic Forge AutoPilot selects Forge HQ when it sets up the encode.
- **Command line:** `forge.cmd convert video.mkv --format mp4 --engine hq [--size 1920x1080] [--show-command]`.

### Forge VHS SECAM 4K: restoration of SECAM VHS tapes to 4K

- **Where:** Tools > *Forge VHS SECAM 4K (AI restoration of SECAM tapes)* for the files of the list (H.265 10-bit MP4, ProRes 422 HQ MOV or FFV1 MKV; pictures as 16-bit PNG), and the Explorer right-click menu: model *VHS SECAM 4K* after the codec and the size, for videos and pictures.
- **Steps:**
  1. field scan, then deinterlacing to 50 frames per second: QTGMC when installed, otherwise bwdif;
  2. SECAM / VHS repair: head-switching noise at the bottom, dropouts (temporal spot removal), deflicker, SECAM "fire" (horizontal colour sparkles, chroma-only median), chroma noise (chroma-only denoise), measured chroma delay, faded colours (grey-world balance + levels), 720 × 576 4:3 to square pixels (768 × 576);
  3. AI denoise with SCUNet (the AI Denoiser, install it from AI Models); without it, a classic hqdn3d denoise;
  4. Forge 4KHQ: CRF 0, GPU upscaling (NVIDIA CUDA / FSR 1, else Lanczos) and fine sharpening into the 4K frame (4:3 pictures become 2880 × 2160 inside 3840 × 2160 with black bars).
- Automatic fallbacks when a step fails on a PC: QTGMC → bwdif, a simpler SECAM repair chain (and, as a last resort, without the sound), classic denoise instead of SCUNet, CPU scaling instead of the GPU upscale (CUDA / FSR 1) for the final 4K encode.
- The Quick Convert window (Explorer menu) writes every failure, with the full message, to `Settings\quick-convert-errors.log`.
- The intermediate steps are lossless and removed after the conversion. It is a chain of existing tools and AI models (QTGMC, SCUNet), not a newly trained network: it cleans and sharpens what the tape recorded, it cannot recreate missing detail.

### NomosUni DAT ×4 in the Explorer menu

- Model *NomosUni DAT x4* for videos and pictures (after the codec and the size): 4xNomosUniDAT_otf (DAT transformer by Phhofm, CC BY 4.0 — credit the author when you publish), run by spandrel in the AI Denoiser's Python environment at its real ×4 scale, then fitted into the frame by the Forge HQ engine (CRF 0).
- Videos: deinterlacing when needed (QTGMC or bwdif, same frame rate), then one pass decoder → AI ×4 → final encoder with the sound of the source: no temporary file of the upscaled frames. Large sources enter the model reduced so that ×4 gives at most 1.5 times the frame (same final picture, far less GPU work).
- Requirements: AI Denoiser installed (AI Models) with model support (spandrel), and `4xNomosUniDAT_otf.pth` in `AI-Denoiser\models` or `models\`. The window says what is missing.
- `forge_ai_denoise.py` has a new `-upscale N` mode (keeps the model's scale; tiles are blended at the output scale).
- The AI Denoiser's helper scripts are rewritten automatically when they are missing from its folder (they were required before the AI Denoiser counted as installed, so the AI denoise step of Forge VHS SECAM 4K could be skipped).

### Six more AI upscalers in the Explorer menu

Same pipeline as NomosUni DAT ×4 (one pass for videos, Forge HQ fit into the frame, CRF 0):

| Model | Scale | Speed (relative, same picture) | Best for | Licence |
| --- | --- | --- | --- | --- |
| Real-ESRGAN AnimeVideo v3 | ×4 | fastest (≈ 130× DAT) | anime, cartoons | BSD-3-Clause |
| Real-ESRGAN General v3 | ×4 | very fast (≈ 60× DAT) | real videos and photos | BSD-3-Clause |
| NomosUni SPAN | ×2 | very fast (≈ 100× DAT) | compressed sources (web video, JPEG) | CC BY 4.0 |
| Nomos2 RealPLKSR | ×4 | fast for its quality (≈ 8× DAT) | high quality, general | CC BY 4.0 |
| NomosWebPhoto RealPLKSR | ×4 | fast for its quality (≈ 8× DAT) | photos and web pictures | CC BY 4.0 |
| Real-ESRGAN x4plus | ×4 | medium (≈ 4× DAT) | high quality, all-round | BSD-3-Clause |

Speeds measured on the same CPU frame; on an NVIDIA GPU the order is the same. A missing model is downloaded once from its GitHub release into `AI-Denoiser\models` and checked against its SHA-256. CC BY 4.0 models (Philip Hofmann): credit the author when you publish.

### Forge DVD → 1080p

- **Where:** Tools > *Forge DVD → 1080p (AI upscale of DVDs)* for the files of the list (H.264 MP4, H.265 10-bit MP4, ProRes 422 HQ MOV, FFV1 MKV; pictures as 1080p PNG), and the Explorer menu: model *Forge DVD 1080p* (videos and pictures, offered for the 1080p size).
- **Built for speed, in one pass** (decoder → AI → encoder, no intermediate file):
  1. field scan: NTSC film DVDs (3:2 pull-down) are inverse-telecined back to their 23.976 film frames (`fieldmatch` + `decimate`); interlaced DVDs are deinterlaced by bwdif at the same frame rate; progressive DVDs are left as they are;
  2. the shape from the DVD flags (16:9 or 4:3 anamorphic → square pixels);
  3. the whole DVD picture (never reduced) through NomosUni SPAN ×2 (trained on compressed pictures: MPEG-2 blocks and noise cleaned, detail rebuilt), then Forge HQ to 1920 × 1080 (GPU or Lanczos, light CAS);
  4. visually lossless encode with quick presets instead of CRF 0: NVENC CQ 17 p4, x264 CRF 16 fast, x265 CRF 18 fast, SVT-AV1 CRF 22 preset 8, Quick Sync / AMF 17 (ProRes / FFV1 unchanged). The sound of the source is kept.
- **Speed:** the AI pass is about 13 times faster than the first version (RealPLKSR ×4: 53.7 s → SPAN ×2: 4.0 s for one 854 × 480 frame on the same 2-core CPU; far faster on an NVIDIA GPU in fp16), there is no QTGMC pass any more, and the encode is several times quicker.
- It is a pipeline around an existing model (CC BY 4.0, Philip Hofmann — credit him when you publish), not a newly trained network. For the strongest restoration of a damaged DVD, the slower *Nomos2 RealPLKSR ×4* model is still in the Explorer menu.
- Fix for every AI upscaler of the Explorer menu: the 16:9 / 4:3 shape of anamorphic sources (DVD) was ignored when ffprobe printed the aspect ratio with a trailing field; deinterlaced intermediates now keep the exact broadcast frame rate (59.94 instead of 19001/317).

### Custom resolution in the Explorer menu

- *Personnalisation Resolution (custom size)…* at the end of the resolution list of every video codec and picture format (not H.263 / DNxHD, which have fixed sizes): a small window asks for the width and height (16 up to the codec's largest size; even values for videos).
- Videos are fitted into the typed frame with black bars when the shapes differ; pictures are fitted inside it without bars. The frame keeps the orientation that was typed (1080 × 1920 makes a portrait video, also from a landscape source).
- The upscaling and AI models (FSR, Forge HQ, VHS SECAM 4K, the AI upscalers…) are then offered as for the fixed sizes. Output names carry the size, e.g. `clip (2560x1080, H.264 8-bit).mp4`. Watch folders keep the fixed sizes.

### ReCaVSR video super-resolution

[ReCaVSR](https://github.com/kopperx/ReCaVSR) (USTC) is a one-step streaming diffusion video super-resolution model built on Wan2.2 TI2V-5B. FFmpeg Forge runs it through [ComfyUI-ReCaVSR](https://github.com/PedroMarinhoDev/ComfyUI-ReCaVSR) (PedroMarinhoDev, GPL-3.0) without the ComfyUI server: `forge_recavsr.py` loads its two nodes in-process on ComfyUI's own model management.

- **Install:** AI Models > *ReCaVSR* > Install (`installers\install_recavsr.bat`, plain text): uv + Python 3.12, PyTorch CUDA 12.8, a minimal ComfyUI 0.49 and ComfyUI-ReCaVSR (both pinned to a commit), its Python packages, Triton for the fast attention kernels (removed again by the installer if it does not run on that PC), and the weights from Hugging Face: int8 ConvRot transformer (6.3 GB), FlashDecoder (229 MB), prompt (4 MB). About 10 GB in its own folder `ReCaVSR\`.
- **Use:** Tools > *ReCaVSR video super-resolution* (1080p or 4K, H.265 10-bit MP4 or ProRes 422 HQ), or the Explorer menu model *ReCaVSR* (videos, every codec and size, custom sizes too).
- **Pipeline:** deinterlacing when needed (QTGMC or bwdif) → square pixels and a lossless H.264 MP4 input (ReCaVSR mis-counts the frames of an MKV input and stops) → ReCaVSR ×1.5 to ×4 (the fit into the frame; 4 is what it was trained for), FlashDecoder, fast kernels, the sound kept → Forge HQ fit into the frame with a visually lossless encode.
- **Hardware:** NVIDIA GPU; about 8 GB of VRAM up to 1440p, 24 GB for 4K (the node moves its attention history to RAM, or names the largest scale that fits).
- **Licences:** code Apache-2.0 (ReCaVSR) / GPL-3.0 (ComfyUI, ComfyUI-ReCaVSR); Wan2.2 Apache-2.0; **the ReCaVSR weights are published without a licence** — their authors have not said how they may be used: personal use only unless they state otherwise (shown in Model licences and by the installer).
- **Tested here:** the whole chain (deinterlacing, square pixels, the two nodes in-process, the sound, the Forge HQ fit) with ComfyUI 0.49 and ComfyUI-ReCaVSR on the CPU, with small random weights of the same architecture; the real weights and the NVIDIA GPU path could not be run in the build environment.

### ResolveNext Lite (Visual Enhancer) — AI Upscale section and Explorer menu

[ResolveNext Lite](https://github.com/Merserk/dlss5-visual-enhancer) is the single-step AI restoration + upscale model of Visual Enhancer (Merserk). FFmpeg Forge runs it through your own Visual Enhancer installation (`VE_CLI.exe --engine resolvenextlite`); nothing from Visual Enhancer or the model is shipped with FFmpeg Forge, and Visual Enhancer downloads the model itself (Models tab, or at the first use, about 4.2 GB).

- **VIDEO / Image > AI Upscale:** new model **ResolveNext Lite** (4th model of the list, after VisionNext, RazorNext and OptiPulsar). Factors: videos ×1, ×2, ×4; pictures ×1, ×2, ×4, ×6, ×8. New **Imagination** setting (0 = faithful to the source … 8 = most generated detail; Automatic = Visual Enhancer's default, pictures 4 and videos 2). The engine is always Visual Enhancer (the built-in engine does not apply); your format, codec, audio, trim, Denoiser and filters are kept, and videos are streamed in batches of frames with one single final encode.
- **Explorer menu:** new upscaling model **ResolveNext Lite** (right-click > FFmpeg Forge > codec or picture format > size > model) for videos and pictures. The factor is chosen from the size you pick (×1 when no enlargement is needed, ×2 up to twice the size, ×4 above), the result is written to a lossless intermediate (sound kept) and fitted into the frame by the Forge HQ engine (CRF 0), like the other AI models.
- **Requirements:** Visual Enhancer with its folder chosen once in FFmpeg Forge (AI Upscale > Visual Enhancer folder…; the Explorer menu reuses it), a DirectX 12 GPU, and Visual Enhancer's own licence applies (see Model licenses).

### Forge XQ Super: Forge HQ Upscale + FSR 1 + Forge 4KHQ in one model

One model for pictures and videos that chains the three Forge upscalers instead of choosing between them:

1. **Forge 4KHQ** — a fine 5×5 luma unsharp mask at the source scale, before the resize (the real detail is sharpened, not the interpolation), no denoise.
2. **FSR 1** — every enlargement goes through AMD FidelityFX Super Resolution 1 (EASU edge-adaptive upscale + RCAS sharpening 0.9) on the graphics card (Vulkan / libplacebo), **also on NVIDIA cards**, where Forge HQ and Forge 4KHQ use CUDA Lanczos. When Vulkan does not work, it falls back to CUDA Lanczos, then to Lanczos on the CPU, each followed by the 4KHQ contrast adaptive sharpening.
3. **Forge HQ** — the encoder at its best quality (CRF 0 / CQ 1 / QP 1), slow presets, 10-bit AV1 / VP9, and Lanczos with accurate rounding and full chroma for every other resize and pixel format conversion.

- **Explorer menu:** right-click > FFmpeg Forge > codec or picture format > size > **Forge XQ Super — Forge HQ + FSR 1 + 4KHQ, CRF 0 (best quality)** (just before Forge HQ Upscale). Output files are tagged *Forge XQ Super*.
- **Main window:** VIDEO SETTINGS > **Encoding engine** > *Forge XQ Super (HQ + FSR 1 + 4KHQ)*. The conversion log shows which upscaler was used.
- **ForgeDownloader / Download a video:** **Quality** > *Forge XQ Super — Forge HQ + FSR 1 + 4KHQ, CRF 0 (best quality)*, with a custom resolution (choose 3840 x 2160 for a true UHD file).
- On a computer where Vulkan works and CUDA does not (most AMD and Intel graphics), the picture is the same as Forge 4KHQ, which already used FSR 1 there. Files are very large, as with Forge HQ.

### Four more AI models in the Explorer menu: HEART ×4, VOSR 2.0, UniMotionDeblur, MoGe-2 normal map

Right-click a video or a picture > FFmpeg Forge > codec or picture format > size > model. Like the other AI models of the menu, the model works at its own scale, then the Forge HQ engine (CRF 0, Lanczos) fits the result into the chosen frame, with the sound of the source; videos are streamed (no picture files, one single encode).

| Model | What it does | Runs in | Install (AI Model Manager) | Licence |
| --- | --- | --- | --- | --- |
| **HEART ×4** | Transformer super-resolution ×4, highest quality (Philip Hofmann, 4x OTF v2 model, ONNX export) | AI runtime, ONNX Runtime (CUDA / DirectML) | *HEART ×4*, about 70 MB | Apache-2.0 |
| **VOSR 2.0 ×2** | One-step diffusion super-resolution (cswry/VOSR, CVPR 2026) — slow, NVIDIA GPU | the VisionNext engine (same model, nothing more to download) | *VisionNext* | Apache-2.0 |
| **UniMotionDeblur** | Unified AI motion-blur removal (DeepRFTv3 / UniDeblur-B, DeepMed Lab ECNU), then Forge HQ to the size | AI runtime (PyTorch) | *UniMotionDeblur*, about 120 MB | weights Apache-2.0 · code: no licence file (personal use) |
| **MoGe-2 normal map** | The surface normals of each picture / frame as colours (Microsoft MoGe-2 ViT-B) | AI runtime (PyTorch) | *MoGe-2 normal map*, about 400 MB | weights CC BY-NC-SA 4.0 — **non-commercial** · code MIT |

- New installer `installers/install_explorer_vision.bat` (plain text, `heart`, `unideblur` or `moge`): it adds the model to the AI runtime (`AI-Denoiser\explorer-models`). Source code archives are pinned to a commit (DeepRFTv3 `edda8a1`, MoGe `7ff472d`, utils3d-moge `62f09d5`); Hugging Face files are taken from the repository's current commit and checked against the hash Hugging Face publishes for each file (the commit and hashes are written to `source.txt`). Each model is checked once on a small picture before it is marked as installed.
- UniMotionDeblur builds the network from the training settings published next to its weights; the CUDA-only `mamba_ssm` module that the DeepRFTv3 code imports is not needed by its blocks and is replaced by an empty stand-in. Its checkpoint is loaded as tensors only.
- MoGe-2 asks for your agreement to its non-commercial licence before downloading. Invalid areas (sky, infinitely far) are neutral grey.
- When one of these models is not installed yet, the Explorer conversion offers to install it right away (VOSR 2.0: FFmpeg Forge's own VisionNext engine, about 10 GB — Visual Enhancer is not needed), waits for the console window and then converts. VisionNext installed in another folder (AI Model Manager) is found by the Explorer menu too.
- The link given for MoGe-2 (`Ruicheng/moge-2-vitb-normal-onnx`) is a deprecated ONNX export whose files were removed: FFmpeg Forge uses the official PyTorch weights of the same model (`Ruicheng/moge-2-vitb-normal`).

### Kandinsky ImageSR 2.0 in the Explorer menu (videos and pictures)

- Three models in the Explorer menu: *Kandinsky ImageSR 2.0 x4*, *x2* and *x1* (x1 = restoration at the same size). Right-click > FFmpeg Forge > codec or picture format > size > model; up to 7680 pixels wide.
- One-step diffusion super-resolution by Kandinsky Lab (`kandinskylab/Kandinsky-ImageSR-2.0`, pinned revision `44f9514`), run by the official `kandinsky_image_sr` pipeline (pinned commit `f811922`). Videos are streamed frame by frame (decoder → model → Forge HQ encoder, sound of the source kept); no temporary picture files.
- Own Python environment in `KandinskyImageSR\` (Python + PyTorch 2.10 CUDA 12.8), installed by `installers/install_kandinsky_imagesr.bat` from the AI Model Manager, or offered automatically the first time the model is chosen in the Explorer menu. Only the transformer and VAE files are downloaded.
- Graphics cards with less than 12.5 GB of VRAM: the model is offloaded to system memory automatically (slower, but it runs).
- Creativity setting `kdsr_creativity` (default 4). Licence: MIT; VAE Apache-2.0 (FLUX.1-schnell). The detail it adds (hair, skin, text) is generated: check it before professional use.

### FlashVSR v1.1 in the Explorer menu

- Model *FlashVSR v1.1 x4* for videos and pictures, up to 7680 pixels wide: streaming one-step diffusion video super-resolution (OpenImagingLab, Wan 2.1 1.3B, Apache-2.0).
- FFmpeg Forge's own streaming driver (`forge_flashvsr.py`) follows the official *FlashVSR Tiny Long* pipeline chunk by chunk: exactly one output frame per input frame, output at 4× the source (padded internally to multiples of 128, then cropped), sound of the source kept, then fitted into the chosen frame by Forge HQ.
- No compiled CUDA extension needed: the `block_sparse_attn` module is replaced by a pure-PyTorch block-sparse attention (`forge_bsa_shim.py`, same results as dense attention to 1e-7).
- Installed in `DiffusionVSR\` by `installers/install_diffusion_vsr.bat flashvsr` (Python 3.11, PyTorch 2.10 CUDA 12.8, about 6 GB): the FlashVSR code at a pinned commit (`0d403ee`) and the v1.1 weights from Hugging Face (`JunhaoZhuang/FlashVSR-v1.1`). A short test on the GPU is run before it counts as installed. NVIDIA GPU required.

### Every SeedVR2 model in the Explorer menu, with automatic block swap

- Besides SeedVR2 1.4B, the ten SeedVR2 models are now in the Explorer menu's model list (videos and pictures, up to 3840 pixels wide):

| Model | Size / VRAM |
| --- | --- |
| 3B GGUF Q4_K_M | 1.9 GB, ~8 GB VRAM (fastest) |
| 3B GGUF Q8_0 | ~12 GB VRAM |
| 3B FP8 | 3.4 GB, ~16 GB VRAM |
| 3B FP16 | ~18 GB VRAM |
| 7B GGUF Q4_K_M | 4.6 GB, ~12 GB VRAM |
| 7B FP8 mixed | ~24 GB VRAM (recommended) |
| 7B FP16 | 24 GB+ VRAM, best quality |
| 7B Sharp GGUF Q4_K_M | ~12 GB VRAM, more detail |
| 7B Sharp FP8 mixed | ~24 GB VRAM, more detail |
| 7B Sharp FP16 | 24 GB+ VRAM, sharpest |

- **Automatic block swap:** the VRAM of the graphics card is read with `nvidia-smi`. When the model does not fit, FFmpeg Forge moves just enough transformer blocks to system memory (`--blocks_to_swap N --dit_offload_device cpu`, plus `--vae_offload_device cpu` under 12.5 GB). A large model therefore runs on a smaller card instead of failing with "out of memory", only more slowly.
- A missing model is downloaded by SeedVR2 the first time it is used; SeedVR2 itself is offered for installation if it is not installed yet.

### Explorer menu: models removed

ResolveNext Lite, Real-ESRGAN AnimeVideo v3, Real-ESRGAN General v3, NomosUni SPAN ×2, Nomos2 RealPLKSR ×4, NomosWebPhoto RealPLKSR ×4, Real-ESRGAN x4plus and NomosUni DAT ×4 are no longer offered in the Explorer menu's model list. ResolveNext Lite stays in the AI Upscale section of the main window; Forge DVD → 1080p is kept.

### Fixes

- Explorer menu: the list of upscaling models (25 entries) was taller than the screen with Windows display scaling; the window was centred and its first entries (VHS SECAM 4K, ReCaVSR…) were above the top of the screen. Long lists now use two or three columns (and scroll if they still do not fit), so every model is visible. The choice windows use a larger font and columns as wide as the longest name, so the model names are read in full. A Quick Convert window of an older FFmpegForge.exe left open no longer receives the right-clicks of a new version (it kept showing its old model list): each build has its own window.
- ReCaVSR installation: the Triton check of the installer defined its kernel in a `-c` string, which Triton refuses ("@jit functions should be defined in a Python file"), so a working Triton was removed; the check is now a real kernel run by `forge_recavsr.py -tritontest`. Without Triton, ComfyUI-ReCaVSR itself failed to load (`attention.py` leaves `tl` undefined, `flashdecoder.py` imports it: "cannot import name 'tl'"); `forge_recavsr.py` patches that line in the installed node. PyTorch is now the CUDA 13.0 build when the NVIDIA driver supports it (580 or newer), as ComfyUI's optimized CUDA kernels (comfy-kitchen) ask for; an existing CUDA 12.8 PyTorch is replaced.
- Installers (AI runtime / AI Denoiser, QTGMC, SeedVR2, RazorNext, VisionNext, OptiPulsar, Kandinsky, WanGP, AudioSR, tools, ReCaVSR): a Python environment left damaged — for example with its `pyvenv.cfg` or its Python folder deleted, which stopped the installation with "Failed to inspect Python interpreter … No pyvenv.cfg file" — is now detected (the environment's Python must start) and created again instead of being reused. Deleting it: read-only flags are cleared, the programs that still have its files loaded (a Python left running — its DLL / PYD files cannot be deleted while in use, "Access denied") are stopped, then it is deleted again; as a last resort it is moved aside (`venv-old-…`, deleted at the next run) so a new environment can be made. Only when Windows still locks it the installer asks for a restart of the PC.
- FFmpeg 9.1 (the included build) accepts `-thread_queue_size` only as an output option: the deinterlacing stage (QTGMC / bwdif), NVIDIA RTX Video, the Visual Enhancer and AI Upscale stages passed it on their piped input and stopped at once ("Option thread_queue_size cannot be applied to input url -"). The option is removed from those inputs; nothing else changes.

## Requirements

Windows 10 / 11 64-bit, .NET Framework 4.x (built into Windows).

## Licence

FFmpeg Forge is free software under the GNU GPL v3. See `THIRD-PARTY-NOTICES.txt`.
