@echo off
:: install_recavsr.bat - installer shipped with FFmpeg Forge (folder installers\). Plain text: you can read it before running it.
:: FFmpeg Forge copies it into the install folder and runs it when you click its "Install" button.
:: ReCaVSR (USTC, Apache-2.0 code) through ComfyUI-ReCaVSR (PedroMarinhoDev, GPL-3.0) on a minimal ComfyUI (GPL-3.0).
chcp 65001 >nul
title FFmpeg Forge - ReCaVSR installation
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
set "UV_URL=https://github.com/astral-sh/uv/releases/download/0.13.10/uv-x86_64-pc-windows-msvc.zip"
set "UV_SHA=297b3881fe1adfb922becc2c1613202abb41dc83ea5ff43d472aa087ca1f8683"
:: source archives pinned to a commit
set "COMFY_URL=https://github.com/Comfy-Org/ComfyUI/archive/f87f531462dd4dab331ee3ae66eeae4e21b73cd1.zip"
set "NODE_URL=https://github.com/PedroMarinhoDev/ComfyUI-ReCaVSR/archive/831769467c89b35ee47926189ac8189be63883d1.zip"
set "HF1=https://huggingface.co/kopper/ReCaVSR/resolve/main"
set "HF2=https://huggingface.co/PedroMarinhoDev/ReCaVSR-ComfyUI/resolve/main/recavsr"
echo ============================================================
echo  ReCaVSR video super-resolution for FFmpeg Forge
echo  One-step streaming diffusion VSR on Wan2.2 TI2V-5B (USTC),
echo  run by ComfyUI-ReCaVSR on a minimal ComfyUI 0.49.
echo  Folder: %CD%
echo  Downloads: uv + Python 3.12, PyTorch CUDA 12.8 / 13.0 (about 3 GB),
echo  ComfyUI and its packages (about 300 MB), the int8 transformer
echo  (6.3 GB), the FlashDecoder (229 MB) and the prompt (4 MB).
echo  Needs an NVIDIA GPU: 8 GB of VRAM up to 1440p, 24 GB for 4K.
echo ============================================================
echo.
echo The ReCaVSR weights (huggingface.co/kopper/ReCaVSR) are published without
echo a licence: their authors have not said how they may be used. Use them for
echo your own personal work only, unless the authors state otherwise.
echo The code is free software (Apache-2.0 / GPL-3.0).
echo.
choice /c YN /m "Continue with the installation"
if errorlevel 2 exit /b 1
if not exist uv\uv.exe (
  echo [1/7] Downloading uv...
  call :getuv || goto :fail
)
echo [2/7] Python 3.12 environment...
set UV_PYTHON_INSTALL_DIR=%CD%\python
set UV_CACHE_DIR=%CD%\cache
set UV_LINK_MODE=copy
:: environments moved aside by an earlier run (see :freevenv)
for /d %%D in (venv-old-*) do rmdir /s /q "%%D" >nul 2>&1
if not exist venv\Scripts\python.exe goto :ffskip1mk
:: an existing environment must start: one left damaged (e.g. "No pyvenv.cfg file", its Python folder deleted) is made again
venv\Scripts\python.exe -c "import sys" >nul 2>&1 && goto :ffskip1
echo The Python environment in "%CD%\venv" is damaged ^(for example "No pyvenv.cfg file"^): it is created again.
call :freevenv
if exist venv goto :venvbusy
:ffskip1mk
uv\uv.exe venv --python 3.12 --seed venv || goto :fail
:ffskip1
echo [3/7] PyTorch with CUDA (large download)...
:: CUDA 13 builds when the NVIDIA driver supports them (580 or newer): ComfyUI's optimized CUDA kernels (comfy-kitchen) need them
set "FF_CU=cu128"
set "FF_DRV="
for /f "tokens=1 delims=." %%V in ('nvidia-smi --query-gpu^=driver_version --format^=csv^,noheader 2^>nul') do if not defined FF_DRV set "FF_DRV=%%V"
if defined FF_DRV if %FF_DRV% GEQ 580 set "FF_CU=cu130"
echo     NVIDIA driver %FF_DRV%: PyTorch %FF_CU%
set "FF_HAVE="
for /f %%T in ('venv\Scripts\python.exe -c "import torch;print('cu'+torch.version.cuda.replace('.','')[:3])" 2^>nul') do set "FF_HAVE=%%T"
set "FF_RE="
if defined FF_HAVE if /i not "%FF_HAVE%"=="%FF_CU%" set "FF_RE=--reinstall-package torch --reinstall-package torchvision --reinstall-package torchaudio"
uv\uv.exe pip install --python venv\Scripts\python.exe torch torchvision torchaudio %FF_RE% --index-url https://download.pytorch.org/whl/%FF_CU% || goto :fail
echo [4/7] ComfyUI (minimal, no web interface) and ComfyUI-ReCaVSR...
if exist ComfyUI\comfy\model_management.py goto :ffskip2
call :getrepo "%COMFY_URL%" ComfyUI || goto :fail
:ffskip2
if exist ComfyUI\custom_nodes\ComfyUI-ReCaVSR\nodes.py goto :ffskip3
call :getrepo "%NODE_URL%" ComfyUI\custom_nodes\ComfyUI-ReCaVSR || goto :fail
:ffskip3
echo [5/7] Python packages of ComfyUI and ReCaVSR...
uv\uv.exe pip install --python venv\Scripts\python.exe torchsde einops "transformers>=4.50.3" "tokenizers>=0.22.2" sentencepiece "safetensors>=0.4.2" pyyaml "Pillow>=10.1.0" scipy tqdm psutil "av>=17.1.0" comfy-aimdo==0.6.2 comfy-kitchen==0.2.44 requests "simpleeval>=1.0.0" blake3 "aiohttp>=3.11.8" "yarl>=1.18.0" filelock "SQLAlchemy>=2.0.0" alembic "pydantic~=2.0" "pydantic-settings~=2.0" opencv-python-headless || goto :fail
echo Triton for the fast attention kernels (optional, removed again if it does not work here)...
uv\uv.exe pip install --python venv\Scripts\python.exe triton-windows
echo [6/7] ReCaVSR weights (about 6.5 GB)...
if not exist ComfyUI\models\recavsr mkdir ComfyUI\models\recavsr
if exist ComfyUI\models\recavsr\prompt.safetensors goto :ffskip4
call :download "%HF1%/prompt.safetensors" "ComfyUI\models\recavsr\prompt.safetensors" || goto :fail
:ffskip4
if exist ComfyUI\models\recavsr\flashdecoder.safetensors goto :ffskip5
call :download "%HF1%/flashdecoder.safetensors" "ComfyUI\models\recavsr\flashdecoder.safetensors" || goto :fail
:ffskip5
if exist ComfyUI\models\recavsr\transformer_int8_convrot.safetensors goto :ffskip6
if exist ComfyUI\models\recavsr\transformer.safetensors goto :ffskip6
call :download "%HF2%/transformer_int8_convrot.safetensors" "ComfyUI\models\recavsr\transformer_int8_convrot.safetensors" || goto :fail
:ffskip6
echo [7/7] Checking ReCaVSR...
if exist recavsr_ok.txt del recavsr_ok.txt
venv\Scripts\python.exe forge_recavsr.py -comfy ComfyUI -tritontest
if errorlevel 1 (
  echo Triton does not work with this PyTorch / GPU: removed, ReCaVSR uses its PyTorch attention instead ^(slower^).
  uv\uv.exe pip uninstall --python venv\Scripts\python.exe triton-windows
)
venv\Scripts\python.exe forge_recavsr.py -comfy ComfyUI -probe > recavsr_probe.txt
if errorlevel 1 (type recavsr_probe.txt & goto :fail)
move /y recavsr_probe.txt recavsr_ok.txt >nul
type recavsr_ok.txt
echo.
echo ReCaVSR is installed. You can close this window and go back to FFmpeg Forge.
pause
exit /b 0
:fail
if exist recavsr_ok.txt del recavsr_ok.txt
echo.
echo Installation failed. Check your internet connection and run install_recavsr.bat again
echo (the parts already downloaded are kept).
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

:: ---------------------------------------------------------------------------------------------
:: A damaged environment is deleted: read-only flags cleared, then the programs that still use its files
:: (a Python left running: their DLL / PYD files cannot be deleted while loaded) are stopped, then it is
:: deleted again; as a last resort it is moved aside (deleted at the next run) so a new one can be made.
:: ---------------------------------------------------------------------------------------------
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
