@echo off
:: install_gpu_engine.bat - installer shipped with FFmpeg Forge (folder installers\). Plain text: you can read it before running it.
:: FFmpeg Forge copies it into the install folder and runs it when you click its "Install" button.
chcp 65001 >nul
title FFmpeg Forge - Forge GPU Engine 2.0 (ONNX Runtime engines)
cd /d "%~dp0"
set "CURL=%SystemRoot%\System32\curl.exe"
if not exist "%CURL%" set "CURL=curl.exe"
set "TAR=%SystemRoot%\System32\tar.exe"
if not exist "%TAR%" set "TAR=tar.exe"
set "CERTUTIL=%SystemRoot%\System32\certutil.exe"
:: big PyTorch wheels on slow connections: longer timeout and retries for uv
set "UV_HTTP_TIMEOUT=600"
set "UV_HTTP_RETRIES=5"
set "UV_URL=https://github.com/astral-sh/uv/releases/download/0.13.10/uv-x86_64-pc-windows-msvc.zip"
set "UV_SHA=297b3881fe1adfb922becc2c1613202abb41dc83ea5ff43d472aa087ca1f8683"
set UV_PYTHON_INSTALL_DIR=%CD%\python
set UV_CACHE_DIR=%CD%\cache
set UV_LINK_MODE=copy
set "WHAT=%~1"
if not exist uv\uv.exe goto :nort
if not exist venv\Scripts\python.exe goto :nort
if /i "%WHAT%"=="directml" goto :directml
if /i "%WHAT%"=="openvino" goto :openvino
if /i "%WHAT%"=="tensorrt" goto :tensorrt
echo Usage: install_gpu_engine.bat directml ^| openvino ^| tensorrt
goto :fail
:nort
echo The AI runtime is not installed yet: FFmpeg Forge ^> AI Models ^> AI runtime + AI Denoiser ^> Install.
goto :fail

:: each engine goes to its own folder (gpu-engine\<name>): the AI runtime itself is not changed
:directml
echo ONNX Runtime + DirectML (MIT): AMD, Intel and NVIDIA graphics cards, about 50 MB...
uv\uv.exe pip install --python venv\Scripts\python.exe --target gpu-engine\directml --upgrade --no-deps "onnxruntime-directml==1.24.4" || goto :fail
goto :check
:openvino
echo ONNX Runtime + OpenVINO (MIT / Apache-2.0): Intel processors, graphics and NPU, about 200 MB...
uv\uv.exe pip install --python venv\Scripts\python.exe --target gpu-engine\openvino --upgrade --no-deps "onnxruntime-openvino==1.24.1" "openvino==2025.4.1" || goto :fail
goto :check
:tensorrt
echo ONNX Runtime + TensorRT for RTX (NVIDIA RTX graphics cards; NVIDIA licence), about 1 GB...
uv\uv.exe pip install --python venv\Scripts\python.exe --target gpu-engine\tensorrt --upgrade --no-deps "onnxruntime-trt-rtx==1.23.2" "nvidia-cuda-runtime-cu12" || goto :fail
goto :check

:check
venv\Scripts\python.exe forge_gpu_engine.py -list %WHAT% || goto :fail
echo %DATE% %TIME%> gpu-engine\ok-%WHAT%.txt
echo.
echo Done. You can close this window and go back to FFmpeg Forge.
pause
exit /b 0
:fail
uv\uv.exe pip install --python venv\Scripts\python.exe spandrel safetensors onnx onnxruntime-gpu || goto :fail
venv\Scripts\python.exe -c "import torch, spandrel, onnxruntime as o; print('PyTorch', torch.__version__, '| CUDA', torch.cuda.is_available(), '| spandrel', spandrel.__version__, '| ONNX Runtime', o.__version__, o.get_available_providers())"
echo.
echo Done. You can close this window and go back to FFmpeg Forge.
pause
exit /b 0
:fail
echo Installation failed. Check your internet connection and try again.
pause
exit /b 1
