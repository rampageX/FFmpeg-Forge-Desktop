FFmpeg Forge 2027.0 - Portable edition (Windows x64)
====================================================

Everything is in this folder: nothing to install, nothing written to the
registry or to AppData. Copy the folder anywhere (USB stick, other PC, D:\...)
and run FFmpegForge.exe.

Contents
  FFmpegForge.exe        FFmpeg Forge 2027.0
  ForgeDownloader.exe    Download a video (YouTube and other sites) as its own program
  ForgeRTX.exe           NVIDIA RTX Video helper (RTX AI section)
  ForgeOptiX.exe         NVIDIA OptiX Denoiser helper (VIDEO SETTINGS > OptiX Denoiser)
  winky\                 WinkyUpscaler 2 (AI enlargement): models, ONNX Runtime, licences. Keep this folder
  steppe\                Steppe 2.1 (AI enlargement), with its licence
  mirnet\                MIRNet-v2 (AI enlargement and denoising), NON-COMMERCIAL use only, with its licence
  installers\            plain-text install scripts of the optional AI engines (read them before use)
  SECURITY.md            what FFmpeg Forge does and never does, binary provenance, reproducible build
  THIRD-PARTY-NOTICES.txt licences and attributions of the components included (also in the About window:
                         click the logo at the top left)
  SHA256SUMS.txt         SHA-256 of every file of this package
  models\                created on first use: OpenModelDB models (custom\OpenModelDB) and Stem Studio models (stems)
  Kandinsky\             created by "Install Kandinsky Upscaler" (VIDEO SETTINGS)
  bin\ffmpeg.exe         FFmpeg 9.1 full build (gyan.dev)
  bin\ffprobe.exe        FFprobe 9.1
  bin\forge-engine.exe   the process engine (Rust), with LICENSE-forge-engine.txt
  bin\ffplay.exe         FFplay 9.1
  bin\mpv\               libmpv-2.dll, the Forge Player engine (mpv, GPL v2+), with its licence and origin
  FFmpeg\                FFmpeg licence (GPL v3), build information, HTML
                         documentation and presets
  Settings\              created on first start: settings.ini, formats.cache
  portable.txt           turns portable mode on (delete it to use the normal
                         mode with settings in %APPDATA%\FFmpegForge)
  Source\                FFmpeg Forge source code, shaders and build.bat
  VE-presets\            optional Visual Enhancer preset for FocusPulsar (see NEW IN 3.0.1)
  SHADER_LICENSES.txt    licences of the embedded shaders / HRTF data
  LICENSE-GPL-3.0.txt    GNU GPL v3

Requirements
  Windows 10 / 11 64-bit (x64), .NET Framework 4.x (built into Windows).
  GPU features (FSR, NIS, OptiScaler, FSR 2/3...) need a Vulkan graphics
  driver; RTX AI needs an NVIDIA RTX GPU.

The first start reads every format of the bundled FFmpeg (a few seconds),
then it is cached in Settings\formats.cache.

The executables are not code-signed: if SmartScreen warns you, click
"More info" -> "Run anyway".

----------------------------------------------------------------------
FR - Version portable : tout est dans ce dossier, rien a installer.
Copiez le dossier ou vous voulez (cle USB, autre PC...) et lancez
FFmpegForge.exe. Les reglages restent dans le dossier Settings.
FFmpeg 9.1 (gyan.dev full build) is included in bin\.

SEEDVR2 (AI restoration + upscaling)
  In the SEEDVR2 section, click "Install SeedVR2..." once: it installs the official
  SeedVR2 command line, Python 3.12 and PyTorch CUDA 12.8 into SeedVR2\ next to
  FFmpegForge.exe (about 4 GB). The chosen model downloads on the first conversion.
  Needs an NVIDIA GPU (CUDA).

NEW IN 2027.0 - 664 OPENMODELDB MODELS, STEM STUDIO, NEW 7.1.6 PLACEMENT
  - OpenModelDB: 664 AI models that enlarge or repair videos and pictures. Explorer menu: "664 AI models
    (OpenModelDB)...", or tab OpenModelDB of the Convert window. Main window: PROCESS > Studios > OpenModelDB.
    Not included (about 40 GB in all): each model is downloaded and checked (SHA-256) when you first use it.
    A few must be downloaded with your browser; the program then picks up the file in your Downloads folder.
    Each model keeps its own licence, shown in the list: about 4 out of 10 are for non-commercial use only.
  - Stem Studio: separates vocals / instrumental, male / female voices, or up to 53 instruments. Listen while it
    works, Solo and Mute on every track, export of each stem. PROCESS > Studios, or the Explorer menu of sounds
    and videos. The models are downloaded on first use (639 MB, 527 MB, 1.37 GB).
  - Demucs "Remix in 7.1.6 Dolby Atmos": the voice is further forward, then synth, strings, guitar, piano and the
    rest of the music behind it. Synth and strings need the 53-stem model (downloaded on first use).
  - Needs the AI runtime (Python and PyTorch, about 3 GB, installed once after a question).
  Details: RELEASE-NOTES-2027.0.md
  FR - 664 modeles d'OpenModelDB pour agrandir ou reparer videos et images (menu Explorateur et fenetre principale),
  telecharges un par un au premier usage. Stem Studio : separe voix et instruments, ecoute en direct, Solo, Mute, export.
  Demucs 7.1.6 : voix plus en avant, puis synth, strings, guitare, piano et le reste de la musique.

NEW IN 5.1 - WINKYUPSCALER 2, STEPPE 2.1 AND MIRNET-V2
  - A new AI model that enlarges videos and pictures, included: nothing to install, no Python. Two versions:
    Detailed (best quality) and Fast (several times faster, for videos). By Luca Castelli, Apache-2.0.
  - Explorer menu: Convert... or "Enlarge or repair with AI...", tab AI, first line.
    Main window: section AI Upscale, model WinkyUpscaler 2, x1 to x4.
  - Runs on any DirectX 12 card (NVIDIA, AMD, Intel). Without one, on the processor: fine for pictures, very
    slow for videos. The first use of a card starts with a check of a few seconds.
  - Steppe 2.1 (TensorForger, MIT), included too: redraws natural detail such as fur, skin and fabric. Small text and
    small faces can change. Tab AI, second line, and AI Upscale > Steppe 2.1.
  - MIRNet-v2, included too, for NON-COMMERCIAL use only: enlarges and cleans (smooth, faithful, good on faces and
    noise), or removes camera noise. Same places: tab AI, third line, and AI Upscale > MIRNet-v2 (x1 = denoise).
  - LTX 2.5 CQ Enhancer: repairs old, blurred or low-quality videos and pictures. NOT included: installed on request
    (WanGP, tens of GB). Needs a powerful NVIDIA card, 16 GB or more advised. Tab AI, fourth line, and AI Upscale.
    Personal use: the author of the LoRAs states no licence.
  - Model downloads are shown while they happen: file, percentage, GB received, speed and time left, in the Explorer
    window and in the main window.
  - JPEG pictures are shown again in the viewer and in the Explorer window (they stayed black).
  Details: RELEASE-NOTES-5.1.md
  FR - Nouveau modele WinkyUpscaler 2, inclus, pour agrandir videos et images : menu Explorateur (onglet AI) et
  section AI Upscale. Aucune installation. Steppe 2.1 est inclus aussi. MIRNet-v2 est inclus aussi, pour un usage non commercial seulement.
  LTX 2.5 CQ Enhancer (reparation de vieilles videos et images) s'installe a la demande : carte NVIDIA puissante, usage personnel.
  Le telechargement des modeles est affiche : fichier, %, Go recus, vitesse et temps restant.

NEW IN 5.0 - NEW INTERFACE, FORGE STUDIO AND SEVEN OTHER STUDIOS
  - AI Models: PyTorch is downloaded once and stored once for all the AI engines (folder AI-Shared, NTFS hard
    links). "Disk space..." does the same for the engines already installed. The list stays where you clicked.
  - Faster start: the window is laid out once, and the search for the graphics card, the AI engines and the
    watch folders no longer holds it back.
  - Render Manager and Render Queue: a render in progress can be cancelled, or cancelled and removed from the
    list (buttons on each line, right-click, Delete key). The unfinished file is deleted, the queue goes on.
  - New Explorer menu (right-click > FFmpeg Forge; on Windows 11: Show more options). Plain entries with an
    icon: Convert..., Same as last time, To MP4, To MP3 (To JPEG / To PNG for pictures, To MP3 / To FLAC for
    sound), Enlarge or repair with AI..., Open in FFmpeg Forge. "Convert..." opens one window: format, size,
    enhancement. It replaces the menus described in the 4.x and 3.x sections below, "Uninstall" included.
    Turn it on or off: page OUTPUT, "Explorer right-click menu". Already on: open FFmpeg Forge once.
  - New interface, the only one from now on. Five pages: MEDIA (files, viewer, scopes, timeline,
    settings), PROCESS (every studio and tool), QC (automatic control), OUTPUT (folder, metadata, trim)
    and RENDER (queue and log). START RENDER starts the ticked files. Workflow presets can be saved.
    In the older notes below: "Tools menu" = gear > All tools, "left bar" = page PROCESS, "header
    button" = gear, "VIDEO SETTINGS" = tabs Format and Video, "Convert" = START RENDER. The choice
    between interfaces and the Simple / Studio modes of 4.x no longer exist.
  - Forge Studio: multitrack video and audio editing, live preview, 30 effects per clip, detachable
    panels, workspaces, history, .forgeproject files. Alone: FFmpegForge.exe --studio
  - AutoPilot 3.0: faces, texts, background and motion treated separately, model chosen for you.
  - Restoration Studio 3.0: ten engines (VHS, film, faces, colour, flicker, motion, grain, DVD, halos,
    texture) with a real preview.
  - HDR & Cinema Studio: HDR to SDR, SDR to HDR10, HDR10+, film looks, scopes, DCP.
  - Smart Encode 2.0: maximum size, maximum time, each scene at its own quality.
  - AI Benchmark, GPU Engine 2.0 (NVIDIA, AMD, Intel) and Render Manager (pause, resume after a
    crash, night, several computers).
  Details: RELEASE-NOTES-5.0.md

