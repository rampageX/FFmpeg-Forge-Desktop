#!/usr/bin/env bash
# install_kandinsky.sh - Kandinsky Upscaler installer shipped with FFmpeg Forge (folder installers/), Linux.
# Plain text: you can read it before running it. FFmpeg Forge copies it into the Kandinsky folder and runs it
# in a terminal when you click "Install Kandinsky Upscaler".   Usage: install_kandinsky.sh [HF repo] [revision]
set -e
cd "$(dirname "$(readlink -f "$0")")"
KD_REPO="${1:-kandinskylab/Kandinsky-6.0-VSR-2.0-distilled2steps-Diffusers}"
KD_REV="${2:-}"
UV_VER=0.13.10
case "$(uname -m)" in
  x86_64)  UV_ARCH=x86_64;  UV_SHA=bf65ac1a0af10f92c522d91ac096c7c0a39657647b155577e7836c2cbbb4526c ;;
  aarch64) UV_ARCH=aarch64; UV_SHA=14590f644805a6234ffe071154340669e38137f38e60aa9629690119704107d2 ;;
  *) echo "Unsupported CPU: $(uname -m)"; exit 1 ;;
esac
KD_SRC=https://github.com/kandinskylab/kandinsky-6-sr/archive/6544fab5c606f0404246fb142b5bbd5fea89ba10.zip
echo '============================================================'
echo ' Kandinsky Upscaler for FFmpeg Forge'
echo ' = Kandinsky 6.0 Video Super-Resolution by Kandinsky Lab (MIT)'
echo " Folder: $PWD"
echo ' Downloads: uv + Python 3.12, PyTorch 2.10 CUDA 12.8 (about 3 GB),'
echo ' the kandinsky-6-sr package (GitHub) and the model (Hugging Face, several GB).'
echo '============================================================'
fail() { echo; echo 'Installation failed. Check your internet connection and run install_kandinsky.sh again.'; read -r -p 'Press Enter to close...' _; exit 1; }
trap fail ERR
if [ ! -x uv/uv ]; then
  echo "[1/5] Downloading uv $UV_VER..."
  mkdir -p uv
  curl -LsSf --proto '=https' --tlsv1.2 -o uv.tar.gz "https://github.com/astral-sh/uv/releases/download/$UV_VER/uv-$UV_ARCH-unknown-linux-gnu.tar.gz"
  echo "$UV_SHA  uv.tar.gz" | sha256sum -c -
  tar -xzf uv.tar.gz -C uv --strip-components=1
  rm -f uv.tar.gz
fi
echo '[2/5] Python 3.12 environment...'
# one download cache and one Python for all the AI engines (FORGE_SHARED is written by FFmpeg Forge in the copy it runs)
FORGE_SHARED="${FORGE_SHARED:-$PWD}"
export UV_PYTHON_INSTALL_DIR="$FORGE_SHARED/python" UV_CACHE_DIR="$FORGE_SHARED/cache" UV_LINK_MODE=hardlink
[ -x venv/bin/python ] || uv/uv venv --python 3.12 --seed venv
echo '[3/5] PyTorch 2.10 with CUDA 12.8 (large download)...'
uv/uv pip install --python venv/bin/python torch==2.10.0 torchvision==0.25.0 --index-url https://download.pytorch.org/whl/cu128
echo '[4/5] kandinsky-6-sr (github.com/kandinskylab/kandinsky-6-sr, pinned commit)...'
uv/uv pip install --python venv/bin/python "kandinsky-6-sr @ $KD_SRC"
echo "[5/5] Model $KD_REPO (Hugging Face)..."
export HF_HOME="$PWD/hf"
venv/bin/python -c "import sys; from huggingface_hub import snapshot_download; print(snapshot_download(sys.argv[1], revision=(sys.argv[2] or None)))" "$KD_REPO" "$KD_REV"
venv/bin/python -c "import torch;print('PyTorch',torch.__version__,'CUDA',torch.cuda.is_available(), torch.cuda.get_device_name(0) if torch.cuda.is_available() else '(no NVIDIA GPU found)')"
trap - ERR
echo; echo 'Kandinsky Upscaler is installed. You can close this window and go back to FFmpeg Forge.'
read -r -p 'Press Enter to close...' _
