#!/usr/bin/env bash
# FFmpeg Forge - reproducible build on Linux / macOS.
#   ./build.sh [output.exe]          default: ../FFmpegForge.exe
# Compiler: Roslyn (the official Microsoft C# compiler) from the .NET SDK, in deterministic mode: the same
# sources + the same compiler version give a byte-identical FFmpegForge.exe (no timestamp, stable MVID,
# source paths mapped). References: the .NET Framework 4.5 reference assemblies shipped with Mono.
#   Ubuntu / Debian: sudo apt install dotnet-sdk-8.0 mono-devel
# The program is not obfuscated, not packed (no UPX) and not modified after compilation.
set -euo pipefail
cd "$(dirname "$(readlink -f "$0")")"
OUT="${1:-../FFmpegForge.exe}"
REF="${FORGE_REFS:-}"
for d in /usr/lib/mono/4.5-api /Library/Frameworks/Mono.framework/Versions/Current/lib/mono/4.5-api /usr/local/lib/mono/4.5-api; do
  [ -z "$REF" ] && [ -f "$d/mscorlib.dll" ] && REF="$d"
done
[ -n "$REF" ] || { echo "The .NET Framework 4.5 reference assemblies were not found (install mono-devel, or set FORGE_REFS)."; exit 1; }
CSC="${FORGE_CSC:-}"
if [ -z "$CSC" ] && command -v dotnet >/dev/null 2>&1; then
  DOTNET_ROOT_DIR="$(dirname "$(readlink -f "$(command -v dotnet)")")"
  CSC="$(ls -d "$DOTNET_ROOT_DIR"/sdk/*/Roslyn/bincore/csc.dll 2>/dev/null | sort -V | tail -1)"
fi
[ -n "$CSC" ] && [ -f "$CSC" ] || { echo "Roslyn csc.dll was not found: install the .NET SDK (dotnet-sdk-8.0) or set FORGE_CSC."; exit 1; }
echo "Compiler : $CSC"
echo "Compiler version: $(dotnet "$CSC" -version)"
echo "References: $REF"
dotnet "$CSC" -noconfig @build.rsp -deterministic+ -pathmap:"$PWD"=/FFmpegForge/Source -nostdlib+ \
  -r:"$REF/mscorlib.dll" -r:"$REF/System.dll" -r:"$REF/System.Core.dll" -r:"$REF/System.Drawing.dll" -r:"$REF/System.Windows.Forms.dll" -r:"$REF/System.Xml.dll" -r:"$REF/System.IO.Compression.dll" -r:"$REF/System.IO.Compression.FileSystem.dll" \
  -out:"$OUT"
echo "OK: $OUT"
sha256sum "$OUT" 2>/dev/null || shasum -a 256 "$OUT"
# 4.2: ForgeDownloader.exe, next to FFmpegForge.exe
DL="$(dirname "$OUT")/ForgeDownloader.exe"
dotnet "$CSC" -noconfig @downloader.rsp -deterministic+ -pathmap:"$PWD"=/FFmpegForge/Source -nostdlib+ \
  -r:"$REF/mscorlib.dll" -r:"$REF/System.dll" -r:"$REF/System.Windows.Forms.dll" -r:"$OUT" \
  -out:"$DL"
echo "OK: $DL"
sha256sum "$DL" 2>/dev/null || shasum -a 256 "$DL"
