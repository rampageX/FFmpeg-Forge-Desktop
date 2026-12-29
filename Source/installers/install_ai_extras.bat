@echo off
:: install_ai_extras.bat - installer shipped with FFmpeg Forge (folder installers\). Plain text: you can read it before running it.
:: FFmpeg Forge copies it into the AI runtime folder (AI-Denoiser) and runs it from AI Models with one argument:
::   demucs | whisper | faces | colorize | realesrgan | wpe | clap | vision      and the models\custom folder as second argument.
:: 4.2: srmodels (HAT, DAT, SwinIR) | vsr (BasicVSR++, RealBasicVSR) | film | gmfss | birefnet | sam2 | propainter | lama | deblur
:: Needs the AI runtime (Python 3.12 + PyTorch CUDA) installed first.
chcp 65001 >nul
title FFmpeg Forge - AI extras (%1)
setlocal
set "CURL=%SystemRoot%\System32\curl.exe"
if not exist "%CURL%" set "CURL=curl.exe"
set "TAR=%SystemRoot%\System32\tar.exe"
if not exist "%TAR%" set "TAR=tar.exe"
set "CERTUTIL=%SystemRoot%\System32\certutil.exe"
:: big PyTorch wheels on slow connections: longer timeout and retries for uv
set "UV_HTTP_TIMEOUT=600"
set "UV_HTTP_RETRIES=5"
cd /d "%~dp0"
set "WHAT=%~1"
set "MODELS=%~2"
if "%MODELS%"=="" set "MODELS=%CD%\..\models\custom"
set "W=%MODELS%\restore-weights"
:: one download cache and one Python for all the AI engines: a package (PyTorch above all) is downloaded once, and each engine
:: uses the same files through hard links. FFmpeg Forge writes FORGE_SHARED at the top of the copy it runs.
if not defined FORGE_SHARED set "FORGE_SHARED=%CD%"
set "UV_PYTHON_INSTALL_DIR=%FORGE_SHARED%\python"
set "UV_CACHE_DIR=%FORGE_SHARED%\cache"
set "UV_LINK_MODE=hardlink"
set "PY=venv\Scripts\python.exe"
set "TORCH_INDEX=https://download.pytorch.org/whl/cu128"
echo ============================================================
echo  FFmpeg Forge - AI extras: %WHAT%
echo  AI runtime: %CD%
echo ============================================================
echo.
if /i "%WHAT%"=="realesrgan" goto :realesrgan
if /i "%WHAT%"=="srmodels" goto :srmodels
if /i "%WHAT%"=="vsr" goto :vsr
if /i "%WHAT%"=="film" goto :film
if /i "%WHAT%"=="lama" goto :lama
if not exist "%PY%" (echo The AI runtime is not installed: install it first in AI Models, AI runtime.& goto :fail)
if not exist uv\uv.exe (echo uv was not found in the AI runtime folder: repair the AI runtime first.& goto :fail)
if /i "%WHAT%"=="demucs" goto :demucs
if /i "%WHAT%"=="whisper" goto :whisper
if /i "%WHAT%"=="faces" goto :faces
if /i "%WHAT%"=="colorize" goto :colorize
if /i "%WHAT%"=="wpe" goto :wpe
if /i "%WHAT%"=="clap" goto :clap
if /i "%WHAT%"=="vision" goto :vision
if /i "%WHAT%"=="gmfss" goto :gmfss
if /i "%WHAT%"=="birefnet" goto :birefnet
if /i "%WHAT%"=="sam2" goto :sam2
if /i "%WHAT%"=="propainter" goto :propainter
if /i "%WHAT%"=="deblur" goto :deblur
echo Unknown component: %WHAT%
goto :fail

:demucs
:: Demucs v4 (Meta AI, MIT). torchaudio is installed at the exact version of the installed PyTorch (CUDA build),
:: Demucs itself without its dependency pins so the CUDA PyTorch is never replaced.
for /f "usebackq delims=" %%v in (`%PY% -c "import torch;print(torch.__version__.split('+')[0])"`) do set "TV=%%v"
echo PyTorch %TV%
uv\uv.exe pip install --python %PY% --no-deps torchaudio==%TV% --index-url %TORCH_INDEX% || uv\uv.exe pip install --python %PY% --no-deps torchaudio --index-url %TORCH_INDEX% || goto :fail
uv\uv.exe pip install --python %PY% --no-deps demucs==4.0.1 openunmix==1.3.0 || goto :fail
uv\uv.exe pip install --python %PY% dora-search==0.1.12 einops julius==0.2.7 lameenc pyyaml tqdm || goto :fail
%PY% -c "import demucs.pretrained, demucs.apply; print('Demucs ready')" || goto :fail
echo The htdemucs model (about 80 MB) downloads on the first separation.
goto :done

