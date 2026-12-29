@echo off
REM FFmpeg Forge - simple build with the C# compiler that ships with Windows (.NET Framework 4, C# 5).
REM For a reproducible (deterministic, byte-identical) build use build.ps1 (Windows) or build.sh (Linux / macOS).
REM No obfuscation, no packer (UPX), no post-processing of the executable.
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
REM The .NET Framework compiler drops the folder of source paths written with "/" (src/*.cs -> *.cs):
REM build.rsp / downloader.rsp (shared with build.sh) are copied with "\" paths for this build.
powershell -NoProfile -ExecutionPolicy Bypass -Command "foreach ($f in 'build','downloader') { (Get-Content ($f + '.rsp')) -replace '/','\' | Set-Content -Encoding ASCII ($f + '-win.rsp') }"
if not exist build-win.rsp (echo Could not prepare build-win.rsp. & pause & exit /b 1)
"%CSC%" /noconfig /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xml.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /out:..\FFmpegForge.exe @build-win.rsp
if errorlevel 1 (echo. & echo Build FAILED.) else (echo. & echo OK: ..\FFmpegForge.exe rebuilt.)
"%CSC%" /noconfig /r:System.dll /r:System.Windows.Forms.dll /r:..\FFmpegForge.exe /out:..\ForgeDownloader.exe @downloader-win.rsp
if errorlevel 1 (echo. & echo ForgeDownloader build FAILED.) else (echo OK: ..\ForgeDownloader.exe rebuilt.)
del build-win.rsp downloader-win.rsp 2>nul
REM Helpers (MinGW-w64, see rtxhelper\ and optixhelper\README.txt):
REM   x86_64-w64-mingw32-gcc -O2 -o ..\ForgeRTX.exe rtxhelper\ForgeRTX.c -ld3d11 -ldxgi -ldxguid -luuid -static
pause
