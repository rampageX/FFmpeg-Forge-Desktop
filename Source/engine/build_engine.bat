@echo off
:: forge-engine (Rust) - builds bin\forge-engine.exe on Windows. Needs Rust from https://rustup.rs (MSVC or GNU toolchain).
:: No dependency besides the Rust standard library.
cd /d "%~dp0"
where cargo >nul 2>nul || (echo Rust is not installed: get it from https://rustup.rs & pause & exit /b 1)
cargo test --release --locked || goto :fail
cargo build --release --locked || goto :fail
if not exist ..\..\bin mkdir ..\..\bin
copy /y target\release\forge-engine.exe ..\..\bin\forge-engine.exe >nul || goto :fail
..\..\bin\forge-engine.exe version
echo Done: bin\forge-engine.exe
pause
exit /b 0
:fail
echo Build failed.
pause
exit /b 1
