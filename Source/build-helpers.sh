#!/usr/bin/env bash
# FFmpeg Forge - reproducible build of the two small native helpers with MinGW-w64 (Linux / WSL / MSYS2):
#   ForgeRTX.exe   (rtxhelper/ForgeRTX.c, NVIDIA RTX Video through Direct3D 11)
#   ForgeOptiX.exe (optixhelper/ForgeOptiX.cpp, NVIDIA OptiX AI denoiser; needs the OptiX SDK headers:
#                   git clone https://github.com/NVIDIA/optix-dev  and pass its folder as OPTIX_DEV)
# Each gets a version resource and an "asInvoker" manifest; --no-insert-timestamp makes the output reproducible.
#   sudo apt install mingw-w64       OPTIX_DEV=/path/to/optix-dev ./build-helpers.sh [outdir]
set -euo pipefail
cd "$(dirname "$(readlink -f "$0")")"
OUT="${1:-..}"
TMP="$(mktemp -d)"; trap 'rm -rf "$TMP"' EXIT
( cd helpers-res && x86_64-w64-mingw32-windres ForgeRTX.rc -O coff -o "$TMP/rtx.o" && x86_64-w64-mingw32-windres ForgeOptiX.rc -O coff -o "$TMP/optix.o" )
x86_64-w64-mingw32-gcc -O2 -o "$OUT/ForgeRTX.exe" rtxhelper/ForgeRTX.c "$TMP/rtx.o" -ld3d11 -ldxgi -ldxguid -luuid -static -Wl,--no-insert-timestamp
echo "OK: $OUT/ForgeRTX.exe"
if [ -n "${OPTIX_DEV:-}" ] && [ -f "$OPTIX_DEV/include/optix.h" ]; then
  x86_64-w64-mingw32-g++ -O2 -std=c++17 -I optixhelper/shim -I "$OPTIX_DEV/include" optixhelper/ForgeOptiX.cpp "$TMP/optix.o" \
    -o "$OUT/ForgeOptiX.exe" -static -s -lcfgmgr32 -ladvapi32 -Wl,--no-insert-timestamp
  echo "OK: $OUT/ForgeOptiX.exe"
else
  echo "ForgeOptiX.exe skipped: set OPTIX_DEV to a clone of github.com/NVIDIA/optix-dev"
fi
sha256sum "$OUT"/Forge*.exe
