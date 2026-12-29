# FFmpeg Forge - reproducible build on Windows.
#   powershell -File build.ps1 [-Out ..\FFmpegForge.exe]
# Uses Roslyn (official Microsoft C# compiler) from the .NET SDK in deterministic mode, like build.sh on Linux:
# the same sources and compiler version give a byte-identical FFmpegForge.exe. Install the .NET SDK 8
# (winget install Microsoft.DotNet.SDK.8) and the .NET Framework 4.5+ targeting pack (Visual Studio Build Tools),
# or point -Refs at a folder that contains the .NET Framework 4.5 reference assemblies.
# No obfuscation, no packer (UPX), no post-processing of the executable.
param([string]$Out = "..\FFmpegForge.exe", [string]$Refs = "")
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
if (-not $Refs) {
  foreach ($d in @("${env:ProgramFiles(x86)}\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.5",
                   "${env:ProgramFiles(x86)}\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8",
                   "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319")) {
    if (Test-Path "$d\mscorlib.dll") { $Refs = $d; break }
  }
}
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { throw "The .NET SDK was not found. Install it (winget install Microsoft.DotNet.SDK.8) or use build.bat." }
$csc = Get-ChildItem (Join-Path (Split-Path $dotnet) "sdk\*\Roslyn\bincore\csc.dll") | Sort-Object FullName | Select-Object -Last 1
Write-Host "Compiler  : $($csc.FullName)"
& $dotnet $csc.FullName -version
Write-Host "References: $Refs"
$r = @("mscorlib", "System", "System.Core", "System.Drawing", "System.Windows.Forms", "System.Xml", "System.IO.Compression", "System.IO.Compression.FileSystem") | ForEach-Object { "-r:$Refs\$_.dll" }
& $dotnet $csc.FullName -noconfig "@build.rsp" -deterministic+ "-pathmap:$PSScriptRoot=/FFmpegForge/Source" -nostdlib+ @r "-out:$Out"
# 4.2: ForgeDownloader.exe, next to FFmpegForge.exe
$dl = Join-Path (Split-Path $Out -Parent) "ForgeDownloader.exe"
$rd = @("mscorlib", "System", "System.Windows.Forms") | ForEach-Object { "-r:$Refs\$_.dll" }
& $dotnet $csc.FullName -noconfig "@downloader.rsp" -deterministic+ "-pathmap:$PSScriptRoot=/FFmpegForge/Source" -nostdlib+ @rd "-r:$Out" "-out:$dl"
if ($LASTEXITCODE -ne 0) { throw "Build failed." }
Write-Host "OK: $Out"
(Get-FileHash $Out -Algorithm SHA256).Hash
