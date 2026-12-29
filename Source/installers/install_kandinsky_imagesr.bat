@echo off
:: install_kandinsky_imagesr.bat - installer shipped with FFmpeg Forge (folder installers\). Plain text: you can read it before running it.
:: FFmpeg Forge copies it into the KandinskyImageSR folder and runs it from the AI Model Manager (or from the Explorer menu
:: the first time "Kandinsky ImageSR 2.0" is chosen).
:: 4.3: Kandinsky ImageSR 2.0 by Kandinsky Lab (MIT) - one-step diffusion super-resolution x1 / x2 / x4 for pictures and videos,
:: Explorer menu (right-click > FFmpeg Forge > format > size > model). Its own Python environment (diffusers 0.41+,
:: transformers 5.x): the AI runtime of FFmpeg Forge is not changed.
::   code:    github.com/kandinskylab/kandinsky-image-sr, pinned commit (MIT)
::   weights: huggingface.co/kandinskylab/Kandinsky-ImageSR-2.0, pinned BF16 release revision (MIT; VAE of FLUX.1-schnell, Apache-2.0)
chcp 65001 >nul
title FFmpeg Forge - Kandinsky ImageSR 2.0 installation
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
set "KDSR_REPO=kandinskylab/Kandinsky-ImageSR-2.0"
set "KDSR_REV=44f95143faaac940723baba66e82ad01e8f0cba7"
set "KDSR_CODE=https://github.com/kandinskylab/kandinsky-image-sr/archive/f8119222e190be41486adda7c5153751c198ff39.zip"
set "UV_URL=https://github.com/astral-sh/uv/releases/download/0.13.10/uv-x86_64-pc-windows-msvc.zip"
set "UV_SHA=297b3881fe1adfb922becc2c1613202abb41dc83ea5ff43d472aa087ca1f8683"
echo ============================================================
echo  Kandinsky ImageSR 2.0 for FFmpeg Forge (Explorer menu)
echo  = one-step diffusion super-resolution by Kandinsky Lab (MIT)
echo  Folder: %CD%
echo  Downloads: uv + Python 3.12, PyTorch 2.10 CUDA 12.8 (about 3 GB), Triton for Windows,
echo  the kandinsky-image-sr package (GitHub, pinned commit) and the model (Hugging Face, about 9 GB).
echo  Needs an NVIDIA GPU (8 GB of video memory or more; 12 GB+ advised).
echo ============================================================
echo.
if exist ok.txt del ok.txt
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
echo [3/6] PyTorch 2.10 with CUDA 12.8 and Triton for Windows (downloaded once for all the AI engines)...
venv\Scripts\python.exe -c "import torch,torchvision,sys; sys.exit(0 if torch.version.cuda and torch.__version__.startswith('2.10.') else 1)" >nul 2>&1 && goto :fftorch1
uv\uv.exe pip install --python venv\Scripts\python.exe torch==2.10.0 torchvision==0.25.0 --index-url https://download.pytorch.org/whl/cu128 || goto :fail
:fftorch1
uv\uv.exe pip install --python venv\Scripts\python.exe "triton-windows>=3.6,<3.7" || echo     Triton for Windows was not installed: Kandinsky ImageSR runs without its fused kernels ^(a little slower^).
echo [4/6] kandinsky-image-sr (github.com/kandinskylab/kandinsky-image-sr, pinned commit)...
uv\uv.exe pip install --python venv\Scripts\python.exe "kandinsky-image-sr @ %KDSR_CODE%" || goto :fail
:: PyTorch must stay the CUDA build (a dependency must not replace it with the CPU build)
venv\Scripts\python.exe -c "import torch,sys; sys.exit(0 if torch.version.cuda else 1)" || (echo PyTorch lost its CUDA build: installing it again...& uv\uv.exe pip install --python venv\Scripts\python.exe --reinstall torch==2.10.0 torchvision==0.25.0 --index-url https://download.pytorch.org/whl/cu128 || goto :fail)
echo [5/6] Model %KDSR_REPO% at %KDSR_REV% (Hugging Face, about 9 GB)...
set HF_HOME=%CD%\hf
set HF_HUB_DISABLE_SYMLINKS_WARNING=1
set HF_HUB_DISABLE_TELEMETRY=1
venv\Scripts\python.exe -c "from huggingface_hub import snapshot_download; print(snapshot_download(r'%KDSR_REPO%', revision=r'%KDSR_REV%', allow_patterns=['model_index.json', 'transformer/*', 'vae/*']))" || goto :fail
echo [6/6] Checking Kandinsky ImageSR 2.0 (one small picture through the model on the graphics card)...
if not exist forge_kandinsky_imagesr.py (echo forge_kandinsky_imagesr.py is missing: start the installation from FFmpeg Forge, AI Model Manager.& goto :fail)
venv\Scripts\python.exe -u forge_kandinsky_imagesr.py -root "%CD%" -probe > probe.txt 2>&1 || (type probe.txt & goto :fail)
findstr /c:"FORGE_KDSR_OK" probe.txt >nul || (type probe.txt & goto :fail)
move /y probe.txt ok.txt >nul
type ok.txt
echo.
echo Kandinsky ImageSR 2.0 is installed. You can close this window and go back to FFmpeg Forge:
echo it is in the Explorer menu (right-click a picture or a video ^> FFmpeg Forge ^> format ^> size ^> Kandinsky ImageSR 2.0).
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
:: Release files are checked against their SHA-256; source archives are pinned to a commit.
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

:: A damaged environment is deleted (programs still using its files are stopped first); as a last resort it is moved aside.
:freevenv
attrib -r -s -h "venv\*" /s /d >nul 2>&1
rmdir /s /q venv >nul 2>&1
if not exist venv exit /b 0
echo Some files of the old environment are in use: stopping the programs that use them...
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -Command "$r=[IO.Path]::GetFullPath('venv'); Get-Process | ForEach-Object { $p=$_; $hit=$false; try { if ($p.Path -and $p.Path.StartsWith($r,[StringComparison]::OrdinalIgnoreCase)) { $hit=$true } else { foreach ($m in $p.Modules) { if ($m.FileName.StartsWith($r,[StringComparison]::OrdinalIgnoreCase)) { $hit=$true; break } } } } catch {}; if ($hit) { Write-Host ('    stopping ' + $p.ProcessName + ' (PID ' + $p.Id + ')'); Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } }"
"%SystemRoot%\System32\timeout.exe" /t 3 /nobreak >nul 2>&1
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