NEW IN 4.3 - FORGE HQ ENGINE (CRF 0, GPU UPSCALING AND SHARPENING)
  - VIDEO SETTINGS > Encoding engine > "Forge HQ (CRF 0, GPU upscale)": every video is encoded at the
    best quality of its codec: x264 CRF 0 (lossless), x265 CRF 0, AV1 CRF 1 and VP9 CRF 0 in 10-bit,
    VP8 CRF 4, NVENC CQ 1, Quick Sync / AMF quality 1, VVC QP 0, MPEG-4 / MPEG-2 / MJPEG q 1,
    Theora q 10. ProRes, DNxHR and FFV1 keep their own fixed quality. At least the slow preset,
    SVT-AV1 tuned for sharpness (tune=0), NVENC p7 + tune hq, Quick Sync veryslow, AMF quality.
  - Upscaling and sharpness: video enlargements run on the graphics card. NVIDIA: Lanczos with CUDA
    (scale_cuda, no Vulkan) followed by contrast adaptive sharpening. AMD / Intel (or NVIDIA without
    CUDA): AMD FSR 1 (EASU + RCAS) through libplacebo / Vulkan. Each is tested once with a tiny
    render (FORGE_HQ_CUDA=0 / FORGE_HQ_FSR=0 turn them off). Without a working GPU, and for the
    other resizes,
    Lanczos with accurate rounding and full chroma interpolation, followed by FFmpeg's contrast
    adaptive sharpening (cas: 0.35 at the same size, 0.5 for a small enlargement, 0.6 from x1.5).
    Pictures use FSR 1 or Lanczos (a single frame, no speed issue). H.264 at CRF 0 (lossless, 8-bit)
    uses the medium preset: the same picture as slow, about twice as fast, slightly larger file.
  - Quality, Bitrate and Smart Encode are not used with Forge HQ. Files are very large and the encode
    is slower. H.264 at CRF 0 is lossless (High 4:4:4 Predictive profile): some TVs, phones and web
    browsers cannot play it - choose H.265 or AV1 for them. "Standard" stays the default.
  - Forge 4KHQ ("Forge 4KHQ (fine 4K sharpness)" in Encoding engine, Forge Downloader quality and the
    Explorer menu models): Forge HQ plus a fine sharpening for a crisp 4K picture, without any
    denoise: a light luma unsharp mask at the source scale before the resize, then CAS 0.6 after an
    enlargement (0.4 at the same size; FSR 1: RCAS 0.9). Choose 3840 x 2160 for a UHD file. It cannot
    invent detail that is not in the source. Command line: --engine 4khq.
  - Forge VHS SECAM 4K (restoration of VHS tapes recorded in SECAM, then 4K): Tools > "Forge VHS SECAM
    4K (AI restoration of SECAM tapes)" for the files of the list (H.265 10-bit MP4, ProRes 422 HQ MOV
    or FFV1 MKV; pictures become 16-bit PNG), and in the Explorer menu as the model "VHS SECAM 4K"
    (videos and pictures, after the codec and the size). Steps: field scan and deinterlacing at 50p
    (QTGMC when installed, else bwdif); SECAM / VHS repair (head-switching noise, dropouts, deflicker,
    SECAM colour sparkles with a chroma-only median, chroma noise, measured chroma delay, faded
    colours, 4:3 shape to square pixels); AI denoise with SCUNet when the AI Denoiser is installed
    (AI Models), else a classic denoise; then Forge 4KHQ into 3840 x 2160 (4:3 -> 2880 x 2160 with
    black bars). It is a chain of existing tools and AI models, not a newly trained network, and it
    cannot recreate detail that the tape never recorded.
    If a step fails it falls back by itself: QTGMC -> bwdif, a simpler SECAM repair chain, classic
    denoise instead of SCUNet, CPU scaling instead of the GPU upscale.
  - Explorer menu: new model "NomosUni DAT x4" (videos and pictures, after the codec and the size):
    the 4xNomosUniDAT_otf model (DAT transformer by Phhofm, CC BY 4.0: credit the author when you
    publish) restores and enlarges x4 on the NVIDIA GPU, then Forge HQ fits the result into the frame
    at CRF 0. Videos are deinterlaced first when needed and done in one pass (no huge temporary
    file); the picture enters the model at most at the size where x4 gives 1.5 times the frame.
    Needs the AI Denoiser (AI Models) with model support (spandrel) and the file
    4xNomosUniDAT_otf.pth in AI-Denoiser\models (or models\ next to FFmpegForge.exe). Heavy: about
    0.5 to 2 frames per second on a recent RTX GPU for a PAL source.
  - Explorer menu: six more AI upscalers for videos and pictures (same place as NomosUni DAT x4):
      Real-ESRGAN AnimeVideo v3 x4   fastest, anime and cartoons          BSD-3-Clause
      Real-ESRGAN General v3 x4      very fast, real videos and photos    BSD-3-Clause
      NomosUni SPAN x2               very fast, compressed sources        CC BY 4.0
      Nomos2 RealPLKSR x4            high quality, fast for its quality   CC BY 4.0
      NomosWebPhoto RealPLKSR x4     high quality, photos / web pictures  CC BY 4.0
      Real-ESRGAN x4plus             high quality, all-round              BSD-3-Clause
    A missing model is downloaded once from its GitHub release into AI-Denoiser\models (SHA-256
    checked). CC BY 4.0 models: credit the author (Philip Hofmann) when you publish.
  - Forge DVD -> 1080p: Tools > "Forge DVD -> 1080p (AI upscale of DVDs)" for the files of the list
    (H.264 MP4, H.265 10-bit MP4, ProRes 422 HQ MOV or FFV1 MKV; pictures become 1080p PNG), and in the
    Explorer menu as the model "Forge DVD 1080p" (videos and pictures, size 1080p). Built for speed in
    one pass: NTSC film DVDs (3:2 pull-down) get their 23.976 film frames back (inverse telecine),
    interlaced DVDs are deinterlaced by bwdif at the same frame rate; the 16:9 / 4:3 shape comes from
    the DVD flags; the whole DVD picture goes through the NomosUni SPAN x2 AI model (MPEG-2 blocks
    and noise cleaned, detail rebuilt; about 13 times faster than RealPLKSR x4), then Forge HQ brings
    it to 1920 x 1080; the encode is visually lossless with quick presets (NVENC CQ 17 p4, x264
    CRF 16 fast, x265 CRF 18 fast) instead of CRF 0. Model: CC BY 4.0, Philip Hofmann.
  - Explorer menu: "Personnalisation Resolution (custom size)..." at the end of the resolution list
    of the video codecs and picture formats: type the width and height you want (16 up to the
    largest size of the codec). Videos are fitted into that frame with black bars if the shapes
    differ (even sizes); pictures are fitted inside it without bars. The frame keeps the orientation
    you typed (e.g. 1080 x 1920 for a portrait video). Every upscaling / AI model can follow it.
    Not offered for H.263 and DNxHD (fixed sizes) nor in watch folders.
  - ReCaVSR (USTC: one-step streaming diffusion video super-resolution on Wan2.2 TI2V-5B, run by
    ComfyUI-ReCaVSR): AI Models > ReCaVSR > Install (own folder ReCaVSR\: Python 3.12, PyTorch CUDA,
    a minimal ComfyUI 0.49 and ComfyUI-ReCaVSR pinned to a commit, the int8 transformer 6.3 GB,
    FlashDecoder and prompt from Hugging Face; about 10 GB). Then Tools > "ReCaVSR video
    super-resolution" (1080p / 4K, H.265 10-bit or ProRes) or the Explorer menu model "ReCaVSR"
    (videos, any size). Interlaced sources are deinterlaced and anamorphic ones made square first;
    ReCaVSR upscales x1.5 to x4 (4 is what it was trained for), keeps the sound, and Forge HQ fits
    the result into the frame. NVIDIA GPU: 8 GB of VRAM up to 1440p, 24 GB for 4K. The ReCaVSR
    weights are published without a licence: personal use only unless their authors say otherwise.
  - Explorer menu: "Kandinsky ImageSR 2.0" x4 / x2 / x1 for videos and pictures (Kandinsky Lab, one-step
    diffusion super-resolution, MIT; VAE Apache-2.0). Own environment KandinskyImageSR\ installed by
    installers\install_kandinsky_imagesr.bat (AI Models, or offered on first use). Videos are streamed
    frame by frame with the sound of the source; below 12.5 GB of VRAM the model is offloaded
    automatically. The detail it adds is generated: check it before professional use.
  - Explorer menu: "FlashVSR v1.1 x4" for videos and pictures (OpenImagingLab, Apache-2.0, streaming
    one-step diffusion VSR on Wan 2.1 1.3B). Installed in DiffusionVSR\ by
    installers\install_diffusion_vsr.bat flashvsr (about 6 GB, NVIDIA GPU). One output frame per input
    frame; no compiled CUDA extension needed (pure-PyTorch block-sparse attention).
  - Explorer menu: all ten SeedVR2 models (3B / 7B / 7B Sharp in GGUF Q4_K_M, Q8_0, FP8 and FP16), next to
    SeedVR2 1.4B, up to 3840 wide. The VRAM is read with nvidia-smi and, when a model does not fit,
    transformer blocks are swapped to system memory automatically (--blocks_to_swap, DiT / VAE offload).
  - Explorer menu (Quick Convert window): every failure is also written to
    Settings\quick-convert-errors.log with the full FFmpeg message.
  - Forge Downloader: new quality "Forge HQ - CRF 0, upscaling + sharpening", the default. Same
    values (H.264 / H.265 CRF 0, AV1 CRF 1, VP9 CRF 0, NVENC CQ 1, Quick Sync / AMF 1), the same GPU
    enlargements (if they fail on the graphics card, the file is converted again with Lanczos)
    and the same sharpening otherwise. The former levels (Lossless, Visually lossless, High, Standard)
    are still there.
  - Explorer menu (right-click > FFmpeg Forge): new upscaling model "Forge HQ Upscale" for videos,
    pictures and photos, after the codec and the size: the same GPU upscaling + sharpening and CRF 0; without a GPU encoder it uses the CPU encoder of the codec (HEIC still needs one).
  - Forge AutoPilot: AutoPilot 2.0 has an Engine choice (Forge HQ by default: the chosen codec, or
    HEVC 10-bit in automatic, at its best quality, without the Smart Encode search); the classic
    AutoPilot selects Forge HQ when it sets the encode.
  - Command line: forge.cmd convert video.mkv --format mp4 --engine hq [--size 1920x1080].