:srmodels
:: 4.2 image / frame super-resolution and restoration models for the Python / ONNX AI library (loaded by spandrel):
::   SwinIR (Liang et al., Apache-2.0): real-world x4 (SwinIR-L GAN) and colour denoising (sigma 25), official releases.
::   HAT (Chen et al., Apache-2.0): Real_HAT_GAN_sharper x4, from the Acly/hat mirror of the authors' Google Drive files.
::   DAT (Chen et al., Apache-2.0): DAT x4; the SHA-256 is the one of the authors' file (also published by fastforks/dat).
if not exist "%MODELS%" mkdir "%MODELS%"
call :model "https://github.com/JingyunLiang/SwinIR/releases/download/v0.0/003_realSR_BSRGAN_DFOWMFC_s64w8_SwinIR-L_x4_GAN.pth" "%MODELS%\SwinIR-L x4 - real-world photos and video (003_realSR_GAN).pth" 99adfa91350a84c99e946c1eb3d8fce34bc28f57d807b09dc8fe40a316328c0a || goto :fail
call :model "https://github.com/JingyunLiang/SwinIR/releases/download/v0.0/005_colorDN_DFWB_s128w8_SwinIR-M_noise25.pth" "%MODELS%\SwinIR-M x1 - colour denoising (noise 25).pth" 39e264322ba762682de5acee4705aaeda7077b947204b9ce1899519ebd540724 || goto :fail
call :model "https://huggingface.co/Acly/hat/resolve/8403819bcbf5959d54c72383f0725f2525472d30/Real_HAT_GAN_sharper.pth" "%MODELS%\HAT x4 - real-world GAN, sharper (Real_HAT_GAN_sharper).pth" 5800b67136006eb8cab3b4ed7c8d73b6a195bb18e6cc709b674f9aa069c00271 || goto :fail
call :model "https://huggingface.co/licyk/sd-upscaler-models/resolve/main/DAT/DAT_x4.pth" "%MODELS%\DAT x4 - super-resolution (DAT_x4).pth" 391a6ce69899dff5ea3214557e9d585608254579217169faf3d4c353caff049e || goto :fail
echo HAT, DAT and SwinIR are in the Python / ONNX AI library (they need the AI runtime to run).
goto :done

:deblur
:: 4.2 Restoration Studio 2.0 AI deblur: Restormer motion deblurring (Zamir et al., CVPR 2022, MIT), official release v1.0,
:: loaded by spandrel_extra_arches (MIT), installed without its dependencies so the CUDA PyTorch is never replaced.
uv\uv.exe pip install --python %PY% --no-deps spandrel_extra_arches==0.2.0 || goto :fail
if not exist "%W%" mkdir "%W%"
call :model "https://github.com/swz30/Restormer/releases/download/v1.0/motion_deblurring.pth" "%W%\restormer_motion_deblurring.pth" 194e38fb5b607c9dc5a5b3e08e65b2e79ee2bf0ef5048e0612f6b2ff2f79da31 || goto :fail
%PY% -c "import spandrel, spandrel_extra_arches; print('Restormer ready')" || goto :fail
goto :done


