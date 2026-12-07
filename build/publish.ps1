# Builds the portable Windows x64 release:  dist/BatteryLens-<version>-win-x64.zip
# Usage (PowerShell, from the repository root):  ./build/publish.ps1
param(
    [string]$Version = '1.2.1'
)
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$name = "BatteryLens-$Version-win-x64"
$dist = Join-Path $root 'dist'
$stage = Join-Path $dist $name
$zip = Join-Path $dist "$name.zip"

# Use "dotnet" from PATH when it has an SDK; otherwise the per-user install location.
$dotnet = $null
$onPath = Get-Command dotnet -ErrorAction SilentlyContinue
if ($onPath -and (& $onPath.Source --list-sdks)) { $dotnet = $onPath.Source }
if (-not $dotnet) {
    $userInstall = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
    if (Test-Path $userInstall) { $dotnet = $userInstall }
}
if (-not $dotnet) { throw 'The .NET 10 SDK was not found. See "Build" in README.md.' }

if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
if (Test-Path $zip) { Remove-Item -Force $zip }
New-Item -ItemType Directory -Force $stage | Out-Null

# Self-contained: the folder carries its own .NET runtime, so nothing has to be installed.
# Native libraries stay next to the exe instead of being unpacked to %TEMP% at start-up,
# so the app writes nothing outside its own folder.
& $dotnet publish (Join-Path $root 'src\BatteryLens.App\BatteryLens.App.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:EnableCompressionInSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=false `
    -p:DebugType=embedded `
    -p:Version=$Version `
    -o $stage -nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

Copy-Item (Join-Path $root 'README.md') $stage
Copy-Item (Join-Path $root 'LICENSE') $stage
# The README shows docs/screenshot.png, so it travels with it.
New-Item -ItemType Directory -Force (Join-Path $stage 'docs') | Out-Null
Copy-Item (Join-Path $root 'docs\screenshot.png') (Join-Path $stage 'docs')

Compress-Archive -Path $stage -DestinationPath $zip -CompressionLevel Optimal
$size = [Math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "Created $zip ($size MB)"