NEW IN 4.2 - RUST ENGINE, FORGE PLAYER, VIDEO DOWNLOAD, WINDOWS ARM64
  - Model licences: the AI Model Manager shows for every model whether its results may be used
    commercially (badges, and Tools > Model licences). CodeFormer, ProPainter and Depth Anything V2
    Base / Large are non-commercial only: a warning appears before they are installed and before a
    conversion uses them. LTX-2 / LTX 2.5 (LTX Upscale, LoRAs) is free below US$10 million annual
    revenue; every other model is free, also for commercial work.
  - New process engine written in Rust (bin\forge-engine.exe, source in Source\engine): it runs FFmpeg
    for the conversions, the Python AI and audio engines (SeedVR2, Demucs, Whisper...) and the
    yt-dlp / FFmpeg steps of Download a video. It reads the progress, keeps the error messages, and on
    Windows holds each tool in a job object: cancel, or closing FFmpeg Forge (even after a crash),
    stops the tool and every process it started - no FFmpeg left running in the background. Command
    lines reach the tools exactly as before (any length, any character). No dependency besides the
    Rust standard library; byte-identical rebuilds (Source\engine\build_engine.sh). If the engine is
    missing or blocked, FFmpeg Forge uses its built-in C# runner, so nothing stops working
    (FORGE_ENGINE=csharp forces it). The interface stays the same.
  - Forge Smart Encode (VIDEO SETTINGS > Smart Encode): before the export, representative samples of
    the video (2 s each, spread over the whole video, made with your filters, size and frame rate) are
    encoded losslessly, then encoded again at several quality values and scored with VMAF (libvmaf,
    Netflix model, built into the included FFmpeg). The encode uses:
      Target VMAF score     the smallest file that still reaches the score (95 = transparent for most);
      Target file size      the best picture that fits the size (the audio is counted);
      Best quality / size   target VMAF 95.
    Codecs: H.264 (x264), HEVC 10-bit (x265), AV1 10-bit (SVT-AV1), VVC (VVenC, when the FFmpeg build
    has it) and NVIDIA NVENC H.264 / HEVC / AV1 (when the GPU is present). Only the chosen codec is
    tuned, or every codec the container accepts with "Try other codecs". The log shows each measured
    point, the chosen setting and, after the export, the real size against the estimate. Not used
    with SeedVR2, LTX 2.5, LoRAs, AI Upscale, image sequences, stream copy or SDR -> HDR (they write the
    final file themselves): the Quality setting is used there.
  - Forge Encoding Lab (left bar > Encoding Lab, or Tools menu): a laboratory on your own video:
      codec comparison at a VMAF or size target (estimated size, score, best codec in green);
      the optimal quality value of each codec (CRF / CQ / QP search);
      rate / quality curves of every measured point;
      CPU / GPU comparison (encoding speed measured on the samples);
      grain analysis (noise sigma, with the AV1 film-grain option for grainy sources);
      quality across the video (each sample is a different part, frame-by-frame curve);
      compression defect map (weakest frame of each codec, picture + heat map of the difference);
      HTML comparison report (tables, charts and defect maps in one file);
      "Use the best in the conversion" selects that codec and the same Smart Encode target.
  - Forge AutoPilot 2.0 (left bar > AutoPilot, or Tools menu): treatment per scene. The video is cut
    into its scenes (FFmpeg scdet, scenes of 1 s or more), each scene is measured (noise: Immerkaer
    sigma on grey frames; blur: blurdetect; compression: blockdetect) and gets only what it needs:
      high noise            AI Denoiser (if installed) or FFmpeg denoise;
      blurry picture        SeedVR2 restoration at the same size (if installed) or FFmpeg sharpen;
      compression artefacts FFmpeg deblock;
      clean picture         no filter.
    The window shows the scene timeline, the plan, and every scene with its measures; any treatment
    can be changed. The scenes are put back together frame-exactly in one lossless pass (the AI scenes
    are processed one by one and laid over their own frames), then Smart Encode picks the codec and
    quality, and the final MKV / MP4 is written with the audio. The lossless temporary copy needs free
    space in the temp folder (shown before the start, checked before the processing).
  - LoRAs (VIDEO SETTINGS, and IMAGE SETTINGS for pictures): LoRA files (.safetensors) made for
    Lightricks' LTX-2 video model (LTX-2, LTX-2.3, LTX-2.5) are applied while the video is encoded -
    for example video enhancer / restoration LoRAs. Tick "Apply LoRAs during the encode", add one or
    more LoRA files (button or drag and drop) and set the weight of each one. The source video guides
    an LTX-2 video-to-video generation run by WanGP (the same WanGP install as LTX 2.5 Upscale) with
    the LoRAs loaded at their weights; long videos are processed in overlapping windows of 481 / 241 /
    121 frames. Then FFmpeg Forge encodes the result with your format, codec, audio, trim, Denoiser and
    filters (the audio comes from the source, the frame count and sync are kept).
      Base model            Auto reads the LTX-2 version from the LoRA file name (ltx2.5-..., ltx-2.3-...,
                            ltx-2-19b-...), LTX-2.5 22B Distilled otherwise; or choose it.
      Prompt                trigger words of the LoRA, if any; empty = a neutral prompt.
      Source video strength 1 = closest to the source (enhancement LoRAs), lower = more freedom.
      Output size           x1, x1.5, x2 (generation up to about 2 megapixels, 4K with tiled passes).
      Passes                1 pass at full resolution (most faithful), 2 passes (half resolution +
                            refine), or 2 passes with tiled refine (up to 4K).
    Each LoRA is checked before the encode starts, from its file header: a file that is not a LoRA, or a
    LoRA for another model (Wan, Flux, HunyuanVideo, Stable Diffusion / SDXL, Qwen-Image), is refused
    with the reason instead of failing during the encode. LoRA files are not included and stay where
    they are. NVIDIA GPU (CUDA) required, 16 GB VRAM and 32 GB RAM or more recommended; the LTX-2 model
    files (tens of GB) download on the first conversion. LTX-2 models: LTX-2 Community License
    (Lightricks). Each LoRA keeps its own licence.
  - Restoration Studio 2.0 (RESTORATION STUDIO section and window). Each video is measured first, then:
      Smart deinterlacing   the fields themselves are measured (FFmpeg idet on three samples):
                            progressive, interlaced (top / bottom field first), telecine or mixed -
                            a progressive video wrongly flagged as interlaced is no longer deinterlaced.
      Auto IVTC             telecine (3:2 pull-down) sources get back their film frames at 23.976 fps
                            (field matching + decimation) instead of being deinterlaced.
      Frame repair          dust-like spots as before, and now whole damaged frames (a frame that
                            differs from both neighbours while they agree) rebuilt from its neighbours.
      Temporal deflicker    brightness flicker smoothed over a longer window.
      Chroma shift repair   the shift of the colour planes against the picture is measured on three
                            frames (edges of Cb / Cr against Y, up to 6 px) and undone.
      Film gate stabilisation   removes the weave of scanned film (fast small translations only;
                            pans and camera moves are kept).
      Grain reconstruction  the grain of the source is measured; after the clean-up a grain of the
                            same strength is rebuilt, slightly clumped, strongest in the mid-tones.
      Duplicate frame repair    isolated repeated frames (capture drops) are rebuilt by motion
                            interpolation; the frame count and the sync are kept.
      AI deblur             Restormer (MIT), tiled, on any size (AI Models > Restormer).
      Temporal consistency  the results of the AI treatments are blended along the optical flow of the
                            source where the picture did not change: less frame-to-frame flicker.
      Scene adaptive        scenes are found and each one gets its own exposure / saturation correction
                            (and a stronger denoise in dark scenes), part of the way to the video's median.
      Face tracking         with Faces (AI): each face is followed from frame to frame, its alignment
                            is steadied and its restored picture blended over time (no face flicker).
    The source presets use them (VHS, DVD, Super 8, old film, anime). The analysis results are written
    in the log of each conversion.
  - New AI models (AI Models; each one is installed inside FFmpeg Forge, in a window that shows every
    step, the download progress and the exact error; every file is checked with its SHA-256; they need
    the AI runtime, and a graphics card with CUDA is strongly recommended):
      HAT, DAT       upscaling x4 of pictures and video frames (Python / ONNX AI section of the list).
      SwinIR         real-world upscaling x4, and colour denoising at the same size.
      BasicVSR++     temporal video restoration: each frame is rebuilt from its neighbours - upscale x4,
                     and a x1 model that removes heavy compression artefacts (NTIRE 2021 winner).
      RealBasicVSR   restoration and upscale x4 of degraded videos (noise, blur, compression).
                     BasicVSR++ / RealBasicVSR appear in the Python / ONNX AI model list; the video is
                     processed in overlapping clips of 12 to 20 frames, tiled when the frames are big.
      FILM, GMFSS    frame interpolation x2: Restoration > Interpolation now offers RIFE, FILM (large
                     motion, natural footage) or GMFSS Fortuna (anime, cartoons). Scene cuts are not
                     interpolated.
      SAM 2          Forge Toolbox > "Object: remove, cut out or blur": draw a box around an object;
                     SAM 2 finds its exact outline and follows it through the video. Then:
      ProPainter     ... the object is removed from the video (filled from the other frames), or
      LaMa           ... from a picture; or cut out with transparency, blurred, pixelated, or written
                     as a mask.
      BiRefNet       Forge Toolbox > Remove the background: new model for any subject, sharp edges.
      Depth Anything V2   Forge Toolbox > Depth maps: Small, Base or Large.
    Licences: ProPainter (S-Lab 1.0) and Depth Anything V2 Base / Large (CC-BY-NC-4.0) are for
    non-commercial use only, as AI Models shows; all the others are Apache-2.0 or MIT.
    VRT, RVRT and SUPIR will follow in a next step.
  - Forge Player (Tools > Forge Player, right-click a file of the list > Play in Forge Player, or
    FFmpegForge.exe --play <files>): plays video and audio at their original quality with libmpv, the
    engine of the mpv player.
      Video   decoded by the graphics card when it can (Direct3D 11 / NVDEC, automatic and safe), drawn
              with GPU shaders (gpu-next / libplacebo on Direct3D 11): every pixel format - YUV, YUVA,
              RGB, RGBA, gray, 8, 10, 12, 16 and 32 bits - is converted on the GPU; the alpha channel
              is shown over a checkerboard (or black); HDR is tone-mapped to the display or passed to
              an HDR display; output colour depth 8 / 10 bits or 16-bit float; choice of the graphics
              card, and "Run FFmpeg Forge on the high-performance graphics card" for laptops (Windows'
              graphics preference). Quality: Fast, Balanced or High quality (mpv's high-quality
              scaling profile).
      Audio   WASAPI (the Windows audio interface that replaced DirectSound), output device list
              detected automatically (internal sound card, USB, HDMI, Bluetooth...), exclusive mode for
              bit-perfect playback at the original sample rate and depth, Dolby / DTS passthrough to
              an AV receiver, volume up to 150 %.
      Window  queue (drag and drop files or folders, M3U / M3U8 / PLS lists), seek bar with the cached
              part, speed 0.25x to 4x with the pitch kept, audio track and subtitle choice (and
              external subtitle files), screenshot at the original resolution (PNG, 16 bits when the
              video has more than 8), full screen, and an Information panel: decoder (graphics card
              or processor), pixel format and depth, colour matrix, range, primaries, transfer, HDR
              peak, frame rate, dropped frames, audio source and output formats, device.
      Keys    Space play / pause, Left / Right 5 s, Ctrl+Left / Right 1 min, . and , frame step,
              Up / Down volume, M mute, [ ] speed, Backspace normal speed, F or Enter full screen,
              Esc leave full screen, S screenshot, P panel, I statistics, O open, Page Up / Down
              previous / next file.
  - Forge Player, audio effects (Audio tab), applied live while playing:
      Equalizer   graphic equalizer with 12, 16 or 32 bands (25 Hz to 16 kHz), drag the bands
                  (double-click = 0 dB), 16 presets (bass boost, vocal, rock, classical, laptop
                  speakers, loudness...), preamp, safety limiter. Moving a band does not interrupt
                  the sound.
      Compressor  threshold, ratio, attack, release, make-up gain, knee, with presets (gentle,
                  voice / podcast, broadcast, night mode).
      Pitch       -12 to +12 semitones without changing the speed (Rubber Band); the speed button
                  changes the speed without changing the pitch.
      Export      "Export to WAV with these effects": the audio of the file being played, through the
                  same equalizer, compressor and pitch (FFmpeg), as a 24-bit WAV.
      With every effect off, the decoded audio reaches the output unchanged (bit-perfect in
      exclusive mode).
  - Forge Player, online TV and radio (Add > Online TV and radio):
      TV channels  the public lists of the iptv-org project, by country (60 countries) or by
                   category (news, sports, kids, music, movies...), or all of them.
      Web radio    search of the radio-browser.info directory by name, country and genre.
      URL          any stream (HTTP(S), HLS .m3u8, DASH, RTSP, RTMP, UDP / RTP, SRT) or playlist.
      Search inside a list, double-click to play, select several to add them to the queue.
      FFmpeg Forge hosts no stream: channels may be offline or limited to their country.
  - Forge Player, playlists: M3U, M3U8 (extended, with the IPTV names and groups), PLS, ASX and XSPF,
    from a file or a URL (Add > Playlist, Add > Stream or playlist URL, or drag and drop); an HLS
    .m3u8 stream is played as a stream. "Save the queue as M3U" keeps the titles.
  - Record an audio input (Tools > Record an audio input, or Forge Player > Audio): microphone, line
    in, USB audio interface, "Stereo Mix"... The inputs Windows has are listed automatically
    (DirectShow, through FFmpeg). WAV 16-bit, 24-bit or 32-bit float, 44.1 to 192 kHz, mono or
    stereo, RF64 above 4 GB, peak and loudness meter; the file is written while recording.
  - Download a video (Tools > Download a video): paste a link of YouTube or of one of the other sites
    yt-dlp supports, click Analyse, choose, click Download. yt-dlp (Unlicense) and Deno (MIT, the
    JavaScript runtime yt-dlp needs for YouTube) are installed once into Tools\yt-dlp, inside the
    window with a progress bar (asked the first time, or AI Models > yt-dlp + Deno; official GitHub
    releases, SHA-256 checked; native ARM64 builds on Windows on ARM). If it fails, the reason is
    shown in the window log (no connection, proxy or firewall, antivirus quarantine...). The video is always downloaded at the best quality the site offers (or the
    source format you pick: resolution, frame rate, codec, HDR), then:
      Original codec   exact copy of what the site sends, no re-encoding: no loss at all.
      Resolution       Original, a preset (360p to 16K, vertical) or any custom width x height - no
                       upper limit in FFmpeg Forge; the only limits are those of the codec itself
                       (for example H.264 / H.265 16384, NVENC H.264 4096, SVT-AV1 16384 x 8704),
                       shown before you start. FFV1, ProRes, DNxHR and VP9 have no practical limit.
                       The video always comes out at exactly the size chosen (checked after the
                       encoding): black bars if the shape of the source differs (no distortion),
                       fill and crop the edges, or stretch. Lanczos, Spline, Bicubic or Nearest
                       (pixel art). Any odd size is kept with H.264, H.265, VP9 and FFV1 (stored in
                       4:4:4) and ProRes 4444 XQ; the other codecs need an even width / height and
                       say so before you start.
      Video codec      H.264, H.265 8 / 10-bit, AV1 (SVT-AV1), VP9, ProRes 422 HQ, ProRes 4444 XQ,
                       DNxHR HQX, FFV1, and the NVIDIA NVENC, Intel Quick Sync and AMD AMF encoders.
                       Codecs missing from the FFmpeg build are greyed (the ARM64 FFmpeg has no VP9).
      Quality          Lossless (H.264 / H.265 / VP9 lossless modes and FFV1: the decoded picture is
                       kept bit for bit - checked), visually lossless, high or standard.
      HDR              kept with the 10-bit codecs (PQ or HLG tags), else tone-mapped to SDR.
      Audio            original (exact copy; converted only if the container cannot hold it), AAC
                       320 kb/s, Opus 256 kb/s, FLAC, PCM 24-bit or none. MKV, MP4, MOV or WebM.
    Changing the resolution always means re-encoding, and upscaling cannot add detail that is not in
    the source: tick "Add the file to the conversion list" to send it to the AI upscalers. Forge Player
    also plays these links (Add > YouTube or other video site link) once yt-dlp is installed.
    Download only videos you own or have the right to download; the terms of YouTube and of other sites
    may forbid downloading.
  - ForgeDownloader.exe (next to FFmpegForge.exe): the same Download a video window as its own
    program, for those who prefer to start it on its own (pin it to the taskbar or the Start menu).
    ForgeDownloader.exe [link] opens it with that link. It uses the FFmpeg, the engine, the settings
    and the yt-dlp of this folder, so keep it next to FFmpegForge.exe. FFmpegForge.exe --download does
    the same. The option of the Tools menu is unchanged.
  - FFmpeg updated from 9.0.2 to 9.1 (gyan.dev full build, 2026-11-20), the latest release: every
    library of 9.0.2 is still there, with new ones (OpenColorIO, LCEVC decoding, ASTC, VapourSynth input).
  - The FFmpeg Forge logo is now shown on the taskbar, in Alt+Tab and on every window, sharp at every
    display scaling (the icon now has classic bitmap frames from 16 to 128 pixels and a 256-pixel frame).
    If Windows still shows the old icon of a pinned shortcut, unpin it and pin FFmpeg Forge again.
  - Not in 4.2: a Windows 32-bit (x86) package. Neither FFmpeg nor libmpv is published for 32-bit
    Windows any more by the projects whose builds FFmpeg Forge uses, and most engines of FFmpeg
    Forge (AI, NVIDIA, large files) are 64-bit only.
  - Windows 11 ARM64 package: FFmpegForge.exe runs natively on ARM processors (.NET Framework 4.8.1,
    part of Windows 11), with FFmpeg 9.1 for ARM64 (BtbN build) and libmpv for ARM64. The NVIDIA
    engines (RTX Video, OptiX, CUDA AI engines) need an NVIDIA graphics card and are only in the x64
    package.
  - libmpv needs vulkan-1.dll, which every current graphics driver installs.

