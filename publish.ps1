#requires -Version 5.1
<#
.SYNOPSIS
  Builds a self-contained Joruvo release folder and zip.

.DESCRIPTION
  Publishes the WPF app for win-x64, then stages the optional runtime assets that are not NuGet
  packages: scrcpy-server.jar, FFmpeg shared DLLs and (when available) Android platform-tools.
  Any of these that are omitted are downloaded automatically on the user's first run, so an
  "online" release can be produced without them.

.EXAMPLE
  powershell -File .\publish.ps1
  powershell -File .\publish.ps1 -Configuration Debug -FrameworkDependent -NoZip
#>
[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [switch]$FrameworkDependent,
    [switch]$NoZip
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$appProject = Join-Path $root "src\Joruvo.App\Joruvo.App.csproj"
$out = Join-Path $root "dist\Joruvo"
$dist = Join-Path $root "dist"

if (-not (Test-Path -LiteralPath $appProject)) {
    throw "App project not found: $appProject"
}

# Only ever delete the known output directory.
$resolvedRoot = [System.IO.Path]::GetFullPath($root)
$resolvedOut = [System.IO.Path]::GetFullPath($out)
if (-not $resolvedOut.StartsWith($resolvedRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to clean an output directory outside the repository: $resolvedOut"
}

if (Test-Path -LiteralPath $out) {
    Remove-Item -LiteralPath $out -Recurse -Force
}

New-Item -ItemType Directory -Force -Path $out | Out-Null

$publishArgs = @(
    "publish", $appProject,
    "-c", $Configuration,
    "-r", $Runtime,
    "--self-contained", (-not $FrameworkDependent).ToString().ToLowerInvariant(),
    "-p:PublishSingleFile=true",
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:PublishTrimmed=false",
    "-p:DebugType=None",
    "-o", $out
)

Write-Host "dotnet $($publishArgs -join ' ')" -ForegroundColor Cyan
& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

# scrcpy-server.jar: the app looks for tools/scrcpy-server.jar next to the exe (or downloads it).
$server = Join-Path $root "tools\scrcpy-server.jar"
if (Test-Path -LiteralPath $server) {
    $serverDir = Join-Path $out "tools"
    New-Item -ItemType Directory -Force -Path $serverDir | Out-Null
    Copy-Item -LiteralPath $server -Destination $serverDir
}
else {
    Write-Warning "tools\scrcpy-server.jar is missing; the published app will download it on first run."
}

# FFmpeg shared DLLs.
$ffmpeg = Join-Path $root "tools\ffmpeg\win-x64"
if (Test-Path -LiteralPath $ffmpeg) {
    $ffmpegOut = Join-Path $out "ffmpeg\win-x64"
    New-Item -ItemType Directory -Force -Path $ffmpegOut | Out-Null
    Copy-Item -Path (Join-Path $ffmpeg "*.dll") -Destination $ffmpegOut -Force
    foreach ($extra in @("LICENSE.txt", "README.md")) {
        $source = Join-Path (Split-Path -Parent $ffmpeg) $extra
        if (Test-Path -LiteralPath $source) {
            Copy-Item -LiteralPath $source -Destination (Join-Path $out "ffmpeg") -Force
        }
    }
    Write-Host "FFmpeg: $ffmpegOut" -ForegroundColor Green
}
else {
    Write-Warning "tools\ffmpeg\win-x64 is missing; the published app will download FFmpeg on first run (or stage the DLLs for an offline bundle)."
}

# Android platform-tools (optional but makes a portable folder).
$adbCandidates = @()
if ($env:ANDROID_HOME) { $adbCandidates += (Join-Path $env:ANDROID_HOME "platform-tools") }
if ($env:ANDROID_SDK_ROOT) { $adbCandidates += (Join-Path $env:ANDROID_SDK_ROOT "platform-tools") }
if ($env:LOCALAPPDATA) { $adbCandidates += (Join-Path $env:LOCALAPPDATA "Android\Sdk\platform-tools") }
$adbCandidates += (Join-Path $root "tools\adb")
$adbCandidates += (Join-Path $root "tools\platform-tools")

$adbDir = $adbCandidates | Where-Object { Test-Path -LiteralPath (Join-Path $_ "adb.exe") } | Select-Object -First 1
if ($adbDir) {
    $adbOut = Join-Path $out "tools\adb"
    New-Item -ItemType Directory -Force -Path $adbOut | Out-Null
    foreach ($file in @("adb.exe", "AdbWinApi.dll", "AdbWinUsbApi.dll")) {
        $source = Join-Path $adbDir $file
        if (Test-Path -LiteralPath $source) {
            Copy-Item -LiteralPath $source -Destination $adbOut
        }
    }

    Write-Host "adb: $adbDir" -ForegroundColor Green
}
else {
    Write-Warning "adb.exe was not found (set ANDROID_HOME or copy platform-tools to tools\adb); the published app will download it on first run."
}

# Docs and license.
foreach ($name in @("README.md", "LICENSE", "NOTICE", "TRADEMARK.md", "CLA.md")) {
    $source = Join-Path $root $name
    if (Test-Path -LiteralPath $source) {
        Copy-Item -LiteralPath $source -Destination $out
    }
}

$keymaps = Join-Path $out "keymaps"
if (-not (Test-Path -LiteralPath $keymaps)) {
    New-Item -ItemType Directory -Force -Path $keymaps | Out-Null
    Copy-Item -Path (Join-Path $root "keymaps\*.json") -Destination $keymaps -Force
}

$version = (Get-Item (Join-Path $out "Joruvo.exe")).VersionInfo.FileVersion
if (-not $version) { $version = "0.7.1" }
$sizeMb = [Math]::Round(((Get-ChildItem -LiteralPath $out -Recurse -File | Measure-Object Length -Sum).Sum / 1MB), 1)
Write-Host "Published Joruvo $version ($sizeMb MB) -> $out" -ForegroundColor Green

if (-not $NoZip) {
    $zip = Join-Path $dist ("Joruvo-{0}-{1}.zip" -f $version, $Runtime)
    if (Test-Path -LiteralPath $zip) {
        Remove-Item -LiteralPath $zip -Force
    }

    Compress-Archive -LiteralPath $out -DestinationPath $zip -CompressionLevel Optimal
    $zipMb = [Math]::Round(((Get-Item -LiteralPath $zip).Length / 1MB), 1)
    Write-Host "Zip: $zip ($zipMb MB)" -ForegroundColor Green
}