:vsr
:: 4.2 temporal video restoration: BasicVSR++ and RealBasicVSR (Chan et al., Apache-2.0), official OpenMMLab weights.
:: OpenMMLab file names end with the first 8 hex digits of the file's SHA-256: that prefix is checked.
if not exist "%W%" mkdir "%W%"
call :modelp "https://download.openmmlab.com/mmediting/restorers/basicvsr_plusplus/basicvsr_plusplus_c64n7_8x1_600k_reds4_20210217-db622b2f.pth" "%W%\basicvsr_plusplus_c64n7_8x1_600k_reds4_20210217-db622b2f.pth" db622b2f || goto :fail
call :modelp "https://download.openmmlab.com/mmediting/restorers/basicvsr_plusplus/basicvsr_plusplus_c128n25_ntire_decompress_track1_20210223-7b2eba02.pth" "%W%\basicvsr_plusplus_c128n25_ntire_decompress_track1_20210223-7b2eba02.pth" 7b2eba02 || goto :fail
call :modelp "https://download.openmmlab.com/mmediting/restorers/real_basicvsr/realbasicvsr_c64b20_1x30x8_lr5e-5_150k_reds_20211104-52f77c2c.pth" "%W%\realbasicvsr_c64b20_1x30x8_lr5e-5_150k_reds_20211104-52f77c2c.pth" 52f77c2c || goto :fail
echo BasicVSR++ and RealBasicVSR weights are ready; FFmpeg Forge adds their models to the Python / ONNX AI library.
goto :done

:film
:: 4.2 FILM frame interpolation (Reda et al., Google, Apache-2.0): TorchScript export of the official "Style" network,
:: release v1.0.2 of dajes/frame-interpolation-pytorch (Apache-2.0).
if not exist "%W%" mkdir "%W%"
call :model "https://github.com/dajes/frame-interpolation-pytorch/releases/download/v1.0.2/film_net_fp32.pt" "%W%\film_net_fp32.pt" f810cada26d0c288e50a27eac43af74446eb84b857ccbc77a22bb006f4d27240 || goto :fail
goto :done

:lama
:: 4.2 LaMa inpainting (Suvorov et al., Samsung AI, Apache-2.0): big-lama TorchScript of Sanster/lama-cleaner (Apache-2.0).
if not exist "%W%" mkdir "%W%"
call :model "https://github.com/Sanster/models/releases/download/add_big_lama/big-lama.pt" "%W%\big-lama.pt" 344c77bbcb158f17dd143070d1e789f38a66c04202311ae3a258ef66667a9ea9 || goto :fail
goto :done

:gmfss
:: 4.2 GMFSS Fortuna frame interpolation (98mxr / Tohrusky, MIT) as packaged by HolyWu: vsgmfss_fortuna 1.0.0 (MIT) from
:: PyPI, wheel checked with its SHA-256; it contains the network code and its weights. Installed without its VapourSynth /
:: TensorRT dependencies, which FFmpeg Forge does not use.
> gmfss-req.txt echo vsgmfss_fortuna==1.0.0 --hash=sha256:b46909bc313bf569e106c791abf040bcdd8c1a9d5127b334caf3dd6ed9e86237
uv\uv.exe pip install --python %PY% --no-deps --require-hashes -r gmfss-req.txt || (del gmfss-req.txt & goto :fail)
del gmfss-req.txt
%PY% -c "import importlib.util as u, os; s=u.find_spec('vsgmfss_fortuna'); p=os.path.join(s.submodule_search_locations[0],'models','flownet.pkl'); assert os.path.isfile(p); print('GMFSS ready')" || goto :fail
goto :done

:birefnet
:: 4.2 BiRefNet background removal (Zheng et al., MIT): source code of ZhengPeng7/BiRefNet pinned to a commit and the
:: "general" weights of its official release; kornia (Apache-2.0) is the one library it needs besides the AI runtime.
call :getrepoto "https://github.com/ZhengPeng7/BiRefNet/archive/7982911c8eaf343995f73bf7d73f48a9a0e4fef6.zip" birefnet || goto :fail
uv\uv.exe pip install --python %PY% --no-deps kornia==0.9.2 kornia_rs==0.2.0 || goto :fail
if not exist "%W%" mkdir "%W%"
call :model "https://github.com/ZhengPeng7/BiRefNet/releases/download/v1/BiRefNet-general-epoch_244.pth" "%W%\BiRefNet-general-epoch_244.pth" 11341a6a1c12646627e8d28da025bfec8aad027929d377cbe8fd4759636cc77c || goto :fail
%PY% -c "import sys; sys.path.insert(0,'birefnet'); import kornia, timm, einops; print('BiRefNet ready')" || goto :fail
goto :done