NEW IN 4.1 - DEMUCS 7.1.6 DOLBY ATMOS REMIX, "AUDIO DEMUCS" IN THE EXPLORER MENU, AUDIOSR INSTALLATION FIXED
  - Demucs (Tools > Audio separation), "Remix in 7.1.6 Dolby Atmos": the stems follow a clear order of importance:
    the vocals up front (centre, louder, with presence), then the drums, the bass, the piano, the guitar, and the
    background music (other instruments) last but still clearly audible, in the rear, the sides and the heights.
    (Placement and levels changed in 2027.0, see above.)
    Measured steps: drums -1.5 dB, bass -2.5 dB, piano -3.5 dB, guitar -4.5 dB, other instruments -5.5 dB under the
    vocals. No ducking.
  - The 7.1.6 WAV is now a Dolby Atmos master file: an ADM Broadcast Wave laid out as the Dolby Atmos Master ADM
    Profile describes (the format Atmos production tools exchange): a 7.1.2 bed (L R C LFE Lss Rss Lrs Rrs Lts Rts)
    and the four other height channels (top front left / right, top rear left / right) as static objects at the
    position of those speakers, uncompressed PCM 48 kHz / 24-bit, with the ADM metadata (axml, chna) and a Dolby
    audio metadata chunk (dbmd). MediaInfo shows "ADM profile: Dolby Atmos Master" and "Dolby Atmos metadata: Yes";
    the file opens as an Atmos session in Atmos-capable tools (Dolby Atmos Renderer, DaVinci Resolve, Logic Pro,
    Nuendo, Pro Tools). It is a master: a streaming or Blu-ray delivery format (Dolby Digital Plus JOC, TrueHD
    Atmos) is encoded from it with Dolby's encoder. The MKV and one-WAV-per-channel outputs stay plain 14-channel
    7.1.6 (those containers cannot carry Atmos metadata).
  - Explorer right-click menu: "Audio Demucs - remix 7.1 / 7.1.6 Dolby Atmos..." in the "Convert with FFmpeg Forge"
    menu of videos (H.264 8-bit and 10-bit now share one entry, chosen in the small window, so the menu stays within
    the number of entries Explorer shows), and an "Audio Demucs" entry on audio files. Choose "Remix 7.1 (FLAC)" or
    "Remix 7.1.6 Dolby Atmos (ADM WAV)": a small window separates the song with Demucs and writes the remix next to
    the file, without opening FFmpeg Forge (several files are done one after the other, with one choice). Demucs
    must be installed once from AI Models. An existing menu is updated the next time FFmpeg Forge starts.
  - The 9.1.6 remix was removed. (Channels > 9.1.6 for conversions is not affected.)
  - AudioSR installation fixed: librosa 0.9.2 (required by AudioSR) needs pkg_resources, which recent setuptools no
    longer contain, so the final check of the installer always failed. The environment now keeps setuptools 80, every
    AudioSR dependency is pinned to a tested set, and the unused gradio web interface is no longer installed (smaller,
    faster). The installer shows the step that failed, and the download cache is removed at the end (about 3 GB).
  - Installers: the "if not exist ... command || goto :fail" lines were rewritten in a form that every command
    interpreter reads the same way.

