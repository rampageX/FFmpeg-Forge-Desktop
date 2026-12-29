@echo off
:: install_audiosr.bat - installer shipped with FFmpeg Forge (folder installers\). Plain text: you can read it before running it.
:: AudioSR 0.0.7 (Haohe Liu et al., MIT): versatile audio super-resolution. Its own Python 3.10 environment, because
:: AudioSR pins old numpy / librosa / transformers versions. PyTorch 2.5.1 CUDA 12.1 (about 3 GB). Models download on first use.
:: Every dependency is pinned (tested set). setuptools stays below 81: librosa 0.9.2 (required by AudioSR) imports
:: pkg_resources, which newer setuptools no longer contain - the reason earlier installations failed.
:: AudioSR is installed without its optional web interface (gradio), which FFmpeg Forge does not use.
chcp 65001 >nul
title FFmpeg Forge - AudioSR installation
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
echo  AudioSR for FFmpeg Forge
echo  Folder: %CD%
echo ============================================================
if exist uv\uv.exe goto :haveuv
call :getuv || goto :fail
:haveuv
:: one download cache and one Python for all the AI engines: a package (PyTorch above all) is downloaded once, and each engine
:: uses the same files through hard links. FFmpeg Forge writes FORGE_SHARED at the top of the copy it runs.
if not defined FORGE_SHARED set "FORGE_SHARED=%CD%"
set "UV_PYTHON_INSTALL_DIR=%FORGE_SHARED%\python"
set "UV_CACHE_DIR=%FORGE_SHARED%\cache"
set "UV_LINK_MODE=hardlink"
set "PY=venv\Scripts\python.exe"
if exist audiosr_ok.txt del audiosr_ok.txt
set "STEP=Python 3.10 environment"
echo.
echo [1/5] %STEP%...
:: environments moved aside by an earlier run (see :freevenv)
for /d %%D in (venv-old-*) do rmdir /s /q "%%D" >nul 2>&1
if not exist %PY% goto :ffskip1mk
:: an existing environment must start: one left damaged (e.g. "No pyvenv.cfg file", its Python folder deleted) is made again
%PY% -c "import sys" >nul 2>&1 && goto :ffskip1
echo The Python environment in "%CD%\venv" is damaged ^(for example "No pyvenv.cfg file"^): it is created again.
call :freevenv
if exist venv goto :venvbusy
:ffskip1mk
uv\uv.exe venv --python 3.10 --seed venv || goto :fail
:ffskip1
set "STEP=PyTorch 2.5.1 CUDA 12.1 (about 2.5 GB)"
echo [2/5] %STEP%...
uv\uv.exe pip install --python %PY% torch==2.5.1 torchaudio==2.5.1 torchvision==0.20.1 --index-url https://download.pytorch.org/whl/cu121 || goto :fail
set "STEP=AudioSR dependencies (pinned versions)"
echo [3/5] %STEP%...
uv\uv.exe pip install --python %PY% setuptools==80.10.2 numpy==1.23.5 librosa==0.9.2 numba==0.68.1 llvmlite==0.50.0 transformers==4.30.2 tokenizers==0.13.3 huggingface-hub==0.36.2 timm==1.0.31 torchlibrosa==0.1.0 scipy==1.15.3 pandas==2.3.3 progressbar==2.5 phonemizer==3.6.0 soundfile==0.14.0 einops==0.8.2 pyyaml==6.0.4 chardet==7.7.0 unidecode==1.4.0 ftfy==6.3.1 tqdm==4.70.1 || goto :fail
set "STEP=AudioSR 0.0.7"
echo [4/5] %STEP%...
uv\uv.exe pip install --python %PY% --no-deps audiosr==0.0.7 || goto :fail
set "STEP=check (also downloads the small text tokenizer of AudioSR from Hugging Face)"
echo [5/5] %STEP%...
%PY% -c "import audiosr, torch; print('AudioSR ready | CUDA', torch.cuda.is_available())" > audiosr_ok.txt || goto :fail
type audiosr_ok.txt
echo.
echo Done. You can close this window and go back to FFmpeg Forge.
pause
exit /b 0
:fail
if exist audiosr_ok.txt del audiosr_ok.txt
echo.
echo Installation failed at step: %STEP%
echo Check your internet connection (download.pytorch.org, pypi.org, huggingface.co) and run the installer again:
echo the steps already done are kept. The error message above tells what went wrong.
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
