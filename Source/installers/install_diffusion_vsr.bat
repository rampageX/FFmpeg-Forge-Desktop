@echo off
:: install_diffusion_vsr.bat - installer shipped with FFmpeg Forge (folder installers\). Plain text: you can read it before running it.
:: FFmpeg Forge copies it into the DiffusionVSR folder and runs it from the AI Model Manager (or from the Explorer menu the
:: first time FlashVSR is chosen):   install_diffusion_vsr.bat flashvsr
:: 4.3: FlashVSR v1.1 - OpenImagingLab (Apache-2.0), one-step streaming diffusion video super-resolution x4 for the
:: Explorer menu, in its own Python environment (the AI runtime of FFmpeg Forge is not changed).
::   code: GitHub, pinned commit   weights: Hugging Face JunhaoZhuang/FlashVSR-v1.1
:: Block-Sparse Attention needs a CUDA build that does not exist for Windows: FFmpeg Forge puts a PyTorch version next
:: to the model (same maths, slower), so nothing has to be compiled.
chcp 65001 >nul
setlocal
set "MODEL=%~1"
if /i "%MODEL%"=="flashvsr" (set "MNAME=FlashVSR v1.1"& set "MSIZE=about 6 GB"& set "MOK=FORGE_FLASHVSR_OK"& goto :named)
echo Usage: install_diffusion_vsr.bat flashvsr
pause
exit /b 1
:named
title FFmpeg Forge - %MNAME% installation
set "CURL=%SystemRoot%\System32\curl.exe"
if not exist "%CURL%" set "CURL=curl.exe"
set "TAR=%SystemRoot%\System32\tar.exe"
if not exist "%TAR%" set "TAR=tar.exe"
set "CERTUTIL=%SystemRoot%\System32\certutil.exe"
set "UV_HTTP_TIMEOUT=600"
set "UV_HTTP_RETRIES=5"
cd /d "%~dp0"
set "UV_URL=https://github.com/astral-sh/uv/releases/download/0.13.10/uv-x86_64-pc-windows-msvc.zip"
set "UV_SHA=297b3881fe1adfb922becc2c1613202abb41dc83ea5ff43d472aa087ca1f8683"
echo ============================================================
echo  %MNAME% for FFmpeg Forge (Explorer menu)
echo  Folder: %CD%
echo  Downloads: uv + Python 3.12, PyTorch 2.10 CUDA 12.8 (about 3 GB),
echo  the official code and the model (%MSIZE%). Needs an NVIDIA GPU.
echo ============================================================
echo.
if exist "ok-%MODEL%.txt" del "ok-%MODEL%.txt"
if not exist uv\uv.exe (
  echo [1/6] Downloading uv...
  call :getuv || goto :fail
)
echo [2/6] Python 3.12 environment...
:: one download cache and one Python for all the AI engines: a package (PyTorch above all) is downloaded once, and each engine
:: uses the same files through hard links. FFmpeg Forge writes FORGE_SHARED at the top of the copy it runs.
if not defined FORGE_SHARED set "FORGE_SHARED=%CD%"
set "UV_PYTHON_INSTALL_DIR=%FORGE_SHARED%\python"
set "UV_CACHE_DIR=%FORGE_SHARED%\cache"
set "UV_LINK_MODE=hardlink"
for /d %%D in (venv-old-*) do rmdir /s /q "%%D" >nul 2>&1
if not exist venv\Scripts\python.exe goto :mkvenv
venv\Scripts\python.exe -c "import sys" >nul 2>&1 && goto :havevenv
echo The Python environment in "%CD%\venv" is damaged: it is created again.
call :freevenv
if exist venv goto :venvbusy
:mkvenv
uv\uv.exe venv --python 3.12 --seed venv || goto :fail
:havevenv
echo [3/6] PyTorch 2.10 with CUDA 12.8 (downloaded once for all the AI engines)...
venv\Scripts\python.exe -c "import torch,sys; sys.exit(0 if torch.__version__.startswith('2.10.0') and torch.version.cuda else 1)" >nul 2>&1 && goto :havetorch
uv\uv.exe pip install --python venv\Scripts\python.exe torch==2.10.0 torchvision==0.25.0 --index-url https://download.pytorch.org/whl/cu128 || goto :fail
:havetorch
echo [4/6] Python packages (transformers, einops, ...)...
uv\uv.exe pip install --python venv\Scripts\python.exe "transformers==4.46.2" "huggingface-hub==0.34.4" "peft==0.17.1" "accelerate==1.8.1" "einops==0.8.1" safetensors "sentencepiece==0.2.0" "numpy<2" pillow "opencv-python-headless==4.11.0.86" ftfy modelscope imageio || goto :fail
:: PyTorch must stay the CUDA build (a dependency must not replace it with the CPU build)
venv\Scripts\python.exe -c "import torch,sys; sys.exit(0 if torch.version.cuda else 1)" || (echo PyTorch lost its CUDA build: installing it again...& uv\uv.exe pip install --python venv\Scripts\python.exe --reinstall torch==2.10.0 torchvision==0.25.0 --index-url https://download.pytorch.org/whl/cu128 || goto :fail)
echo [5/6] Official code and model of %MNAME%...
set HF_HOME=%CD%\hf
set TORCH_HOME=%CD%\torch-cache
set HF_HUB_DISABLE_SYMLINKS_WARNING=1
set HF_HUB_DISABLE_TELEMETRY=1
if not exist forge_dvsr_fetch.py (echo forge_dvsr_fetch.py is missing: start the installation from FFmpeg Forge, AI Model Manager.& goto :fail)
venv\Scripts\python.exe -u forge_dvsr_fetch.py %MODEL% "%CD%"
if errorlevel 1 goto :fail
echo [6/6] Checking %MNAME% (a small picture through the model on the graphics card)...
if not exist forge_%MODEL%.py (echo forge_%MODEL%.py is missing: start the installation from FFmpeg Forge, AI Model Manager.& goto :fail)
venv\Scripts\python.exe -u forge_%MODEL%.py -root "%CD%" -probe > "probe-%MODEL%.txt" 2>&1 || (type "probe-%MODEL%.txt" & goto :fail)
findstr /c:"%MOK%" "probe-%MODEL%.txt" >nul || (type "probe-%MODEL%.txt" & goto :fail)
findstr /c:"%MOK%" "probe-%MODEL%.txt" > "ok-%MODEL%.txt"
del "probe-%MODEL%.txt"
type "ok-%MODEL%.txt"
echo.
echo %MNAME% is installed. You can close this window and go back to FFmpeg Forge:
echo right-click a video or a picture ^> FFmpeg Forge ^> format ^> size ^> %MNAME%.
pause
exit /b 0
:fail
echo.
echo Installation failed. Check your internet connection (and that an NVIDIA GPU with an up-to-date driver is present),
echo then run the installation again from the AI Model Manager (the parts already downloaded are kept).
pause
exit /b 1

:: ---------------------------------------------------------------------------------------------
:: Helpers. Downloads use curl.exe and archives tar.exe, both built into Windows 10 (1803+) / 11.
:: ---------------------------------------------------------------------------------------------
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

:freevenv
attrib -r -s -h "venv\*" /s /d >nul 2>&1
rmdir /s /q venv >nul 2>&1
if not exist venv exit /b 0
set "FF_OLD=venv-old-%RANDOM%%RANDOM%"
ren venv "%FF_OLD%" >nul 2>&1
if not exist venv echo The old environment was moved to "%FF_OLD%": it is deleted at the next run of this installer.
exit /b 0

:venvbusy
echo.
echo The old Python environment in "%CD%\venv" is still locked by Windows.
echo Restart the PC (this frees every file), then run this installer again: it will finish the job.
pause
exit /b 1