NEW IN 4.1 - AI MODELS, DEMUCS 7.1 / 7.1.6 REMIX, RESTORATION STUDIO WINDOW
  - AI Models: the list no longer flickers (rows are kept; only a row whose state changes is redrawn, checked in the
    background). Installers: Windows' own curl.exe / tar.exe / certutil.exe are used by full path (a curl or tar from
    Git, MSYS or Anaconda on the PATH made some installations fail), longer download timeouts and retries for the large
    PyTorch packages, SHA-256 checks that also work in folders whose name contains parentheses, a SeedVR2 repair no
    longer stops on the existing Python environment, the QTGMC check only marks QTGMC installed when it really works,
    face restoration no longer installs a second OpenCV package, Demucs falls back to a compatible torchaudio. Engines
    that need the AI runtime install it first and then continue by themselves.
  - Fix for "installation failed" on Demucs, Whisper, faces, colorize, Real-ESRGAN, WPE, CLAP, vision and the tools
    installer (OCIO, HDR10+, DeepFilterNet, RNNoise, ExifTool): two install scripts had Unix line endings, so cmd.exe
    could not find their labels and stopped at once. All scripts are now Windows line endings and plain ASCII, and
    FFmpeg Forge also rewrites each script with Windows line endings before running it.
  - Demucs (Tools > Audio separation): 6 stems (+ guitar, piano) and two new results: "Remix in 7.1" and "Remix in
    7.1.6". The separated vocals, drums, bass, guitar, piano and other instruments are placed like a real multichannel
    mix (vocals in the centre, bass to the LFE, drums and instruments across the front and the surrounds, ambience
    and drum overheads in the six height channels, decorrelated with small delays). 7.1: FLAC, WAV or into a copy of
    the video. 7.1.6: a 14-channel WAV / MKV (order FL FR FC LFE BL BR SL SR TFL TFR TSL TSR TBL TBR) or one mono WAV
    per channel for a DAW or an Atmos renderer. It is a channel-based 7.1.6 bed, not Dolby Atmos objects.
  - Restoration Studio (Tools, left bar, or the section's button) opens its own window: kind of source, strength,
    treatments, face model, grain, Forge AutoPilot, and a before / after preview of a frame (drag the line).

NEW IN 4.1 - FORGE PIPELINE STUDIO (NODE EDITOR)
  Tools > Forge Pipeline Studio, "Pipelines" in the left bar, or SMART PROCESSING > Pipeline Studio. Every engine of
  FFmpeg Forge as nodes, connected into a graph that processes the files you add:
  - Nodes: source, FFmpeg filters (video / audio), deinterlace, denoise, scale (FSR, NIS, Anime4K… or Lanczos), black
    bars, frame rate, sharpen, 3D LUT, Color Studio (main-window grade or the node's own grade), loudness, Audio Lab,
    QTGMC, SeedVR2, Restoration Studio, AI Denoiser, AI models of the library, RIFE, AI vision (faces / plates blur,
    background, depth), VapourSynth script, Python node (your code on every frame), encoder / output.
  - Branches: an output port feeds several nodes; several Encoder nodes write several files from one decode.
  - Conditional processing: Condition nodes (height, width, frame rate, duration, interlaced, HDR, audio, codec,
    bitrate, file name) send the video to 'yes' or 'no'; Join branches merges them again.
  - FFmpeg nodes are merged into one FFmpeg pass; engine nodes write a lossless FFV1 intermediate that is cached and
    reused while nothing upstream changes (Cache point node, "Clear cache").
  - Bypass (B), groups (frames that move with their nodes), duplicate (Ctrl+D), undo, validation.
  - Workflows are JSON (.forgepipe): save, open, copy / paste as text, download from an https address or catalogue,
    and the community folder (Pipelines) to share restoration pipelines. Code nodes (Python, VapourSynth) are shown and
    must be allowed once before they run.
  - Five templates: archive restoration (QTGMC > SeedVR2 > Color Studio > RIFE > AV1), smart deinterlace (condition +
    join), master + web (two outputs), VHS restoration, HDR and SDR deliveries.
  - Command line: forge pipeline <file.forgepipe> <file…> [--trust]

NEW IN 4.1 - FORGE AUTOPILOT IN THE EXPLORER MENU
  Right-click a video > Convert with FFmpeg Forge > "Forge AutoPilot (analyse and convert)…": FFmpeg Forge opens, analyses
  the video and shows the AutoPilot report; "Apply and convert" starts the conversion with the recommended treatments.
  One video at a time (the entry is hidden when several files are selected). To keep the Explorer menu within its
  16-entry limit, ProRes 422 HQ and ProRes 4444 XQ now share one entry ("Apple ProRes 422 HQ / 4444 XQ…").
  The menu is rewritten automatically the next time FFmpeg Forge starts (if it is installed).
  A second FFmpeg Forge window no longer offers to "restore the previous session" by mistake.

NEW IN 4.1 - FORGE TOOLBOX (50 TOOLS)
  Tools > Forge Toolbox, the "Toolbox" button of the left bar, or SMART PROCESSING > Forge Toolbox. Every tool works
  on the files you add (or the queue), shows its log and preview, and its results can be sent to the queue.
  Analyse & cut       1 black bars removed automatically, 2 scene detection (CSV, EDL, picture of each scene),
                      3 split at scene changes (lossless or frame accurate), 4 silent passages (list or removed),
                      5 duplicate frames removed (variable frame rate or compact).
  AI vision           6 smart reframing that follows the subject, 7 horizontal -> vertical (AI crop or blurred
                      background), 8 faces blurred, 9 licence plates blurred, 10 object tracking (CSRT), 11 background
                      removal (Robust Video Matting / DeepLabV3), 12 chroma key with live preview, 13 Depth Anything maps.
  3D & VR             14 2D -> 3D (experimental, from depth maps), 15 VR 180 / 360 projections (v360),
                      16 SBS / Top-Bottom / anaglyph conversions (Matroska 3D flag written).
  Animations          17 optimised GIF / animated WebP / APNG, 18 stickers that fit Telegram / WhatsApp / Discord /
                      Signal limits, 19 contact sheets, 20 representative thumbnails.
  Chapters, metadata  21 smart chapters (scenes + pauses, titled from subtitles), 22 MKV / MP4 chapter editor,
                      23 metadata editor (file and track tags, dispositions, ExifTool for pictures).
  Integrations        24 MediaInfo, 25 MKVToolNix (your installation), 26 ExifTool, 27 VapourSynth scripts,
                      28 OpenImageIO, 29 camera RAW development (LibRaw / rawpy).
  Professional export 30 OpenEXR (linear) and DPX / TIFF / PNG 16-bit sequences, 31 editing proxies (ProRes Proxy,
                      DNxHR LB, H.264) in a Proxy folder.
  Sync & editing      32 external audio synced to the camera sound, 33 multi-camera sync (offsets, synced copies,
                      multiview check), 34 multitrack editor, 35 transitions, 36 keyframe animation (opacity, scale,
                      position, volume), 37 graphic mask editor (rectangles, ellipses, polygons, feather, effects).
  Performance         38 four AI models compared on the same frame, 39 CPU / GPU benchmark, 40 resumable encoding,
                      41 automatic project saving + .forgeproj projects, 42 smart cache management.
  Network, automation 43 distributed encoding over the network, 44 LAN encoding server, 45 local REST API (JSON,
                      access key), 46 Forge CLI (forge.cmd), 47 third-party plugins (plain-text plugin.ini),
                      48 preset download centre.
  Quality control     49 technical report (HTML / JSON), 50 broadcast compliance check (EBU R128, ATSC A/85, ARIB,
                      OP-59, streaming): PASS / WARNING / FAIL.
  SMART PROCESSING (main window, VIDEO): black bars, duplicate frames and resumable encoding applied to the whole queue.
  After an unexpected close, FFmpeg Forge offers to restore the queue and the settings.
  New in AI Models: Vision tools, MediaInfo / OpenImageIO / RAW, ExifTool.

NEW IN 4.1 - COLOR STUDIO, HDR TOOLS, AUDIO LAB
  Color Studio (VIDEO > COLOR GRADING > Open Color Studio, or Tools)
  - Color Wheels: Lift, Gamma, Gain and Offset (colour + master level), saturation, contrast, temperature.
  - RGB curves (master, red, green, blue) and HSL curves: hue / saturation / lightness of reds, yellows,
    greens, cyans, blues or magentas only.
  - LUT Studio: import a 3D LUT (.cube, .3dl, .dat, .m3d, .csp), preview it, and "Export as LUT" bakes
    the whole grade into a 64-point .cube for Resolve, Premiere, OBS...
  - Colour management (Rec.709, sRGB, Display P3, Rec.2020, PQ / HDR10, HLG; HDR to SDR tone mapped),
    ACES (grade in ACEScct, ACES RRT + Rec.709 ODT: built in, or the official transforms of the
    OpenColorIO ACES studio config) and any OpenColorIO config (input space -> output space or
    display / view, baked into a 65-point LUT).
  - Auto Color Match: the colours of a video (or of every video of the list: "Match all videos to...")
    are matched to a reference video or picture (Lab mean / contrast transfer, as a LUT).
  - Scopes of the graded frame: waveform in % or in nits (log scale, 0.1 - 10 000 nits), RGB parade,
    vectorscope, histogram; overlays: false colour (exposure zones) and gamut warning (colours that
    Rec.709 cannot show, or clipped channels).
  - Four grades A-D: compare the original and a grade (A/B curtain), grade A and the current one, or
    all four side by side on the same frame before the encode. "Grade used" picks the one exported.
  - HDR: MaxCLL / MaxFALL measured in nits on 60 frames, written into H.265 encodes when you want.
  HDR10+ / Dolby Vision tools (Tools, or COLOR GRADING)
  - Dolby Vision (dovi_tool, bundled): RPU summary + plot, extract the RPU, convert profile 7 to 8.1,
    inject an RPU, remove Dolby Vision. HDR10+ (hdr10plus_tool, AI Models): summary + plot, extract /
    inject the JSON metadata, remove HDR10+. The result is a new MKV with every other track kept.
  Audio Lab (AUDIO > AUDIO LAB, Tools > Audio Lab)
  - Noise reduction: FFmpeg spectral denoise, RNNoise (FFmpeg arnndn + three models) or DeepFilterNet
    (AI dialogue clean-up). Dereverberation (WPE), declip (repairs saturation), declick and crackle,
    vinyl restoration (rumble, clicks, crackle, hiss), multiband compressor (gentle / broadcast / loud),
    AudioSR (AI super-resolution to 48 kHz, general or speech model).
  - AI upmix: Demucs separates vocals, drums, bass and other instruments; FFmpeg Forge places them in
    5.1, 7.1, 5.1.4 or 7.1.4 (vocals in the centre, drums / instruments across the front and the
    surrounds, bass in the LFE, diffuse instruments in the heights) instead of guessing from the stereo.
  - Audio Lab window: graphic parametric EQ (up to 12 bands over the file's spectrum, presets),
    interactive spectrogram (zoom, pan, time / frequency read-out), phase analysis (goniometer,
    correlation over time, L/R balance, mono-compatibility warning) and CLAP content classification
    (speech, music, singing, applause, wind, hum... every 10 s) with suggested treatments.
  - Whisper (subtitles) and Demucs (stems) stay in the Tools menu and the Audio Lab section.
  New in AI Models: OpenColorIO, HDR10+ tool, DeepFilterNet, RNNoise models, Dereverberation (WPE),
  AudioSR and CLAP.

NEW IN 4.1 - FORGE AUTOPILOT, RESTORATION STUDIO, AI MODEL MANAGER, CLASSIC INTERFACE
  Classic interface by default
  - FFmpeg Forge opens again with the interface used before the 4.1 redesign (graphite theme, top
    header, no sidebar). The new 4.1 design stays available: Tools > "Switch to the new 4.1 interface"
    (and back with Settings > "Switch to the classic interface"); FFmpeg Forge restarts.
  - Classic header: AutoPilot, AI Models, Studio / Simple mode and FFmpeg location buttons.
  Forge AutoPilot (header button, Tools menu, Restoration Studio, or "Open AutoPilot when I add one video")
  - Measures the selected video: digital noise, blur, compression artefacts, camera shake, colour
    defects, flicker, interlacing and black & white (FFmpeg idet / blurdetect / blockdetect /
    signalstats plus FFmpeg Forge's own noise, flicker and motion analysis of a few seconds).
  - Shows the diagnosis (0-100 bars), guesses the source type and proposes the pipeline:
    deinterlacing (QTGMC or bwdif), clean-up, SeedVR2 or FSR upscale to the target resolution,
    colour correction, optional colorization and RIFE interpolation, HEVC 10-bit encoding and the
    final quality check. Untick any step, then "Apply to the settings" or "Apply and convert".
  Restoration Studio (VIDEO > RESTORATION STUDIO)
  - Source type: VHS / analogue tape, DVD, Super 8, old film, anime, smartphone, heavily compressed,
    Automatic (AutoPilot) or Custom; strength Light / Balanced / Strong. Each source type ticks the
    right treatments; change any of them.
  - FFmpeg treatments (no install needed): dust and scratches, damaged frames (temporal spot removal
    that leaves moving detail alone), compression artefacts (deblock / fspp), flicker (deflicker),
    VHS defects (head-switching noise, chroma noise and colour bleeding, chroma delay), chromatic
    aberration, moiré (fftdnoiz), smart stabilisation (two-pass libvidstab: motion measured first),
    banding (deband), noise (hqdn3d), colour correction (white balance + levels), film grain
    (preserve, fine or 35 mm, added after the upscale).
  - AI treatments (AI Models): faces with CodeFormer or GFPGAN v1.4 (facexlib detection), colorization
    of black & white films (ECCV16), RIFE frame interpolation x2.
  - Order: deinterlacing -> Restoration Studio clean-up -> AI engines / upscalers -> faces /
    colorization -> RIFE -> encoding (+ grain). With AI engines the clean-up is written first to a
    lossless temporary file; without them it runs in the same FFmpeg pass.
  AI Model Manager (header button, Tools menu)
  - One list with the state and size of every optional engine: AI runtime + AI Denoiser, SeedVR2,
    RazorNext, VisionNext, OptiPulsar, Kandinsky, LTX 2.5, QTGMC, RIFE, Demucs, Whisper, CodeFormer,
    GFPGAN, Colorization, Real-ESRGAN. Install opens the readable installer script in a console
    window; Uninstall deletes the engine's files after confirmation.
  - New tools: Tools > Audio separation (Demucs: vocals + instrumental, or 4 stems, WAV next to the
    file) and Tools > Transcription to subtitles (Whisper: .srt next to the file, language detection
    or translation to English).
  - Real-ESRGAN x4plus / anime 6B are added to the Python / ONNX AI section.
  - Licences: CodeFormer is for non-commercial use only (S-Lab License 1.0); the others are MIT /
    Apache-2.0 / BSD.

NEW IN 4.1 - NEW INTERFACE, AVISYNTH, NEW EXPLORER FORMATS, 32K PICTURES, IMAGE SEQUENCES
  New interface
  - Midnight blue design with a navigation bar on the left: Convert, Compress (Optimized compression),
    Edit Video (timeline), Edit Audio, Extract (audio, PNG / JPG frames, subtitles), Merge / Cut
    (lossless tools), Batch Processing (folders, watch folders, report), Tools, Settings (FFmpeg
    location, Simple mode, advanced video settings, Explorer menu) and About.
  - Banner with the workflow (Decode > Denoise > Deblur > Upscale > HDR > Encode) and the FFmpeg status;
    "Add files" split button (files, videos, audio, pictures, folder, disc); new drop zone with Video /
    Audio / Image / More tiles; "Optimized compression" switch; VIDEO SETTINGS shows codec, quality and
    bitrate, the other settings are under "Advanced settings" (remembered); new blue play logo.
  - Every feature of 4.0 / 4.1 is unchanged; Simple / Studio mode moved to Settings. (Optional design:
    see "Classic interface by default" above.)
  AviSynth (VIDEO > AVISYNTH section)
  - "Import .avs..." loads your AviSynth script; with "Apply an AviSynth script to the videos" ticked,
    every video of the list is read through it when you click Convert (or export a sequence).
  - Write %SOURCE% where the file path goes, e.g. LWLibavVideoSource("%SOURCE%"), or leave it out:
    FFmpeg Forge then opens each file first (LWLibav, FFMS2 or DirectShow) and your script continues
    from it. The sound (chapters, metadata) comes from the original file unless you choose the script's.
  - "Test on the selected video" shows what the script produces (size, frame rate, duration).
  - Needs AviSynth+ 64-bit installed (not included; "Get AviSynth+" opens its official releases page)
    and the plugins your script uses. The picture of the script is always re-encoded.
  Explorer menu (Convert with FFmpeg Forge) - new video formats
  - AV1 10-bit (SVT-AV1, best quality), H.263 (SQCIF to 16CIF), HEVC 4:2:2 / 4:4:4 10-bit lossless
    (x265), Avid DNxHD 10-bit (720p / 1080p), Avid DNxHR HQX 10-bit and DNxHR 444 10-bit, HuffYUV and
    MagicYUV lossless (AVI, PCM sound), next to FFV1 in "Lossless - FFV1 / HuffYUV / MagicYUV".
  - "Image sequence - PNG / JPG": every frame of the video as numbered PNG (lossless) or JPG (best
    quality) pictures in a new folder next to the video, at the chosen resolution and model.
  - Explorer shows about 16 entries per menu: related codecs are grouped (HEVC, Avid, lossless, image
    sequence) and chosen in a first small window. These CPU encoders keep the libplacebo / FSR models.
  32K (30720 x 17280)
  - New resolution for PNG pictures (8 / 16-bit) and PNG sequences. FFmpeg cannot hold a frame above
    about 268 megapixels, so the picture is rendered at 16K with the chosen model, then enlarged x2
    (Catmull-Rom) and written straight into the 32K PNG, row by row (low memory). Without a Vulkan GPU
    the 16K render uses FFmpeg's CPU Lanczos scaler.
  - A 32K video file is not possible: no FFmpeg encoder accepts a frame that large (22K ProRes is the
    largest). For moving pictures at 32K use the PNG sequence.

NEW IN 4.1 - TIMELINE, TIMECODE, SUBTITLES, BROADCAST PROFILES, SIMPLE / STUDIO, NODE VIEW
  Timeline (Tools > Timeline, or right-click a video > Timeline / In-Out points)
  - Frame-accurate navigation before the export: click or drag the timeline, one frame or one second
    back / forward (arrow keys, Shift+arrows), frame number and source timecode.
  - In / Out points (I / O keys): "Use In / Out for this file" limits the export of this file to that
    part; the Time column of the list shows it.
  - "Test the settings on this frame": the current settings (filters, deinterlacing, Scale / FSR,
    NVIDIA RTX Video...) applied to the frame, side by side or with the curtain. The AI engines
    (SeedVR2, OptiX, AI denoiser, Kandinsky...) are seen in the live preview during the export.
  Timecode, metadata, audio, subtitles
  - TIMECODE & METADATA section: keep the source timecode, set a start timecode (HH:MM:SS:FF,
    ; for drop-frame) or remove it (MOV, MP4, MXF, MKV); title, author / artist, copyright, comment.
  - AUDIO SETTINGS > Channel routing: a matrix (output channels x source channels, with gains) added
    as a "pan" audio filter; 5.1 / 7.1 to stereo starts from the standard downmix.
  - VIDEO SETTINGS > Burn subtitles: subtitle track 1-4 of the file or an external SRT / ASS / WebVTT
    file drawn into the picture (text subtitles; Blu-ray / DVD picture subtitles cannot be burned).
  - Tools > Subtitle tools: convert SRT / ASS / WebVTT; extract a subtitle track from a video to a
    file (DVB teletext included, choose the page); add a subtitle file to an MP4 / MOV / MKV / WEBM
    video without re-encoding, with its language.
  Broadcast delivery
  - New formats: MXF OP1a - Sony XDCAM HD422 (MPEG-2 4:2:2 50 Mb/s CBR, 1920x1080), MXF OP1a -
    Avid DNxHR HQX (10-bit), MXF OP-Atom - Avid DNxHR HQ (video only, for Avid Media Composer).
  - AUDIO SETTINGS > Loudness target: Streaming (-16 LUFS, one pass), EBU R128 broadcast (-23 LUFS,
    -1 dBTP) or ATSC A/85 (-24 LKFS, -2 dBTP): the loudness of each file is measured first, then
    corrected linearly (no compression) to the exact target. Needs "Normalize loudness" ticked.
  Interface
  - Simple mode (Settings in the navigation bar): Simple shows only the output format, codec,
    quality / bitrate, resolution, upscaler (Scale), audio codec and destination; Studio shows
    everything. The choice is remembered.
  - FILTERS > Node view of the filter graph (also Tools > Filter graph): the video and audio chains as
    connected nodes (SOURCE -> filters -> ENCODER); drag to reorder, double-click to edit,
    right-click to enable / disable / delete; the resulting -vf / -af chains are shown below.

NEW IN 4.0 - QUALITY CONTROL, SCOPES, LOSSLESS TOOLS, WATCH FOLDERS, ADVANCED QUEUE
  Quality control
  - "Quality check after export (VMAF, PSNR, SSIM)" (VIDEO SETTINGS): after each video export the
    converted file is compared with its source; the scores and a plain-language verdict appear in
    the log and in the list. VMAF 95+ = no visible loss, PSNR "inf" = identical, SSIM 1 = identical.
    The output is compared at the source size. Off by default (takes about as long as playing the
    video, on the CPU). Not run when the frame rate, the rotation or FSR 3 changes the frames.
  - Scopes in the preview window ("Scopes" button): luma waveform (0-100 %), vectorscope with the
    75 % colour-bar targets and the skin-tone line, RGB histogram, and the share of pixels at the
    0 % / 100 % limits.
  - "Curtain" button in the preview: one picture with a vertical line to drag with the mouse, the
    original on the left of the line, the output on the right, at the same place pixel for pixel.
  Editing and post-production
  - Tools > Lossless cut / merge / crop: the streams are copied, no re-encoding, no quality loss.
    Cut: start / end times; the cut starts on the key frame at or before the start (shown before
    cutting). Merge: files with the same codecs, size and frame rate, in the chosen order. Crop:
    H.264 / H.265 only, written in the bitstream headers (players crop on display).
  Automation and queue
  - Tools > Watch folders: each new video or picture dropped into a watched folder is converted
    automatically with an Explorer-menu preset (codec / format, resolution, upscaling model), into
    "Converted" inside the folder or an output folder of your choice. Runs while FFmpeg Forge is open.
  - Queue: new columns Output (format, codec, real size once written), FPS (encoding speed) and
    Left / size (time left and estimated final size; after a quality check: the VMAF score).
    Drag files up and down to change the order, even during a conversion (right-click: Move to top /
    up / down / bottom). "Pause" finishes the current file and waits; "Resume" goes on.
  - Right-click > "Use the current settings for the selected files": these files keep their own
    settings (format, codec, filters, AI...), marked with a star; "Back to the common settings".
  - "Save report..." (activity log): every file with its status, output, quality scores and error
    messages, then the whole log, in a text file.
  - Status bar: live CPU, GPU, video memory and RAM load (NVIDIA: nvidia-smi; other GPUs: Windows
    counters).
  Ergonomics
  - Ctrl+F (or Tools > Search): type a setting, an FFmpeg filter or an option (crf, preset, deband,
    loudnorm, denoise, hdr...) to go to it or add the filter.
  - Hover help on the main settings: what each one changes (quality, speed, video memory).
  - The toolbar's "Show command" moved into the new Tools menu.

NEW IN 3.0.1.6 - NVIDIA RTX VIDEO SUPER RESOLUTION IN THE EXPLORER MENU
  "NVIDIA RTX Video Super Resolution (AI, RTX GPU)" is now in the list of upscaling models of the
  Explorer menu, for videos and pictures, up to 8K. It is the RTX Video engine already built into
  FFmpeg Forge (ForgeRTX.exe, NVIDIA driver): the frames are enlarged by NVIDIA's AI upscaler to the
  chosen resolution, then encoded by the GPU encoder with no quality loss (lossless with NVENC).
  Needs an NVIDIA RTX GPU (RTX 20 series or newer) and an up-to-date NVIDIA driver; "RTX Video
  Enhancement" can be left on in the NVIDIA app.
  - "NVIDIA RTX TrueHDR (SDR -> HDR10) + RTX Video SR": the same AI upscaling plus NVIDIA's SDR to
    HDR10 conversion (PQ, BT.2020, 10-bit). Offered for the 10-bit codecs: H.265 10-bit, H.266,
    ProRes 422 HQ / 4444 XQ, FFV1. Play the result on an HDR screen.
  - "NVIDIA DLSS Super Resolution (NGX AI)": appears in the list only when the FFmpeg used by FFmpeg
    Forge has NVIDIA's NGX filter (isr_cuda / dlpp_drv_cuda), like the DLSS option of the main
    window. The bundled FFmpeg build does not include it.
  - Fixed: RTX TrueHDR with a 10-bit codec (for example H.265 10-bit with libx265, or H.266) wrote an
    invalid pixel format and failed; this also affected the main window.

NEW IN 3.0.1.5 - UPSCALING MODELS, NO QUALITY LOSS, VIDEOS AND PICTURES ONLY
  Right-click a video or a picture > "Convert with FFmpeg Forge" > codec or format > resolution,
  then a second small window lists the upscaling models; the export starts as soon as one is chosen.
  - FSR 1 (AMD FidelityFX Super Resolution), FSR 2 (temporal upscaling, videos), FSR 3 (temporal
    upscaling + frame generation x2, videos; the frame generation runs on the CPU), NIS (NVIDIA
    Image Scaling), SGSR (Snapdragon Game Super Resolution), Anime4K, EWA Lanczos Sharp, Lanczos,
    Spline, Bicubic, Nearest neighbor: open-source implementations, run on the GPU (libplacebo,
    Vulkan). FSR 2 / FSR 3 need the motion of a video, so they are offered for videos only.
  - SeedVR2 1.4B (AI restoration, up to 4K): a 6-block distillation of SeedVR2 7B Sharp by
    lvladikov (Apache-2.0, 2.9 GB, FP16), downloaded from Hugging Face on first use. Videos are
    exported directly: FFmpeg makes a lossless copy SeedVR2 can read, then SeedVR2's restored frames
    go straight into the final lossless GPU encode (no picture files, no intermediate video).
    Needs an NVIDIA GPU (CUDA) and SeedVR2: if it is not installed yet, the Explorer menu offers to
    install it on first use (about 4 GB, console window), then starts the conversion. The 1.4B model was trained and evaluated on still pictures: on videos, check a short
    clip first (fine detail can flicker from frame to frame). Full log of the last run:
    %TEMP%\FFmpegForge-SeedVR2-last.log
  - The model is used for enlargements; reductions use EWA Lanczos. "Original size" has no model
    step. The output name shows the model, e.g. "clip (4K UHD, H.265 10-bit, NIS).mp4".
  - No quality loss: H.264 and H.265 (8 and 10-bit) are encoded mathematically lossless with NVIDIA
    NVENC (AMD, Intel and Vulkan Video have no lossless mode: they are used at their best quality,
    QP 0 / 1). FFV1, PNG 8 / 16-bit and WEBP (now lossless) are lossless. Formats with no lossless
    mode use their best quality: Apple ProRes 422 HQ / 4444 XQ, H.266 (QP 0), JPEG (q 1, 4:4:4),
    AVIF and WEBM (QP 0). HEIC is lossless with NVENC. Audio is lossless too: ALAC in MP4 / MOV,
    FLAC in MKV, PCM 24-bit with ProRes (WEBM only allows Opus: 510 kb/s). GIF keeps 256 colours.
    Lossless files are very large (several GB per minute in 4K). Lossless H.264 uses the
    High 4:4:4 Predictive profile, which some players and TVs cannot play: H.265 lossless plays
    in more places.
  - "Web & sharing...": MP4 / MKV / MOV H.264 lossless, MP4 H.265 lossless, WEBM best quality, GIF.
    "MP4 compressed for sharing" was removed.
  - The Explorer menu is now for videos and pictures only: the audio menu and "Audio only..." were
    removed. Audio files are converted in FFmpeg Forge itself.
  - The progress window closes by itself when every file is converted ("Close when finished"
    removed). It stays open when a conversion fails, to show the reason.

NEW IN 3.0.1.5 - SIDE-BY-SIDE PREVIEW
  The film-strip live preview is replaced by a plain preview window: the original picture on the
  left, the output on the right, side by side, with the progress, timecode and time left on top.
  It opens as soon as an export starts (option "Preview while exporting", VIDEO SETTINGS, on by
  default). Videos: refreshed about once per second of video; the window closes by itself at the
  end. Pictures (new): the original at once, the converted picture as soon as it is written; the
  window stays open to compare.

NEW IN 3.0.1.4 - GPU-ONLY QUICK CONVERT AND "UNINSTALL" ENTRY
  - Videos and pictures converted from the Explorer menu are processed on the GPU only, with no
    CPU fallback: resizing with libplacebo (FSR 1 for enlargements, EWA Lanczos for reductions)
    and encoding with the GPU video encoder, chosen automatically in this order: NVIDIA NVENC,
    AMD AMF, Intel Quick Sync, Vulkan Video.
  - GPU encoders used: H.264 / H.265 8-bit and 10-bit (NVENC, AMF, Quick Sync, Vulkan Video),
    ProRes 422 HQ / 4444 XQ and FFV1 (Vulkan compute, FFmpeg 9), AVIF (AV1 encoder), HEIC (HEVC
    encoder), WEBM (VP9 on Intel Quick Sync, otherwise AV1).
  - When no suitable GPU encoder is found, the conversion stops with a message saying what is
    needed, instead of switching to the CPU.
  - Requirements: an up-to-date graphics driver with Vulkan 1.3. H.264 10-bit needs an NVIDIA
    RTX 50 series card. AVIF needs an AV1 encoder (NVIDIA RTX 40 or newer, AMD RX 7000 or newer,
    Intel Arc). ProRes and FFV1 need Vulkan compute support.
  - No GPU encoder exists for H.266, PNG, JPEG, WEBP pictures or GIF: these are resized on the
    GPU, then the file is written by FFmpeg's own encoder (GIF keeps its palette processing).
    Audio is never encoded on a GPU.
  - The codecs and picture formats are now direct entries of the menu; clicking one opens a small
    window to choose the resolution (Original size, 720p ... 22K). Windows shows at most about 16
    entries per Explorer menu, submenus included: the former codec > resolution submenus went over
    that limit and hid ProRes, FFV1 and other entries. When several files are selected, the
    resolution is asked once for all of them. "Web & sharing..." and "Audio only..." work the same.
  - New "Uninstall" entry at the bottom of each "Convert with FFmpeg Forge" submenu: it removes the
    Explorer menu. "Explorer right-click menu" in FFmpeg Forge (DESTINATION section) unticks itself
    automatically; tick it again to bring the menu back.

NEW IN 3.0.1.4 - PICTURE FORMATS AND RESOLUTIONS IN THE EXPLORER MENU
  Right-click a picture > "Convert with FFmpeg Forge" > format, then choose the resolution.
  - Formats: PNG 8-bit, PNG 16-bit (48-bit RGB / 64-bit RGBA), JPEG, AVIF, WEBP, HEIC.
    Transparency is kept by PNG and WEBP.
  - Resolutions: original size, 720p, 1080p, 4K UHD, 8K, 16K and, with PNG, JPEG and AVIF,
    22K. WEBP stops at 16K (16383 px limit of the format), HEIC at 16K.
  - Pictures are fitted inside the frame without black bars (a 3:2 photo in 4K becomes
    3240 x 2160). Enlargements use FSR 1 on the GPU, with stronger sharpening from 4K up, like
    the videos.
  - JPEG, WEBP and AVIF at quality 95, JPEG with full 4:4:4 colour; HEIC is HEVC (Main profile).
  - HEIC files are written by FFmpeg Forge itself (FFmpeg has no HEIC writer). Windows needs the
    "HEIF Image Extensions" and "HEVC Video Extensions" from the Microsoft Store to show them;
    very large HEIC pictures (8K and more) may not open in every viewer.

NEW IN 3.0.1.4 - MASTERING CODECS AND RESOLUTIONS IN THE EXPLORER MENU
  Right-click a video > "Convert with FFmpeg Forge" > codec, then choose the resolution.
  - Codecs: H.264 8-bit, H.264 10-bit, H.265 8-bit, H.265 10-bit, H.266 (VVC, 10-bit),
    Apple ProRes 422 HQ, Apple ProRes 4444 XQ, FFV1 (lossless).
  - Resolutions: original size, 720p, 1080p, 4K UHD (3840x2160), 8K (7680x4320),
    16K (15360x8640) and, with ProRes, 22K (21504x12096: the largest 16:9 picture FFmpeg can
    process).
  - The picture is fitted into the exact frame (black bars when the aspect ratio differs, like a
    Blu-ray). Enlargements use FSR 1 on the GPU (edge-directed upscaling + RCAS sharpening,
    stronger from 4K).
  - Quality settings for mastering: H.264 / H.265 constant quality 16 on the GPU encoder
    (NVENC preset P7 with spatial and temporal AQ), H.266 QP 22, ProRes and FFV1 at their full
    quality. Audio: AAC 320 kbps (MP4), PCM 24-bit (ProRes),
    FLAC (FFV1).
  - Output names show the choice, e.g. "clip (4K UHD, H.265 10-bit).mp4".
  - The 3.0.1.3 presets are under "Web & sharing..." and "Audio only...".
  - 8K and more need a lot of memory (16 GB of RAM or more for 16K, 32 GB or more for 22K) and
    enough video memory on the GPU; some GPU encoders stop at 8K (they then report an error). Players for H.266, 16K and 22K are still rare.

NEW IN 3.0.1.3 - QUICK CONVERT FROM THE EXPLORER RIGHT-CLICK MENU
  Convert files without opening FFmpeg Forge: tick "Explorer right-click menu" once (DESTINATION
  section), then right-click one or more video, audio or image files in Windows Explorer >
  "Convert with FFmpeg Forge" and pick a preset. A small progress window converts them one after
  the other and shows "Open folder" when it is done.
  - Video: MP4 H.264 (plays everywhere), MP4 H.265 (smaller), MP4 compressed for sharing, MKV,
    WEBM, MOV, GIF, MP3 or M4A (extract the audio).
  - Audio: MP3 320 kbps, M4A AAC 256 kbps, FLAC, WAV 16-bit, OPUS, ALAC.
  - Pictures: PNG, JPG, WEBP, AVIF.
  - "Open in FFmpeg Forge..." opens the file in the full application.
  The new files are written next to the originals (or in the destination folder chosen in
  FFmpeg Forge), as "name.ext", "name (2).ext"... never over an existing file.
  For your Windows account only, no administrator rights; untick the option (or use "Uninstall"
  in the menu) to remove it.
  On Windows 11 the entry is under "Show more options" (or Shift+F10). If you move the portable
  folder, start FFmpeg Forge once from its new place and the menu follows it.
  Command line: FFmpegForge.exe --register-shell / --unregister-shell.

NEW IN 3.0.1.2 - ABOUT WINDOW
  Click the FFmpeg Forge logo at the top left: version, copyright, licence and the notices of
  every third-party component. The same notices are in THIRD-PARTY-NOTICES.txt.

NEW IN 3.0.1.2 - SECURITY REVIEW
  - The install scripts of the optional AI engines are now plain-text files in the installers
    folder (no longer generated by the program). They download with curl.exe and tar.exe (built
    into Windows 10 / 11) instead of PowerShell, use fixed versions, and check the SHA-256 of
    release files. They need Windows 10 version 1803 or newer.
  - FFmpegForge.exe is built with the official Microsoft C# compiler (Roslyn) in deterministic
    mode: rebuilding the source gives a byte-identical file. It now carries an application manifest
    (normal user rights, no elevation) and full version information. No obfuscation, no packer.
  - ForgeRTX.exe and ForgeOptiX.exe are rebuilt reproducibly with version information and a manifest.
  - FFmpeg and dovi_tool were checked byte for byte against their official releases.
  - Windows tools (cmd, taskkill, explorer, notepad) are started by their full system path.
  - Importing a Python script or TorchScript model as your own AI model now asks for confirmation.
  - No telemetry, no personal data, no registry changes: see SECURITY.md. All features are unchanged.

NEW IN 3.0.1.2 - KANDINSKY UPSCALER
  VIDEO SETTINGS > Kandinsky Upscaler: Kandinsky 6.0 Video Super-Resolution by Kandinsky
  Lab (MIT licence), a generative video upscaler that rebuilds detail and texture.
  - Click "Install Kandinsky Upscaler" once: Python 3.12, PyTorch 2.10 CUDA 12.8, Triton for
    Windows, the official kandinsky-6-sr package and the chosen model (Hugging Face) are
    installed into Kandinsky\ next to FFmpegForge.exe (about 10 GB).
  - Model: VSR 2.0 (2 steps, recommended), VSR 1.0 (2 steps) or the VSR 1.0 teacher (slower).
  - Upscale factor x2, x2.25 or x4 (8K maximum).
  - Clip length 121, 81 or 49 frames: the video is processed in clips that overlap by
    8 frames and are cross-faded. Shorter clips and "Low VRAM" use less video memory.
  - Needs an NVIDIA GPU; 24 GB of VRAM or more is advised. Slow: about 40 s per 5 s of
    768x512 video at x2 on an H100. Runs after the denoisers and the deblurring, before the
    encode; the frame rate and the audio are kept. Videos only.

NEW IN 3.0.1.1 - MONKEY'S AUDIO (.APE) AND MLP OUTPUT
  AUDIO category, three new output formats:
  - APE - Monkey's Audio (lossless, Hi-Res). FFmpeg reads .ape but has no APE encoder
    (there is no "-c:a apes" in FFmpeg), so FFmpeg Forge decodes with FFmpeg (16 / 24-bit
    kept, any sample rate) and encodes with the official Monkey's Audio encoder MAC.exe.
    AUDIO SETTINGS > APE compression: Fast, Normal, High, Extra High (default) or Insane.
    The source tags and the cover art are written as an APEv2 tag (Cover Art (Front)).
    MAC.exe is not included: install Monkey's Audio (free, BSD licence) with "Download
    Monkey's Audio" (monkeysaudio.com). It is found automatically in Program Files, in a
    MonkeysAudio\ folder next to FFmpegForge.exe, or choose it with "Monkey's Audio encoder...".
  - MLP - Meridian Lossless Packing (raw .mlp): the DVD-Audio codec, FFmpeg's experimental
    encoder (-c:a mlp -strict experimental). 16 / 24-bit, 44.1 to 192 kHz, up to 5.1.
    Other rates and layouts are converted automatically. A raw .mlp has no tags or cover.
  - MKA - MLP in Matroska (tags + cover): the same MLP stream in a Matroska audio file,
    with the source tags and the cover art (Matroska attachment cover.jpg / cover.png).

NEW IN 3.0.1 - OPTIX DENOISER
  VIDEO SETTINGS > OptiX Denoiser: NVIDIA's OptiX AI denoiser (the denoiser of 3D renderers)
  on your NVIDIA GPU, run by ForgeOptiX.exe. The OptiX runtime is part of the NVIDIA driver:
  nothing to install. Strength 0-100 % (100 % = fully denoised; 60-80 % usually looks the
  most natural on camera footage). Runs first, before the AI Denoiser, Deblurring and the
  upscalers; the audio is kept. Videos only. See LICENSE-OptiX.txt.

NEW IN 3.0.1 - OPTIPULSAR BUILT IN, FOCUSPULSAR
  AI Upscale models: VisionNext, RazorNext and OptiPulsar. Lucid, Lucid 2 and the
  ClearMagnetar denoiser of 3.0 have been removed.
  - OptiPulsar (AI Upscale) is NERVE by Philip Hofmann (Apache-2.0). Engine "Built-in":
    click "Install OptiPulsar model..." once (Python 3.12, PyTorch CUDA and the official
    NERVE x2 / x4 weights into OptiPulsar\ next to FFmpegForge.exe, about 3 GB). No Visual
    Enhancer needed. x1 / x2 / x4 / x8, GPU (CUDA) or CPU, videos streamed with one single
    encode. Engine "Visual Enhancer" is still available (VE_CLI.exe).
  - Deblurring (FocusPulsar) runs through your Visual Enhancer installation (VE_CLI.exe):
    choose its folder once with "Visual Enhancer folder..." and download the model in
    Visual Enhancer (Models tab). FFmpeg Forge writes a Visual Enhancer preset for it; to
    use your own, export one from Visual Enhancer and save it as VE-presets\focuspulsar.json.

NEW IN 3.0 - NEW DESIGN
  New interface: graphite design with cyan / indigo accents, compact header with the
  conversion WORKFLOW (Decode, Denoise, Deblur, Upscale, HDR, Encode lit when active),
  workflow stage cards with an on / off switch in their header, new drop zone, new
  Deblurring section.

NEW IN 2.4.1 - LTX 2.5 UPSCALE (WANGP VIDEO POSTPROCESSING)
  LTX 2.5 Upscale, in VIDEO SETTINGS and IMAGE SETTINGS. It runs Lightricks' LTX-2.5
  22B model through WanGP's Video Postprocessing (github.com/deepbeepmeep/WanGP):
  - LTX 2.5 Pixel Spatial Upscaler: generative x2 upscale, stable from frame to frame.
  - LTX 2.5 Detail Refiner: rebuilds texture, edges and grain in soft or compressed
    video, x1 (detail only), x1.5 or x2, tiled up to 8K, with a style prompt.
  Memory profile (WanGP 1 to 5), attention backend and seed are adjustable.
  Click "Install WanGP (LTX 2.5)..." once: it installs the official WanGP code,
  Python 3.11 and PyTorch 2.10 CUDA 13.0 into WanGP\ next to FFmpegForge.exe (several
  GB), or choose an existing WanGP folder with "WanGP folder...". The LTX 2.5 model
  files (tens of GB) are downloaded by WanGP on the first conversion.
  Pictures are turned into a short still clip, processed, and the middle frame is
  kept. Needs an NVIDIA GPU (CUDA); 16 GB VRAM and 32 GB RAM or more recommended.

NEW IN 2.4.0 - CINEMA FILM-STRIP LIVE PREVIEW
  The live preview window opened by CONVERT has a new design: the picture runs on a
  35 mm film strip with sprocket holes, edge printing and frame numbers. The current
  frame sits in the gate with the before / after slider (or ORIGINAL and FINAL as two
  frames side by side, Space key), the previous frames slide away to the left with a
  short animation, and the header shows a REC light, the timecode, the progress and
  the remaining time of the file being converted.

NEW IN 2.3.0 - RIP DVD / BLU-RAY
  Button "Rip DVD/BD" (toolbar). Source: a disc drive, a VIDEO_TS / BDMV folder or an
  ISO image. "Read disc" lists the titles (DVD) or playlists (Blu-ray) with duration,
  chapters, audio tracks and subtitles (with their languages); the longest one is ticked.
  Tick the titles and the audio / subtitle tracks you want, then choose:
  - Format: MKV (keeps everything), MP4, MOV, WebM, or audio only (FLAC, MP3, M4A,
    WAV, MKA).
  - Video: Copy (original quality, no re-encoding), H.264, H.265 (10-bit), AV1
    (SVT-AV1), or NVIDIA NVENC H.264 / H.265 / AV1. Quality, speed, maximum resolution
    (1080p / 720p / 576p / 480p) and deinterlacing (automatic for DVDs).
  - Audio: Copy, AAC, AC-3, E-AC-3, FLAC, Opus or MP3, bitrate, downmix to stereo.
  - Subtitles: keep them (MKV), none, or burn one into the picture.
  - Chapters are kept. The ripped files can be added to the list for further
    conversion / AI upscaling (RazorNext, VisionNext...).
  Uses the FFmpeg in bin\ (dvdvideo demuxer, libbluray). Copy-protected discs
  (CSS, AACS, BD+) are not supported and are reported as such: FFmpeg Forge rips your
  own videos, home-made discs and discs without copy protection.

NEW IN 2.2.0 - RAZORNEXT (AI upscale, video and image)
  The AI UPSCALE section (formerly "Upscale VisionNext") now has a Model choice:
  VisionNext or RazorNext. RazorNext is RelayVSR (Apache-2.0), a real-world VIDEO
  super-resolution model: native x4, Wan keyframes + a fast decoder for the frames in
  between, so the detail stays stable from frame to frame. Pictures work too.
  - Built-in engine: click "Install RazorNext model..." once. Python 3.12, PyTorch 2.10
    CUDA 12.8, the RelayVSR code (github.com/kopperx/RelayVSR) and its two checkpoints
    (huggingface.co/kopper/RelayVSR) go into RazorNext\ next to FFmpegForge.exe
    (about 15 GB). Factors x1 / x2 / x3 / x4 (x1-x3 = x4 result resized down).
    NVIDIA GPU, 16-24 GB VRAM recommended; keep sources at 1080p or less.
    Triton for Windows is installed when possible (faster); otherwise exact PyTorch
    attention is used (same result, slower).
  - Visual Enhancer engine: uses VE_CLI.exe --engine razornext (x1 / x2 / x4 / x8) with a
    selectable GPU memory budget (Automatic, Unlimited, 12, 8, 6 GB).

UPSCALE VISIONNEXT (AI upscale)
  Built in, no Visual Enhancer needed: click "Install VisionNext model..." once.
  FFmpeg Forge installs VisionNext's model (VOSR 2.0, Apache-2.0), Python and PyTorch
  into VisionNext\ next to FFmpegForge.exe (about 10 GB). Tick GPU (NVIDIA CUDA, very fast)
  or CPU (slower). Videos are streamed straight to the final encoder (no picture files).
  You can also choose the "Visual Enhancer" engine to use your Visual Enhancer install.
  Options: upscale factor x1 / x2, tile size 256 / 512.
AI Denoiser models (HAT-L, DAT, SPAN): extract FFmpegForge-2.0.0-Denoiser-Models.rar here (models\ folder next to FFmpegForge.exe).

DEINTERLACING (QTGMC)
  Video settings > Deinterlacing: Off, QTGMC double rate (25i -> 50p, 29.97i -> 59.94p)
  or QTGMC same rate (25i -> 25p). Field order: Auto, or force TFF / BFF.
  Click "Install QTGMC (VapourSynth)..." once: Python 3.12, VapourSynth R81, vsjetpack
  (QTempGaussMC) and its plugins go into QTGMC\ next to FFmpegForge.exe (about 150 MB).
  Until then FFmpeg's bwdif deinterlacer is used. Only interlaced videos are processed.

SDR -> HDR (Video and Image settings)
  HDR10 (PQ, BT.2020, 10-bit) or Dolby Vision 8.1 (HDR10 base + dynamic metadata measured on every frame).
  Dolby Vision uses dovi_tool.exe (MIT licence, next to FFmpegForge.exe). Pictures: PNG 16-bit or AVIF 10-bit.