:sam2
:: 4.2 SAM 2.1 (Meta, Apache-2.0): source code of facebookresearch/sam2 pinned to a commit (used without its optional CUDA
:: extension), hydra-core and iopath (MIT), and the Hiera Base+ checkpoint from Meta's own Hugging Face repository.
call :getrepoto "https://github.com/facebookresearch/sam2/archive/2b90b9f5ceec907a1c18123530e92e794ad901a4.zip" sam2 || goto :fail
uv\uv.exe pip install --python %PY% hydra-core==1.3.8 iopath==0.1.10 || goto :fail
if not exist "%W%" mkdir "%W%"
call :model "https://huggingface.co/facebook/sam2.1-hiera-base-plus/resolve/main/sam2.1_hiera_base_plus.pt" "%W%\sam2.1_hiera_base_plus.pt" a2345aede8715ab1d5d31b4a509fb160c5a4af1970f199d9054ccfb746c004c5 || goto :fail
%PY% -c "import sys; sys.path.insert(0,'sam2'); from sam2.build_sam import build_sam2_video_predictor; print('SAM 2 ready')" || goto :fail
goto :done

:propainter
:: 4.2 ProPainter video inpainting (Zhou et al., ICCV 2023) - S-Lab License 1.0: NON-COMMERCIAL USE ONLY.
:: Source code of sczhou/ProPainter pinned to a commit and its three weights from the official release v0.1.0.
call :opencv || goto :fail
call :getrepoto "https://github.com/sczhou/ProPainter/archive/326782529a63d997cab80ab21439b92ed422b3d3.zip" propainter || goto :fail
uv\uv.exe pip install --python %PY% imageio==2.38.1 imageio-ffmpeg==0.6.0 scipy matplotlib requests tqdm || goto :fail
if not exist propainter\weights mkdir propainter\weights
call :model "https://github.com/sczhou/ProPainter/releases/download/v0.1.0/ProPainter.pth" "propainter\weights\ProPainter.pth" 12c070c4b48f374c91d8a2a17851140b85c159621080989f9e191bbc18bd6591 || goto :fail
call :model "https://github.com/sczhou/ProPainter/releases/download/v0.1.0/recurrent_flow_completion.pth" "propainter\weights\recurrent_flow_completion.pth" 22939a1a7900da878dbe1ccd011d646b1bfb30b8290039d8ff0e0c2fefbfd283 || goto :fail
call :model "https://github.com/sczhou/ProPainter/releases/download/v0.1.0/raft-things.pth" "propainter\weights\raft-things.pth" fcfa4125d6418f4de95d84aec20a3c5f4e205101715a79f193243c186ac9a7e1 || goto :fail
%PY% -c "import os, sys; os.chdir('propainter'); sys.path.insert(0,'.'); import cv2, imageio, scipy; from model.propainter import InpaintGenerator; print('ProPainter ready')" || goto :fail
goto :done


:whisper
:: OpenAI Whisper (MIT). The chosen model downloads on the first transcription.
uv\uv.exe pip install --python %PY% openai-whisper==20250625 || goto :fail
%PY% -c "import whisper; print('Whisper ready:', ', '.join(whisper.available_models()))" || goto :fail
goto :done

:faces
:: Face restoration: facexlib (MIT, face detection / parsing), spandrel + spandrel_extra_arches (MIT, model loaders),
:: CodeFormer (S-Lab License 1.0 - non-commercial use only) and GFPGAN v1.4 (Apache-2.0) weights from their official releases.
call :opencv || goto :fail
:: facexlib asks for opencv-python (a second cv2 package that would conflict with OpenCV contrib): installed without it
uv\uv.exe pip install --python %PY% --no-deps facexlib==0.3.0 || goto :fail
uv\uv.exe pip install --python %PY% filterpy numba scipy Pillow tqdm spandrel spandrel_extra_arches==0.2.0 || goto :fail
if not exist "%W%" mkdir "%W%"
if exist "%W%\codeformer.pth" goto :skip_odeformerpth
call :download "https://github.com/sczhou/CodeFormer/releases/download/v0.1.0/codeformer.pth" "%W%\codeformer.pth" || goto :fail
call :verify "%W%\codeformer.pth" 1009e537e0c2a07d4cabce6355f53cb66767cd4b4297ec7a4a64ca4b8a5684b7 || goto :fail
:skip_odeformerpth
if exist "%W%\GFPGANv1.4.pth" goto :skip_gfpganv14pth
call :download "https://github.com/TencentARC/GFPGAN/releases/download/v1.3.0/GFPGANv1.4.pth" "%W%\GFPGANv1.4.pth" || goto :fail
call :verify "%W%\GFPGANv1.4.pth" e2cd4703ab14f4d01fd1383a8a8b266f9a5833dacee8e6a79d3bf21a1b6be5ad || goto :fail
:skip_gfpganv14pth
%PY% -c "import facexlib, spandrel, spandrel_extra_arches, cv2; print('Face restoration ready')" || goto :fail
echo The face detector (RetinaFace) and parser download on the first use (facexlib, GitHub releases).
goto :done

