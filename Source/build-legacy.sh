#!/usr/bin/env bash
# FFmpeg Forge legacy edition (Windows XP SP3, Vista, 7, 8, 10): the same sources built for the .NET Framework 4.0,
# with FORGE_LEGACY (legacy/LegacyOs.cs: FFmpeg build of the Windows version, notices; legacy/Compat40.cs).
#   ./build-legacy.sh <output folder>      (FFmpegForge.exe and ForgeDownloader.exe)
# Same compiler and deterministic options as build.sh; references: the .NET Framework 4.0 reference assemblies of Mono.
set -euo pipefail
cd "$(dirname "$(readlink -f "$0")")"
OUT="${1:?output folder}"
mkdir -p "$OUT"
REF="${FORGE_REFS40:-}"
for d in /usr/lib/mono/4.0-api /Library/Frameworks/Mono.framework/Versions/Current/lib/mono/4.0-api /usr/local/lib/mono/4.0-api; do
  [ -z "$REF" ] && [ -f "$d/mscorlib.dll" ] && REF="$d"
done
[ -n "$REF" ] || { echo "The .NET Framework 4.0 reference assemblies were not found (install mono-devel, or set FORGE_REFS40)."; exit 1; }
CSC="${FORGE_CSC:-}"
if [ -z "$CSC" ] && command -v dotnet >/dev/null 2>&1; then
  DOTNET_ROOT_DIR="$(dirname "$(readlink -f "$(command -v dotnet)")")"
  CSC="$(ls -d "$DOTNET_ROOT_DIR"/sdk/*/Roslyn/bincore/csc.dll 2>/dev/null | sort -V | tail -1)"
fi
[ -n "$CSC" ] && [ -f "$CSC" ] || { echo "Roslyn csc.dll was not found: install the .NET SDK (dotnet-sdk-8.0) or set FORGE_CSC."; exit 1; }
R="-r:$REF/mscorlib.dll -r:$REF/System.dll -r:$REF/System.Core.dll -r:$REF/System.Drawing.dll -r:$REF/System.Windows.Forms.dll -r:$REF/System.Xml.dll"
dotnet "$CSC" -noconfig @build.rsp -define:FORGE_LEGACY -recurse:legacy/*.cs -deterministic+ -pathmap:"$PWD"=/FFmpegForge/Source -nostdlib+ $R -out:"$OUT/FFmpegForge.exe"
dotnet "$CSC" -noconfig @downloader.rsp -define:FORGE_LEGACY -deterministic+ -pathmap:"$PWD"=/FFmpegForge/Source -nostdlib+ $R -r:"$OUT/FFmpegForge.exe" -out:"$OUT/ForgeDownloader.exe"
echo "OK: $OUT/FFmpegForge.exe, $OUT/ForgeDownloader.exe (.NET Framework 4.0)"
sha256sum "$OUT/FFmpegForge.exe" "$OUT/ForgeDownloader.exe" 2>/dev/null || shasum -a 256 "$OUT/FFmpegForge.exe" "$OUT/ForgeDownloader.exe"
