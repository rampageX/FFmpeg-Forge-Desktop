@echo off
:: install_explorer_vision.bat - installer shipped with FFmpeg Forge (folder installers\). Plain text: you can read it before running it.
:: FFmpeg Forge copies it into the AI runtime folder (AI-Denoiser) and runs it from the AI Model Manager with one argument:
::   heart | unideblur | moge
:: 4.3: AI models of the Explorer menu (right-click > FFmpeg Forge > format > size > model), run by forge_custom_ai.py in the
:: AI runtime (Python 3.12 + PyTorch CUDA + ONNX Runtime), which must be installed first. Files go to explorer-models\<model>.
::   heart      HEART x4 (Philip Hofmann, Apache-2.0): the ONNX export of the 4x OTF v2 model, huggingface.co/Phips/HEART
::   unideblur  UniMotionDeblur (DeepRFTv3, Mao et al., ECNU): code github.com/INVOKERer/DeepRFTv3 pinned to a commit,
::              weights huggingface.co/XintianMao1997/UniMotionDeblur (Apache-2.0), ckpts/UniDeblur-B-k3 (110 MB)
::   moge       MoGe-2 normal map (Microsoft, code MIT): github.com/microsoft/MoGe and utils3d-moge pinned to a commit,
::              weights huggingface.co/Ruicheng/moge-2-vitb-normal (CC BY-NC-SA 4.0, NON-COMMERCIAL)
:: Hugging Face files are taken from the repository's current commit and checked against the hash Hugging Face publishes
:: for them (forge_xm_fetch.py writes the commit and the hashes to source.txt); source archives are pinned to a commit.
:: VOSR 2.0 of the Explorer menu is the VisionNext engine: it is installed from the AI Model Manager, VisionNext.
chcp 65001 >nul
title FFmpeg Forge - Explorer AI models (%1)
setlocal
set "CURL=%SystemRoot%\System32\curl.exe"
if not exist "%CURL%" set "CURL=curl.exe"
set "TAR=%SystemRoot%\System32\tar.exe"
if not exist "%TAR%" set "TAR=tar.exe"
:: big wheels on slow connections: longer timeout and retries for uv
set "UV_HTTP_TIMEOUT=600"
set "UV_HTTP_RETRIES=5"
cd /d "%~dp0"
set "WHAT=%~1"
:: one download cache and one Python for all the AI engines: a package (PyTorch above all) is downloaded once, and each engine
:: uses the same files through hard links. FFmpeg Forge writes FORGE_SHARED at the top of the copy it runs.
if not defined FORGE_SHARED set "FORGE_SHARED=%CD%"
set "UV_PYTHON_INSTALL_DIR=%FORGE_SHARED%\python"
set "UV_CACHE_DIR=%FORGE_SHARED%\cache"
set "UV_LINK_MODE=hardlink"
set "PY=venv\Scripts\python.exe"
set "XM=%CD%\explorer-models"
set "DEEPRFT_URL=https://github.com/INVOKERer/DeepRFTv3/archive/edda8a15dbf5d4a0dfe801d3ab2715b241f22eef.zip"
set "MOGE_URL=https://github.com/microsoft/MoGe/archive/7ff472ddecc2f05fa2efc5396337b3e0de5f7247.zip"
set "U3D_URL=https://github.com/EasternJournalist/utils3d-moge/archive/62f09d58509485564e24d5d9f6aac9ee9ebc0c37.zip"
echo ============================================================
echo  FFmpeg Forge - Explorer AI model: %WHAT%
echo  AI runtime: %CD%
echo ============================================================
echo.
if not exist "%PY%" (echo The AI runtime is not installed: install "AI runtime + AI Denoiser" first in the AI Model Manager.& goto :fail)
if not exist uv\uv.exe (echo uv was not found in the AI runtime folder: repair the AI runtime first in the AI Model Manager.& goto :fail)
if not exist forge_xm_fetch.py (echo forge_xm_fetch.py is missing: start the installation from FFmpeg Forge, AI Model Manager.& goto :fail)
if not exist forge_custom_ai.py (echo forge_custom_ai.py is missing: start the installation from FFmpeg Forge, AI Model Manager.& goto :fail)
if not exist "%XM%" mkdir "%XM%"
if /i "%WHAT%"=="heart" goto :heart
if /i "%WHAT%"=="unideblur" goto :unideblur
if /i "%WHAT%"=="moge" goto :moge
echo Unknown model: %WHAT%   (heart, unideblur or moge)
goto :fail

:: ---------------------------------------------------------------------------------------------
:heart
echo HEART x4 - transformer super-resolution by Philip Hofmann (Apache-2.0, trained on CC0 pictures only).
echo Download: the ONNX export of the 4x OTF v2 model (about 70 MB). Runs with ONNX Runtime on the graphics card.
echo.
if exist "%XM%\heart\ok.txt" del "%XM%\heart\ok.txt"
echo [1/2] HEART x4 model...
%PY% forge_xm_fetch.py -repo Phips/HEART -path onnx -pattern "onnx/*.onnx" -prefer "4x,otf_v2" -prefer "4x,otf" -prefer "4x" -one -dest "%XM%\heart" || goto :fail
set "FF_MODEL="
for %%F in ("%XM%\heart\onnx\*.onnx") do set "FF_MODEL=%%~fF"
if not defined FF_MODEL (echo No .onnx file was downloaded.& goto :fail)
echo [2/2] Checking HEART x4 (one small picture through the model)...
%PY% forge_custom_ai.py -model "%FF_MODEL%" -probe > "%XM%\heart\probe.txt" || (type "%XM%\heart\probe.txt" & goto :fail)
findstr /c:"FORGE_SCALE" "%XM%\heart\probe.txt" >nul || (type "%XM%\heart\probe.txt" & goto :fail)
move /y "%XM%\heart\probe.txt" "%XM%\heart\ok.txt" >nul
type "%XM%\heart\ok.txt"
goto :done

