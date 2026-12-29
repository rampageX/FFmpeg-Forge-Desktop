# FFmpeg Forge 5.0

Universal video, audio and image converter for Windows, built on FFmpeg. Free software under the GNU GPL v3.

Everything the converter could do in 4.3 is kept (see `RELEASE-NOTES-4.3.md`). The window is new.

## New interface

One interface, graphite and orange. It replaces the ones of 4.x, and there is no switch back.

- **MEDIA:** project tree and file table, viewer with playback, In / Out points and source / result comparison, waveform, RGB parade and vectorscope, timeline, and the settings in five tabs (Format, Video, Audio, Image, Filters).
- **PROCESS:** every studio and tool, in groups.
- **QC:** automatic control of a source or a finished file: decoding, lengths, black passages, frozen picture, interlacing, silence, loudness, true peak.
- **OUTPUT:** destination, timecode and metadata, trim, extra FFmpeg arguments.
- **RENDER:** the whole queue with progress and sizes, and the activity log.
- The render queue has a tick per file; **START RENDER** converts the ticked ones. Workflow presets fill in all the settings, and you can save your own.
- The start is much faster: one layout instead of hundreds, and nothing waits for the graphics card or the AI engines any more.
- Panels can be resized, and their size is kept. On a small screen the side panels get narrower and the scopes move to the QC page.
- `Ctrl+1` to `Ctrl+5` change the page, `Ctrl+F` searches the settings, space plays, `I` and `O` set In and Out, `F11` is full screen.
- The former Tools menu is in the gear, under **All tools**.

## Explorer menu

The right-click menu of Windows Explorer is redone. It replaces the cascades of 4.x.

- Six or seven plain entries with an icon: **Convert…**, **Same as last time**, **To MP4**, **To MP3**, **Enlarge or repair with AI…**, **AutoPilot…**, **Open in FFmpeg Forge**. Pictures get To JPEG and To PNG. Audio files, which had only one entry before, get To MP3, To FLAC and the surround remix.
- **Convert…** opens one window: format, size, enhancement. Every choice has a short description, and models that still have to be installed say so.
- **Same as last time** repeats your last choice without a question, and shows it in the menu.
- New everyday formats: **MP4** (H.264, plays everywhere) and **MP4 light** (H.265, about half the size). The lossless formats are still there.
- One progress window for all the selected files, with a card per file. Click a card to show the finished file, or to read why it failed.
- WebM no longer needs a graphics card with an AV1 or VP9 encoder. Opus no longer fails on mono sound.
- The Uninstall entry is gone: untick **Explorer right-click menu** on the OUTPUT page.
- Turn it on with the same box on the OUTPUT page. If it was already on, open FFmpeg Forge once and the menu is rewritten. On Windows 11 it is under **Show more options**.

## AI Models

- PyTorch is downloaded once and stored once. The AI engines now share their downloads (folder `AI-Shared`), and each engine uses the same files through NTFS hard links. Before, every engine downloaded PyTorch again and kept two copies of it.
- What earlier versions already downloaded is used again. **AI Models > Disk space…** stores the identical files of the engines already installed once, and can delete the downloads.
- Two engines need another PyTorch and download their own once: LTX 2.5 / WanGP (Python 3.11, CUDA 13) and AudioSR (Python 3.10, PyTorch 2.5).
- On a drive that is not NTFS (exFAT USB stick), PyTorch is still downloaded once, but each engine keeps its own copy.
- The list stays where you clicked when an installation starts or ends.
- Installing Demucs, yt-dlp, OpenColorIO or the AI deblur from the scripts no longer goes on with other models that were not asked for.

## Forge Studio

A multitrack editor next to the converter.

- Video and audio tracks, with pictures and sound waves inside the clips, snapping, trimming, ripple delete and transitions.
- Live preview with sound. FFmpeg renders the timeline on the fly; if the computer cannot follow, the preview size goes down by itself.
- 30 effects per clip (restoration, colour, film looks, creative, sound), shown as a graph and in the inspector. Original / render comparison in the monitor.
- Panels can be resized, moved, closed, or detached into their own window on a second screen. Four workspaces (Editing, Restoration, Colour, Sound), plus your own.
- Beginner, Advanced and Expert modes. Expert adds keyframes, scopes and the FFmpeg command.
- History with 200 steps: click a step to go back to it. `Ctrl+Z` / `Ctrl+Y`.
- `.forgeproject` files: plain JSON, automatic saving, media found again when the project folder moves. The `.forgeedit` files of 4.x open too.
- "AI on the clip": sends one clip to AutoPilot 3.0, Restoration Studio 3.0 or an upscaler, and puts the result back on the timeline when it is finished.
- Start it alone with `FFmpegForge.exe --studio [project or media]`, or let it open with the program (Workspace menu).

## Forge AutoPilot 3.0

Drop a video, press Start.