:colorize
:: Colorization network of Zhang et al., ECCV 2016 (BSD-2-Clause), official weights of the authors.
call :opencv || goto :fail
if not exist "%W%" mkdir "%W%"
if exist "%W%\colorization_release_v2-9b330a0b.pth" goto :ffskip1
call :download "https://colorizers.s3.us-east-2.amazonaws.com/colorization_release_v2-9b330a0b.pth" "%W%\colorization_release_v2-9b330a0b.pth" || goto :fail
:ffskip1
goto :done

:realesrgan
:: Real-ESRGAN x4plus and x4plus anime (BSD-3-Clause, Xintao Wang) into the Python / ONNX AI library.
if not exist "%MODELS%" mkdir "%MODELS%"
if exist "%MODELS%\RealESRGAN_x4plus.pth" goto :skip_ganx4pluspth
call :download "https://github.com/xinntao/Real-ESRGAN/releases/download/v0.1.0/RealESRGAN_x4plus.pth" "%MODELS%\RealESRGAN_x4plus.pth" || goto :fail
call :verify "%MODELS%\RealESRGAN_x4plus.pth" 4fa0d38905f75ac06eb49a7951b426670021be3018265fd191d2125df9d682f1 || goto :fail
:skip_ganx4pluspth
if exist "%MODELS%\RealESRGAN_x4plus_anime_6B.pth" goto :skip_usanime6bpth
call :download "https://github.com/xinntao/Real-ESRGAN/releases/download/v0.2.2.4/RealESRGAN_x4plus_anime_6B.pth" "%MODELS%\RealESRGAN_x4plus_anime_6B.pth" || goto :fail
call :verify "%MODELS%\RealESRGAN_x4plus_anime_6B.pth" f872d837d3c90ed2e05227bed711af5671a6fd1c9f7d7e91c911a61f155e99da || goto :fail
:skip_usanime6bpth
echo Real-ESRGAN models are in the Python / ONNX AI library (they need the AI runtime to run).
goto :done

:wpe
:: Dereverberation: nara_wpe (Paderborn University, MIT) + soundfile (BSD-3-Clause). CPU only, no download at run time.
uv\uv.exe pip install --python %PY% nara_wpe==0.0.11 soundfile || goto :fail
%PY% -c "import nara_wpe, soundfile; print('WPE ready')" || goto :fail
goto :done

:clap
:: CLAP audio classification: Hugging Face transformers (Apache-2.0); the laion/clap-htsat-unfused model (about 600 MB)
:: downloads from Hugging Face on the first analysis.
uv\uv.exe pip install --python %PY% transformers==4.46.3 || goto :fail
%PY% -c "import transformers; print('CLAP ready (transformers', transformers.__version__ + ')')" || goto :fail
goto :done

:vision
:: Forge Toolbox AI vision: OpenCV with its contrib modules (Apache-2.0: trackers, saliency, face / plate cascades),
:: Hugging Face transformers (Apache-2.0; Depth Anything V2 Small downloads from Hugging Face on first use) and the
:: Robust Video Matting MobileNetV3 model (Peter Lin et al., GPL-3.0) from its official GitHub release.
call :opencv || goto :fail
uv\uv.exe pip install --python %PY% transformers==4.46.3 || goto :fail
if not exist "%W%" mkdir "%W%"
if exist "%W%\rvm_mobilenetv3_fp32.torchscript" goto :skip_rvm
call :download "https://github.com/PeterL1n/RobustVideoMatting/releases/download/v1.0.0/rvm_mobilenetv3_fp32.torchscript" "%W%\rvm_mobilenetv3_fp32.torchscript" || goto :fail
call :verify "%W%\rvm_mobilenetv3_fp32.torchscript" f01e0c9338b9a6a31b881ea6d4360d70c1e549701b3792e14c9ed88d6196c5a1 || goto :fail
:skip_rvm
%PY% -c "import cv2, transformers; cv2.TrackerCSRT_create(); print('Vision tools ready, OpenCV', cv2.__version__)" || goto :fail
goto :done