:: ---------------------------------------------------------------------------------------------
:unideblur
echo UniMotionDeblur - unified AI motion-blur removal (DeepRFTv3 / UniDeblur, DeepMed Lab ECNU).
echo Weights: Apache-2.0. The DeepRFTv3 code is published without a licence file: use it for your own personal work.
echo Downloads: the DeepRFTv3 code (pinned commit), kornia + einops + OpenCV, the UniDeblur-B weights (110 MB).
echo.
if exist "%XM%\unideblur\ok.txt" del "%XM%\unideblur\ok.txt"
echo [1/4] Python packages (kornia, einops, OpenCV, PyYAML)...
uv\uv.exe pip install --python %PY% kornia einops opencv-python-headless pyyaml || goto :fail
echo [2/4] DeepRFTv3 code...
if exist "%XM%\unideblur\DeepRFTv3\basicsr\archs\uniDeblur_arch.py" goto :udskip
if not exist "%XM%\unideblur" mkdir "%XM%\unideblur"
call :getrepo "%DEEPRFT_URL%" "%XM%\unideblur\DeepRFTv3" || goto :fail
:udskip
echo [3/4] UniDeblur-B weights and training settings...
%PY% forge_xm_fetch.py -repo XintianMao1997/UniMotionDeblur -path ckpts/UniDeblur-B-k3 -pattern "ckpts/UniDeblur-B-k3/*" -dest "%XM%\unideblur" || goto :fail
echo [4/4] Checking UniMotionDeblur (one small picture through the model)...
%PY% forge_custom_ai.py -model forge_xm_unideblur.py -probe > "%XM%\unideblur\probe.txt" || (type "%XM%\unideblur\probe.txt" & goto :fail)
findstr /c:"FORGE_SCALE" "%XM%\unideblur\probe.txt" >nul || (type "%XM%\unideblur\probe.txt" & goto :fail)
move /y "%XM%\unideblur\probe.txt" "%XM%\unideblur\ok.txt" >nul
type "%XM%\unideblur\ok.txt"
goto :done

:: ---------------------------------------------------------------------------------------------
:moge
echo MoGe-2 normal map - surface normals of pictures and videos as colours (Microsoft, code MIT).
echo.
echo The MoGe-2 weights are licensed CC BY-NC-SA 4.0: NON-COMMERCIAL use only, with attribution,
echo and what you make from them must be shared under the same licence.
echo.
choice /c YN /m "Install MoGe-2 for non-commercial use"
if errorlevel 2 exit /b 1
if exist "%XM%\moge\ok.txt" del "%XM%\moge\ok.txt"
echo [1/4] Python packages (SciPy, OpenCV, huggingface-hub)...
uv\uv.exe pip install --python %PY% scipy opencv-python-headless huggingface-hub || goto :fail
echo [2/4] MoGe and utils3d-moge (pinned commits, installed without their other dependencies)...
uv\uv.exe pip install --python %PY% --no-deps "utils3d_moge @ %U3D_URL%" "moge @ %MOGE_URL%" || goto :fail
echo [3/4] MoGe-2 ViT-B normal weights (about 400 MB)...
%PY% forge_xm_fetch.py -repo Ruicheng/moge-2-vitb-normal -pattern "model.pt" -dest "%XM%\moge" || %PY% forge_xm_fetch.py -repo microsoft/moge-2-vitb-normal -pattern "model.pt" -dest "%XM%\moge" || goto :fail
echo [4/4] Checking MoGe-2 (one picture through the model)...
%PY% forge_xm_moge.py > "%XM%\moge\probe.txt" 2>&1 || (type "%XM%\moge\probe.txt" & goto :fail)
move /y "%XM%\moge\probe.txt" "%XM%\moge\ok.txt" >nul
type "%XM%\moge\ok.txt"
goto :done

:done
echo.
echo Installed. You can close this window and go back to FFmpeg Forge: the model is in the Explorer menu
echo (right-click a video or a picture ^> FFmpeg Forge ^> format ^> size ^> model).
pause
exit /b 0
:fail
echo.
echo Installation failed. Check your internet connection and run the installation again from the AI Model Manager
echo (the parts already downloaded are kept).
pause
exit /b 1

:: ---------------------------------------------------------------------------------------------
:: Helpers. Downloads use curl.exe and archives tar.exe, both built into Windows 10 (1803+) / 11.
:: ---------------------------------------------------------------------------------------------
:download
"%CURL%" -L --fail --retry 5 --retry-delay 5 --connect-timeout 30 --proto =https --tlsv1.2 -o "%~2.part" "%~1" || (if exist "%~2.part" del "%~2.part"& exit /b 1)
move /y "%~2.part" "%~2" >nul || exit /b 1
exit /b 0

:: a source archive pinned to a commit, extracted into folder %2
:getrepo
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
