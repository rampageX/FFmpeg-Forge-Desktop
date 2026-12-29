# FFmpeg Forge 2027.0

Universal video, audio and image converter, built on FFmpeg. Free software under the GNU GPL v3.

Everything of 5.1 is kept (see `RELEASE-NOTES-5.1.md`).

## 664 AI models from OpenModelDB

The upscaling and restoration models of [openmodeldb.info](https://openmodeldb.info/) can now be used on videos and pictures.

- **Explorer:** right-click > FFmpeg Forge > **664 AI models (OpenModelDB)…**, or the **OpenModelDB** tab of the Convert window. Search by name, subject (photos, videos, anime, manga, games...) and enlargement (×1 to ×16).
- **Main window:** PROCESS > Studios > **OpenModelDB**, or the button in the Python / ONNX AI section. This window also shows the author, the licence and the description of each model, and removes the models you no longer want.
- **Nothing is bundled.** All the models together weigh about 40 GB. Each one is downloaded when you first use it, checked with its SHA-256, then kept in `models\custom\OpenModelDB`.
- **Several addresses are tried** for each model: GitHub, Hugging Face, Google Drive, MEGA, MediaFire, OneDrive, pCloud, Dropbox and the copy kept by OpenModelDB.
- **A few models must be downloaded with your browser.** Click **Download in the browser**: the program watches your Downloads folder and picks up the file. **I have the file…** does it by hand.
- **Original size** means the natural size of the model: a ×4 model gives a picture four times larger. Choose 1080p, 4K... for an exact size.
- **Videos:** single-picture models treat each frame alone. The TSCUNet and SOF-VSR models use the neighbouring frames as well.
- **Licences:** each model keeps the licence of its author, shown in the list. About 4 out of 10 are for non-commercial use only, and 27 state no licence.
- **Left out (8 of 672):** six models that create in-between frames (five CAIN, one RIFE) and two that add noise (LUD-VAE). They are not upscaling models.
- Needs the AI runtime (Python and PyTorch, about 3 GB, installed once after a question). If you already have it, its model loader is updated the first time.

## Stem Studio

Separates the voices and instruments of a song, and lets you listen while it works.

- **Open it:** PROCESS > Studios > **Stem Studio**, or right-click a sound or a video > FFmpeg Forge > **Stem Studio: voices and instruments…**
- **Three models:**
  - Vocals and instrumental: `model_bs_roformer_ep_368_sdr_12.9628.ckpt` (639 MB)
  - Male and female voices: `bs_roformer_male_female_by_aufr33_sdr_7.2889.ckpt` (527 MB)
  - Instruments, 53 stems: `mvsep_mega_model_bs_roformer_53_stems_v1.ckpt` (1.37 GB). Tick the ones you want.
- **Listening:** the part around the playhead is separated first, so you can press play before the whole song is done. **Solo** and **Mute** on every track, with a level.
- **Export:** each stem as its own file, or the mix you hear.
- An NVIDIA card is advised. For the 53 stems, 16 GB of video memory is advised. On the processor it works, but slowly.

## Demucs 7.1.6: new placement

- The **voice** is clearly in front. Behind it, in this order: **synth, strings, guitar, piano**, then the **rest of the music**.
- Levels under the voice: drums −2.5 dB, synth −3, bass −3.5, strings −4, guitar −5, piano −6, rest −7.
- Position: voice at the front; synth at the front and front heights; strings on the sides and in the heights; guitar on the sides; piano on the sides and at the rear; the rest at the rear and rear heights.
- Demucs itself does not separate synth and strings. The 53-stem model of Stem Studio does it, downloaded at the first use (1.37 GB). If it cannot run, synth and strings stay with the rest of the music.

## Photoshop filter

The FFmpeg Forge filter for Photoshop 2.1 is a separate download. This version of the program contains its engine.

## Tested, and not tested

- 108 OpenModelDB models from GitHub were downloaded, checked and run on a picture. The others use the same types of network, but their hosts could not be reached during the tests.
- The three Stem Studio models were run on the processor, and the results compared with the original code.
- The Windows program was started in a Windows-compatible environment (Wine), not on a real Windows PC, and nothing was run on a real graphics card.
- The 7.1.6 mix was measured with test sounds, not with a full Demucs separation.
- SOF-VSR models were loaded without their real weights. AniScale-2-DITN gives a poor result on noisy photos.
