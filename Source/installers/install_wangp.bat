@echo off
:: install_wangp.bat - installer shipped with FFmpeg Forge (folder installers\). Plain text: you can read it before running it.
:: FFmpeg Forge copies it into the install folder and runs it when you click its "Install" button.
chcp 65001 >nul
title FFmpeg Forge - WanGP (LTX 2.5 Upscale) installation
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
echo ============================================================
echo  LTX 2.5 Upscale for FFmpeg Forge = WanGP Video Postprocessing
echo  WanGP by DeepBeepMeep (WanGP Community License 2.0)
echo  Folder: %CD%
echo  Downloads: uv + Python 3.11, PyTorch 2.10 CUDA 13.0 (about 3 GB),
echo  WanGP code (GitHub) and its Python packages (several GB).
echo  The LTX 2.5 model files download on the first conversion.
echo ============================================================
echo.
if not exist uv\uv.exe (
  echo [1/6] Downloading uv...
  call :getuv || goto :fail
)
echo [2/6] WanGP code (github.com/deepbeepmeep/WanGP)...
:: environments moved aside by an earlier run (see :freevenv)
for /d %%D in (venv-old-*) do rmdir /s /q "%%D" >nul 2>&1
if exist app\wgp.py goto :ffskip1
call :getrepo "https://github.com/deepbeepmeep/WanGP/archive/5c3d1d9eff572128397cd26bcc5d6adaca38549a.zip" || goto :fail
:ffskip1
echo [3/6] Python 3.11 environment...
:: one download cache and one Python for all the AI engines: a package (PyTorch above all) is downloaded once, and each engine
:: uses the same files through hard links. FFmpeg Forge writes FORGE_SHARED at the top of the copy it runs.
if not defined FORGE_SHARED set "FORGE_SHARED=%CD%"
set "UV_PYTHON_INSTALL_DIR=%FORGE_SHARED%\python"
set "UV_CACHE_DIR=%FORGE_SHARED%\cache"
set "UV_LINK_MODE=hardlink"
if not exist venv\Scripts\python.exe goto :ffskip2mk
:: an existing environment must start: one left damaged (e.g. "No pyvenv.cfg file", its Python folder deleted) is made again
venv\Scripts\python.exe -c "import sys" >nul 2>&1 && goto :ffskip2
echo The Python environment in "%CD%\venv" is damaged ^(for example "No pyvenv.cfg file"^): it is created again.
call :freevenv
if exist venv goto :venvbusy
:ffskip2mk
uv\uv.exe venv --python 3.11 --seed venv || goto :fail
:ffskip2
echo [4/6] PyTorch 2.10 with CUDA 13.0 for Python 3.11 (WanGP needs its own version)...
venv\Scripts\python.exe -c "import torch,torchvision,torchaudio,sys; sys.exit(0 if torch.version.cuda and torch.__version__.startswith('2.10.') else 1)" >nul 2>&1 && goto :fftorch1
uv\uv.exe pip install --python venv\Scripts\python.exe torch==2.10.0 torchvision==0.25.0 torchaudio==2.10.0 --index-url https://download.pytorch.org/whl/cu130 || goto :fail
:fftorch1
echo [5/6] WanGP requirements (large download)...
uv\uv.exe pip install --python venv\Scripts\python.exe -r app\requirements.txt || goto :fail
echo [6/6] Triton for Windows (optional: faster kernels)...
uv\uv.exe pip install --python venv\Scripts\python.exe "triton-windows>=3.6,<3.7" || echo     Triton not installed: WanGP works without it (slower).
venv\Scripts\python.exe -c "import torch;print('PyTorch',torch.__version__,'CUDA',torch.cuda.is_available(), torch.cuda.get_device_name(0) if torch.cuda.is_available() else '(no NVIDIA GPU found)')"
echo.
echo WanGP is installed. You can close this window and go back to FFmpeg Forge.
echo The LTX 2.5 model files download automatically on the first conversion.
pause
exit /b 0
:fail
echo.
echo Installation failed. Check your internet connection and run install_wangp.bat again.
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
