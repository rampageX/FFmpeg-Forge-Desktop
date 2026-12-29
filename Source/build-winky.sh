#!/usr/bin/env bash
# FFmpeg Forge - builds the WinkyUpscaler 2 helper (winkyhelper/ForgeWinky.cpp) for the three systems with the Zig C++ compiler:
#   pip install ziglang==0.17.1       ./build-winky.sh <win|lin|mac> <output folder>
# The folder also needs ONNX Runtime 1.24.3 (npm package onnxruntime-node 1.24.3, or 1.23.2 for macOS 13, bin/napi-v6/<system>) and the two
# official ONNX files of github.com/zyromay/WinkyUpscaler-2 (folder weights).
set -euo pipefail
cd "$(dirname "$(readlink -f "$0")")"
Z="python3 -m ziglang"; OUT="$2"; mkdir -p "$OUT"
case "$1" in
  win) T="$(mktemp -d)"; ( cd helpers-res && $Z rc /:auto-includes none ForgeWinky.rc "$T/w.res" )
       $Z c++ -std=c++17 -O2 -s -target x86_64-windows-gnu winkyhelper/ForgeWinky.cpp "$T/w.res" -o "$OUT/ForgeWinky.exe" -lshell32; rm -rf "$T" "$OUT/ForgeWinky.pdb" ;;
  lin) $Z c++ -std=c++17 -O2 -s -target x86_64-linux-gnu.2.28 winkyhelper/ForgeWinky.cpp -o "$OUT/ForgeWinky" -ldl -lpthread ;;
  mac) $Z c++ -std=c++17 -O2 -s -target aarch64-macos.12.0 winkyhelper/ForgeWinky.cpp -o "$OUT/ForgeWinky" ;;
esac