- Each scene is measured, and so are the regions of the picture: faces, texts, textures, flat areas, motion.
- The AI model is chosen by content, damage, installed models and free video memory.
- Faces are restored on their own path; texts keep the source; the background goes to super-resolution.
- The result is compared with the source. Where the model invented something, or flickers, the safe picture comes back.
- Three modes: Original fidelity, Balanced, Maximum restoration.
- Time, video memory and disk space are estimated before the start.

## Forge Restoration Studio 3.0

Ten engines, each with a strength, a real before / after preview and a report of what was found.

| Engine | What it does |
| --- | --- |
| VHS Ultimate | PAL, SECAM and NTSC tapes: fields, colour noise, drop-outs, colour shift |
| Film Restore | scratches and dust, rebuilt along the motion from the neighbouring frames |
| Face Preserve | restores faces and checks that the identity is kept (needs GFPGAN or CodeFormer) |
| Chroma AI | rebuilds colour detail guided by the luminance, corrects colour shift |
| Anti-Flicker | brightness correction, whole picture and local |
| Motion Repair | rebuilds damaged frames and blocks |
| Grain Match | measures the original grain and gives it back after the clean-up |
| DVD Remaster | MPEG-2 blocks, film cadence, shape and size |
| Anti-Halo | removes sharpening outlines |
| Texture Recovery | lifts detail that is stable over five frames, without sharpening noise |

"Chroma AI" and most engines are signal processing written for FFmpeg Forge, not neural networks. Face Preserve uses neural networks.

## Forge AI Benchmark

Compares the installed models on your own video: speed, fidelity, sharpness, stability, AI artefacts, video memory and energy (the last two on NVIDIA cards). It recommends one for your computer, and AutoPilot uses the measured speeds.

## Forge GPU Engine 2.0

- Tests what really works on your computer: CUDA, TensorRT, ROCm, DirectML, OpenVINO, Vulkan, ONNX Runtime, several cards, zero-copy.
- The PyTorch upscalers can run through ONNX Runtime, so AMD and Intel cards can use them with DirectML or OpenVINO. The engines are installed from the window, on request.
- Tiles follow the free video memory; when memory runs out, the tile gets smaller and the render goes on. Optional model compilation, with a cache.
- Zero-copy conversion: decode, scale and encode in video memory. If the card refuses a file, the processor takes over.
- ROCm is for Linux; on Windows, AMD cards use DirectML.

## Forge Smart Encode 2.0

- Give a size, a time and a quality: "2000 MB at most, less than 30 minutes, best quality".
- Compares software and hardware encoders on your video, then gives each scene its own quality. Faces and texts get more bits.
- Profiles for TV, phone, Apple, Android, console, web and archive.
- The final file is checked: decoding, number of frames, length, size, quality score.

## Forge Render Manager

- All renders in one list: progress, time left, order, priority, log.
- Each line has its own buttons: pause, cancel, remove. A render in progress can be cancelled (it stays in the list and can be started again) or removed at once. The unfinished file is deleted and the queue goes on. Several lines can be selected; right-click and Delete work too.
- The Render Queue of the main window does the same: right-click a file, **Cancel this conversion** or **Remove from list**.
- Several renders at the same time, one per graphics card when there are several.
- Night schedule. GPU load, video memory and temperature.
- After a crash or a restart, the interrupted renders are offered again. The finished stages are not done twice.
- Can share renders with other computers of the network that run FFmpeg Forge as a node.

## Forge HDR & Cinema Studio

- HDR10 / HLG to SDR with one tone mapping per scene, and SDR to HDR10.
- HDR10+ metadata computed scene by scene (`hdr10plus_tool` writes it into the video). Dolby Vision files keep using the existing `dovi_tool` functions.
- Film looks, grain, halation, gate weave.
- Scopes: monitor, waveform, RGB parade, vectorscope, histogram, false colour, skin tone, clipping.
- Digital Cinema Package: JPEG 2000 X'Y'Z' 12-bit, 24-bit sound, SMPTE, 2K or 4K, not encrypted.

## Command line

- `forge gpu`: AI engines and graphics cards that work here.
- `forge engines`: restoration engines and AI models.

## What was tested, and what was not

Tested before the release, on a computer without a graphics card: the ten engines, AutoPilot, Smart Encode with its limits, HDR conversions, HDR10+ (read back with `hdr10plus_tool`), DCP files (read back with `asdcplib` and FFmpeg), pause / crash / resume, a render sent to another node, and every window.

The new interface was also run in a Windows-compatible environment (Wine), with a real conversion by the included FFmpeg, but not yet on a real Windows PC.

Not tested on real hardware: CUDA, TensorRT, DirectML, NVENC / AMF / Quick Sync, zero-copy and several graphics cards. They fall back to the processor when they fail. A DCP should be tried on a cinema server before a screening. Please report what you see.
