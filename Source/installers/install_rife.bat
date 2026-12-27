@echo off
:: install_rife.bat - installer shipped with FFmpeg Forge (folder installers\). Plain text: you can read it before running it.
:: RIFE frame interpolation: rife-ncnn-vulkan 20221029 by nihui (MIT), official Windows release. Any Vulkan GPU.
chcp 65001 >nul
title FFmpeg Forge - RIFE installation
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
echo ============================================================
echo  RIFE (rife-ncnn-vulkan 20221029, model rife-v4.6)
echo  Folder: %CD%
echo  Download: about 300 MB
echo ============================================================
call :download "https://github.com/nihui/rife-ncnn-vulkan/releases/download/20221029/rife-ncnn-vulkan-20221029-windows.zip" rife.zip || goto :fail
call :verify rife.zip d8e4d772d26cd8006ef0ad0bc82eb191b53c68677d1ae2f42506d74cbbbea606 || goto :fail
"%TAR%" -xf rife.zip || goto :fail
del rife.zip
if not exist rife-ncnn-vulkan-20221029-windows\rife-ncnn-vulkan.exe goto :fail
echo.
echo RIFE is installed. You can close this window and go back to FFmpeg Forge.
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
