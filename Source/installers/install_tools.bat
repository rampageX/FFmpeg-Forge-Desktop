@echo off
:: install_tools.bat - installer shipped with FFmpeg Forge (folder installers\). Plain text: you can read it before running it.
:: FFmpeg Forge copies it into its Tools folder and runs it from AI Models with one argument:
::   ocio | hdr10plus | deepfilter | rnnoise | media | exiftool | ytdlp
chcp 65001 >nul
title FFmpeg Forge - tools (%1)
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
set "WHAT=%~1"
echo ============================================================
echo  FFmpeg Forge - %WHAT%
echo  Folder: %CD%
echo ============================================================
echo.
if /i "%WHAT%"=="ocio" goto :ocio
if /i "%WHAT%"=="hdr10plus" goto :hdr10plus
if /i "%WHAT%"=="deepfilter" goto :deepfilter
if /i "%WHAT%"=="rnnoise" goto :rnnoise
if /i "%WHAT%"=="media" goto :media
if /i "%WHAT%"=="exiftool" goto :exiftool
if /i "%WHAT%"=="ytdlp" goto :ytdlp
echo Unknown component: %WHAT%
goto :fail

:ocio
:: OpenColorIO 2.4.2 (Academy Software Foundation, BSD-3-Clause) in its own small Python 3.12 environment.
if exist uv\uv.exe goto :haveuv
call :getuv || goto :fail
:haveuv
:: one download cache and one Python for all the AI engines: a package (PyTorch above all) is downloaded once, and each engine
:: uses the same files through hard links. FFmpeg Forge writes FORGE_SHARED at the top of the copy it runs.
if not defined FORGE_SHARED set "FORGE_SHARED=%CD%"
set "UV_PYTHON_INSTALL_DIR=%FORGE_SHARED%\python"
set "UV_CACHE_DIR=%FORGE_SHARED%\cache"
set "UV_LINK_MODE=hardlink"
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
uv\uv.exe pip install --python venv\Scripts\python.exe opencolorio==2.4.2 || goto :fail
venv\Scripts\python.exe -c "import PyOpenColorIO as o; print('OpenColorIO', o.__version__)" || goto :fail
goto :done

:ytdlp
:: yt-dlp (Unlicense, github.com/yt-dlp/yt-dlp): downloads videos from YouTube and other sites. Latest official release;
:: its SHA-256 is read from the SHA2-256SUMS file of the same release and checked.
:: Deno (MIT, github.com/denoland/deno): the JavaScript runtime yt-dlp needs for YouTube. Latest official release;
:: checked against the .sha256sum file published with it.
:: Both go into Tools\yt-dlp. Windows x64 and Windows on ARM (native ARM64 builds).
set "YTF=yt-dlp.exe"
set "DENOZ=deno-x86_64-pc-windows-msvc.zip"
if /i "%PROCESSOR_ARCHITECTURE%"=="ARM64" (set "YTF=yt-dlp_arm64.exe"& set "DENOZ=deno-aarch64-pc-windows-msvc.zip")
if /i "%PROCESSOR_ARCHITEW6432%"=="ARM64" (set "YTF=yt-dlp_arm64.exe"& set "DENOZ=deno-aarch64-pc-windows-msvc.zip")
if not exist yt-dlp mkdir yt-dlp
call :download "https://github.com/yt-dlp/yt-dlp/releases/latest/download/SHA2-256SUMS" ytsums.txt || goto :fail
set "YTSHA="
for /f "usebackq tokens=1,2" %%A in ("ytsums.txt") do if /i "%%B"=="%YTF%" set "YTSHA=%%A"
del ytsums.txt
if not defined YTSHA (echo     No published checksum was found for %YTF%.& goto :fail)
call :download "https://github.com/yt-dlp/yt-dlp/releases/latest/download/%YTF%" yt-dlp.new || goto :fail
call :verify yt-dlp.new %YTSHA% || goto :fail
move /y yt-dlp.new yt-dlp\yt-dlp.exe >nul || goto :fail
call :download "https://github.com/denoland/deno/releases/latest/download/%DENOZ%.sha256sum" denosum.txt || goto :fail
set "DENOSHA="
for /f "usebackq tokens=1,3" %%A in ("denosum.txt") do if /i "%%A"=="Hash" set "DENOSHA=%%B"
del denosum.txt
if not defined DENOSHA (echo     No published checksum was found for %DENOZ%.& goto :fail)
call :download "https://github.com/denoland/deno/releases/latest/download/%DENOZ%" deno.zip || goto :fail
call :verify deno.zip %DENOSHA% || goto :fail
"%TAR%" -xf deno.zip -C yt-dlp || goto :fail
del deno.zip
if not exist yt-dlp\deno.exe goto :fail
echo yt-dlp:
yt-dlp\yt-dlp.exe --version || goto :fail
yt-dlp\deno.exe --version || goto :fail
goto :done


