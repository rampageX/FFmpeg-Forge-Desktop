# FFmpeg Forge 5.1

Universal video, audio and image converter for Windows, Linux and macOS, built on FFmpeg. Free software under the GNU GPL v3.

Everything of 5.0 is kept (see `RELEASE-NOTES-5.0.md`).

## WinkyUpscaler 2

A new AI enlargement model for videos and pictures, by Luca Castelli ([zyromay/WinkyUpscaler-2](https://github.com/zyromay/WinkyUpscaler-2), Apache-2.0).

- **Included.** It works right after the archive is extracted: no Python, no PyTorch, no download.
- **Two versions.** Detailed gives the best picture. Fast is several times faster, for videos.
- **Any DirectX 12 card** on Windows: NVIDIA, AMD or Intel. Without one, the processor is used: fine for pictures, very slow for videos.
- **Explorer menu:** right-click > FFmpeg Forge > **Convert…** or **Enlarge or repair with AI…**, tab AI, first line. Videos and pictures.
- **Main window:** section **AI Upscale**, model **WinkyUpscaler 2 Detailed** or **Fast**, ×1, ×2, ×3 or ×4. Videos and pictures.
- **Studios:** AI Benchmark, AutoPilot 3.0, Restoration Studio 3.0 and Forge Studio know it too.
- The model enlarges ×4. For a smaller factor, its ×4 result is averaged, which keeps more detail than shrinking the source first.
- At the first use of a graphics card, one tile is computed by the card and by the processor. If the two differ, the processor is used. This takes a few seconds, once.
- Videos are treated frame by frame. On soft or noisy sources, the model can add a fine grain.
- Linux and macOS: the model runs on the processor. macOS needs 13.4 or later for it.

## Steppe 2.1

A third AI model for videos and pictures, by TensorForger ([ComfyUI-Steppe](https://github.com/TensorForger/ComfyUI-Steppe), MIT).

- **Included** too: no Python, no download. Same cards as WinkyUpscaler 2.
- **Redraws natural detail** (fur, skin, fabric) in one step per doubling, without a prompt. Version: Recursive 100M with the Medium decoder.
- **Explorer menu:** tab AI, second line. **Main window:** section AI Upscale, model Steppe 2.1, ×1, ×2, ×3 or ×4.
- **Generative:** small text, small faces and repeated patterns can change.
- **Videos:** Steppe is an image model, so videos are done frame by frame. The noise it starts from stays in place, so still parts do not move. On a slow pan, the flicker measured was about the same as with WinkyUpscaler 2.
- On the processor, ×4 takes about 3 GB of memory.

## MIRNet-v2

Another AI model for videos and pictures, by Syed Waqas Zamir and co-authors ([swz30/MIRNetv2](https://github.com/swz30/MIRNetv2)). **Non-commercial use only** (Academic Public License).

- **Included** too: no Python, no download. Same cards as WinkyUpscaler 2.
- **Enlarge and clean:** smooth and faithful, good on faces, noise and compression. The authors trained it separately for ×2, ×3 and ×4, and the right version is chosen by itself.
- **Denoise:** removes camera noise at the same size.
- **Explorer menu:** tab AI, third line. **Main window:** section AI Upscale, model MIRNet-v2; ×1 is the denoiser.
- Before a render in the main window, FFmpeg Forge reminds you of the licence. AutoPilot and Restoration Studio never choose this model by themselves.
- It is heavier than WinkyUpscaler 2, because it works on the picture once enlarged. Without a graphics card, count about a minute for one 720p picture on a small processor.
- On very small or jagged sources, it can draw patterns in fine textures such as fur. WinkyUpscaler 2 Detailed is the better choice there.

## LTX 2.5 CQ Enhancer

Repairs and redraws old, blurred or low-quality videos and pictures. It uses the [CQ Video and Image Enhancer LoRAs](https://huggingface.co/CQdesign/LTX-2.5-CQ-Video-and-Image-Enhancer-LoRAs) of CQdesign on Lightricks' LTX 2.5 video model.

- **Not included: installed on request.** It runs on WanGP, like LTX 2.5 Upscale. If WanGP is already installed, nothing more to do.
- **Needs a powerful NVIDIA card:** 16 GB of video memory or more advised, 32 GB of memory and about 100 GB of free disk space. It is slow.
- **First use:** the LoRA (1.3 GB) is downloaded from the author's page and checked (SHA-256). WanGP then downloads the LTX 2.5 Dev model (tens of GB).
- **Explorer menu:** tab AI, fourth line. **Main window:** section AI Upscale, model LTX 2.5 CQ Enhancer, ×1, ×2, ×3 or ×4.
- **Same settings as the author's workflows:** version 2 of the LoRA for videos, the image LoRA for pictures, strength 1, 8 steps, no prompt.
- **Working size:** 720 lines for videos, at most 1920 pixels on the long side and about 2 megapixels for pictures (a 4:3 photo: about 1600 × 1200). The result is then resized to the size you asked for.
- **Videos** are cut at the scene changes, and each scene is processed on its own. No image is dropped or doubled. When the video memory is too small, shorter parts are tried.
- **Generative:** faces and small text can change. The colours can change too: the LoRA is made for old footage.
- **Licence:** the author of the LoRAs states none, so keep them to personal use. LTX 2.5 and WanGP have their own conditions (Tools > Model licences).

The four models run on your computer, and none of your files is sent anywhere.

## Model downloads you can follow

The first use of some models starts with a download of several GB. It is now shown while it happens, instead of a percentage that does not move:

- **What you see:** the file, the percentage, the GB received, the speed and the time left. Then "Loading the model" with the seconds, then the real progress of the conversion.
- **Where:** in the window of the Explorer menu, and in the main window (render queue, status under START RENDER, activity log). A small window at the bottom right does the same for the studios.
- **When the connection stops:** the display says for how long nothing has arrived, and asks you to check the connection after two minutes.
- **SeedVR2 videos** also show the part being computed ("part 2 of 58, encoding 3 of 12").
- Engines that are installed in a console window still show their downloads there.

## Also in 5.1

- JPEG pictures are shown again in the viewer, in the Explorer window and in the tools with a preview. They stayed black, because FFmpeg gives no picture when it is asked to start a JPEG at 0 seconds.
- AI Models lists WinkyUpscaler 2, Steppe 2.1 and MIRNet-v2 as **Included**.

## Not tested

- DirectML could not be tested on a real graphics card before this release. The calculation itself was compared with the authors' references on the processor. WinkyUpscaler 2 is the same, to the rounding. Steppe 2.1 is the same away from the borders of the picture. MIRNet-v2 differs by about 0.2 of 255 at most on real pictures.
- **LTX 2.5 CQ Enhancer has not been run with the real model**: it needs a strong NVIDIA card and tens of GB. The real WanGP code was run from the request to the saved result, with a stand-in for the network only. The rest of the path (decoding, scenes, joins, sound, encoding) was tested on Linux and with Wine. The quality of the result was not judged.
- Windows was tested with Wine, not on a real Windows PC. The macOS edition has not been run on a Mac.
