#!/usr/bin/env bash
# forge-engine (Rust) - reproducible build of bin/forge-engine.exe for Windows x64 and ARM64, from Linux.
#   ./build_engine.sh x64     -> target/x86_64-pc-windows-gnu/release/forge-engine.exe      (linker: mingw-w64 gcc)
#   ./build_engine.sh arm64   -> target/aarch64-pc-windows-gnullvm/release/forge-engine.exe (linker: llvm-mingw, LLVM_MINGW=<folder>)
#   ./build_engine.sh linux   -> target/release/forge-engine
# The 4.2 release was built with rustc 1.97.0 (2d8144b78), the Rust standard library compiled from its source
# (-Zbuild-std, rust-src of the same commit), mingw-w64 GCC 13 (x64) and llvm-mingw 20261020 (ARM64, static libunwind).
# With a rustup that has the targets installed (rustup target add ...), set FORGE_PREBUILT_STD=1 to use them instead.
# No dependency besides the Rust standard library (Cargo.lock lists no crates). Paths are mapped out of the binary and
# the PE time stamp is zero, so the same tools give the same file.
set -euo pipefail
cd "$(dirname "$(readlink -f "$0")")"
SR="$(rustc --print sysroot)"
FLAGS="--remap-path-prefix=$PWD=/forge-engine --remap-path-prefix=$SR/lib/rustlib/src/rust=/rustc/2d8144b7880597b6e6d3dfd63a9a9efae3f533d3 --remap-path-prefix=$HOME/.cargo/registry/src=/cargo"
case "${1:-x64}" in
  x64)   T=x86_64-pc-windows-gnu;      export CARGO_TARGET_X86_64_PC_WINDOWS_GNU_LINKER=x86_64-w64-mingw32-gcc
         export RUSTFLAGS="$FLAGS -C link-arg=-Wl,--no-insert-timestamp" ;;
  arm64) T=aarch64-pc-windows-gnullvm; LM="${LLVM_MINGW:?set LLVM_MINGW to the llvm-mingw folder}"
         export CARGO_TARGET_AARCH64_PC_WINDOWS_GNULLVM_LINKER="$LM/bin/aarch64-w64-mingw32-clang" CC_aarch64_pc_windows_gnullvm="$LM/bin/aarch64-w64-mingw32-clang" AR_aarch64_pc_windows_gnullvm="$LM/bin/llvm-ar"
         export RUSTFLAGS="$FLAGS -C link-arg=-Wl,--no-insert-timestamp -C target-feature=+crt-static" ;;
  linux) export RUSTFLAGS="$FLAGS"; cargo test --release --locked; cargo build --release --locked; sha256sum target/release/forge-engine; exit 0 ;;
  *) echo "usage: $0 x64|arm64|linux"; exit 1 ;;
esac
if [ "${FORGE_PREBUILT_STD:-0}" = 1 ]; then
  cargo build --release --locked --target "$T"
else
  RUSTC_BOOTSTRAP=1 cargo build --release --locked -Zbuild-std=std,panic_abort --target "$T"
fi
sha256sum "target/$T/release/forge-engine.exe"