:hdr10plus
:: hdr10plus_tool 1.7.0 (quietvoid, MIT), official Windows release.
call :download "https://github.com/quietvoid/hdr10plus_tool/releases/download/1.7.0/hdr10plus_tool-1.7.0-x86_64-pc-windows-msvc.zip" hdr10plus.zip || goto :fail
call :verify hdr10plus.zip 9ed0a18efb5dce5e30770a801d5846b9ef165605c576762873c0ae290ccee784 || goto :fail
"%TAR%" -xf hdr10plus.zip || goto :fail
del hdr10plus.zip
if not exist hdr10plus_tool.exe goto :fail
goto :done

:deepfilter
:: DeepFilterNet 0.5.6 (Hendrik Schroeter, MIT / Apache-2.0): the official standalone "deep-filter" program.
call :download "https://github.com/Rikorose/DeepFilterNet/releases/download/v0.5.6/deep-filter-0.5.6-x86_64-pc-windows-msvc.exe" deep-filter-0.5.6.exe || goto :fail
call :verify deep-filter-0.5.6.exe 75e11fa16445f560cb6b021521ddb89e89270d13b83089705d98776f58fd7915 || goto :fail
goto :done

:rnnoise
:: RNNoise models for FFmpeg's arnndn filter (Gregor Richards, github.com/GregorR/rnnoise-models).
if not exist rnnoise mkdir rnnoise
call :download "https://raw.githubusercontent.com/GregorR/rnnoise-models/master/somnolent-hogwash-2018-09-01/sh.rnnn" rnnoise\sh.rnnn || goto :fail
call :verify rnnoise\sh.rnnn 70bb6685eb0c2a1d18e2918dca3fbfbd39317010b1802eb1b6ea73a92f3fdec0 || goto :fail
call :download "https://raw.githubusercontent.com/GregorR/rnnoise-models/master/beguiling-drafter-2018-08-30/bd.rnnn" rnnoise\bd.rnnn || goto :fail
call :verify rnnoise\bd.rnnn ae3f7411e1e6a884f839a4a145c394408398f09854dbc1216ee02faafc98a17b || goto :fail
call :download "https://raw.githubusercontent.com/GregorR/rnnoise-models/master/conjoined-burgers-2018-08-28/cb.rnnn" rnnoise\cb.rnnn || goto :fail
call :verify rnnoise\cb.rnnn f1357c4e5be9dee8467bead486dfced2d75b640c26ad0b594fa7f102322371d9 || goto :fail
goto :done

:media
:: Forge Toolbox: MediaInfo (MediaInfoLib, BSD-2-Clause, through pymediainfo 7.0.1 which includes it), OpenImageIO 3.2.3
:: (Academy Software Foundation, Apache-2.0) and rawpy 0.28.0 (MIT; LibRaw, LGPL-2.1 / CDDL) in the Tools Python environment.
if exist uv\uv.exe goto :haveuv2
call :getuv || goto :fail
:haveuv2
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
uv\uv.exe venv --python 3.12 --seed venv || goto :fail
:ffskip2
uv\uv.exe pip install --python venv\Scripts\python.exe pymediainfo==7.0.1 openimageio==3.2.3.0 rawpy==0.28.0 numpy || goto :fail
venv\Scripts\python.exe -c "import pymediainfo, OpenImageIO, rawpy; print('MediaInfo', pymediainfo.__version__, '- OpenImageIO', OpenImageIO.VERSION_STRING, '- rawpy', rawpy.__version__)" || goto :fail
goto :done

:exiftool
:: ExifTool by Phil Harvey (Perl Artistic License / GPL), official Windows 64-bit package from exiftool.org.
:: The current version number and the SHA-256 checksums are read from exiftool.org; the archive is checked against them.
call :download "https://exiftool.org/ver.txt" etver.txt || goto :fail
set /p ETV=<etver.txt
del etver.txt
call :download "https://exiftool.org/checksums.txt" etsums.txt || goto :fail
set "ETSHA="
for /f "tokens=2" %%H in ('findstr /b /c:"SHA256(exiftool-%ETV%_64.zip)=" etsums.txt') do set "ETSHA=%%H"
del etsums.txt
if not defined ETSHA (echo     No published checksum was found for ExifTool %ETV%.& goto :fail)
call :download "https://exiftool.org/exiftool-%ETV%_64.zip" exiftool.zip || goto :fail
call :verify exiftool.zip %ETSHA% || goto :fail
if exist exiftool rmdir /s /q exiftool
mkdir exiftool_tmp
"%TAR%" -xf exiftool.zip -C exiftool_tmp || goto :fail
del exiftool.zip
for /d %%D in (exiftool_tmp\*) do move "%%D" exiftool >nul
rmdir /s /q exiftool_tmp
if exist "exiftool\exiftool(-k).exe" ren "exiftool\exiftool(-k).exe" exiftool.exe
if not exist exiftool\exiftool.exe goto :fail
exiftool\exiftool.exe -ver || goto :fail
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