:done
echo.
echo Done. You can close this window and go back to FFmpeg Forge.
pause
exit /b 0
:fail
echo.
echo Installation failed. Check your internet connection and try again.
pause
exit /b 1

:: ---------------------------------------------------------------------------------------------
:: Helpers. Downloads use curl.exe and archives tar.exe, both built into Windows 10 (1803+) / 11.
:: Release files are checked against their SHA-256; source archives are pinned to a commit.
:: ---------------------------------------------------------------------------------------------
:opencv
:: OpenCV 4.10 with contrib modules (a superset of opencv-python-headless: one cv2 package only).
uv\uv.exe pip uninstall --python %PY% opencv-python-headless opencv-python >nul 2>nul
uv\uv.exe pip install --python %PY% opencv-contrib-python-headless==4.10.0.84 || exit /b 1
exit /b 0

:model
:: download a file once, check its SHA-256 (the file is deleted if it does not match)
if exist "%~2" exit /b 0
call :download "%~1" "%~2" || exit /b 1
call :verify "%~2" %~3 || exit /b 1
exit /b 0

:modelp
:: same, for files published with only the first 8 hex digits of their SHA-256 (OpenMMLab)
if exist "%~2" exit /b 0
call :download "%~1" "%~2" || exit /b 1
set "FF_HASH="
for /f "skip=1 delims=" %%H in ('%CERTUTIL% -hashfile "%~2" SHA256') do if not defined FF_HASH set "FF_HASH=%%H"
if defined FF_HASH set "FF_HASH=%FF_HASH: =%"
if /i "%FF_HASH:~0,8%"=="%~3" (echo     SHA-256 prefix verified: "%~nx2"& exit /b 0)
echo     SHA-256 mismatch for "%~nx2": the file was deleted and not used.
del "%~2"
exit /b 1

:getrepoto
:: source archive pinned to a commit, unpacked into the folder %2 of the AI runtime (replaced if it exists)
call :download "%~1" repo.zip || exit /b 1
if exist repo_tmp rmdir /s /q repo_tmp
mkdir repo_tmp
"%TAR%" -xf repo.zip -C repo_tmp || exit /b 1
del repo.zip
if exist "%~2" rmdir /s /q "%~2"
for /d %%D in (repo_tmp\*) do move "%%D" "%~2" >nul
rmdir /s /q repo_tmp
if not exist "%~2" exit /b 1
exit /b 0

:download
"%CURL%" -L --fail --retry 5 --retry-delay 5 --connect-timeout 30 --proto =https --tlsv1.2 -o "%~2.part" "%~1" || (if exist "%~2.part" del "%~2.part"& exit /b 1)
move /y "%~2.part" "%~2" >nul || exit /b 1
exit /b 0

:verify
set "FF_HASH="
for /f "skip=1 delims=" %%H in ('%CERTUTIL% -hashfile "%~1" SHA256') do if not defined FF_HASH set "FF_HASH=%%H"
if defined FF_HASH set "FF_HASH=%FF_HASH: =%"
if /i "%FF_HASH%"=="%~2" goto :verify_ok
echo     SHA-256 mismatch for "%~nx1": the file was deleted and not used.
del "%~1"
exit /b 1
:verify_ok
echo     SHA-256 verified: "%~nx1"
exit /b 0

:getuv
if not exist uv mkdir uv
call :download "%UV_URL%" uv.zip || exit /b 1
call :verify uv.zip %UV_SHA% || exit /b 1
"%TAR%" -xf uv.zip -C uv || exit /b 1
del uv.zip
if not exist uv\uv.exe exit /b 1
exit /b 0

:getrepo
call :download "%~1" repo.zip || exit /b 1
if exist repo_tmp rmdir /s /q repo_tmp
mkdir repo_tmp
"%TAR%" -xf repo.zip -C repo_tmp || exit /b 1
del repo.zip
if exist app rmdir /s /q app
for /d %%D in (repo_tmp\*) do move "%%D" app >nul
rmdir /s /q repo_tmp
if not exist app exit /b 1
exit /b 0
