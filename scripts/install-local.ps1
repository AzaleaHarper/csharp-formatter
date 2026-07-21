#!/usr/bin/env pwsh
# csf local install (Windows) — AOT-publish the CLI and put `csf` on PATH.
#
# Usage: .\scripts\install-local.ps1
#
# Publishes src/Csf.Cli as a NativeAOT win-x64 binary (the same flags CI's
# 'NativeAOT Publish' job uses, with -r win-x64) and installs it to
# %LOCALAPPDATA%\csf\bin\csf.exe. Safe to re-run after any csf change: the
# daemon's build-identity version guard restarts a stale warm server on the
# next csf invocation, so an updated binary never talks to an old daemon.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Fail([string]$message) {
    [Console]::Error.WriteLine("[install-local] ERROR: $message")
    exit 1
}

function Assert-DotnetSdk {
    if ($null -eq (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        Fail "dotnet not found — install the .NET SDK 9+ (https://dotnet.microsoft.com/download or 'winget install Microsoft.DotNet.SDK.9')"
    }
    $sdkVersion = (& dotnet --version)
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($sdkVersion)) {
        Fail "'dotnet --version' failed — install the .NET SDK 9+ (https://dotnet.microsoft.com/download)"
    }
    $majorVersion = [int]($sdkVersion.Trim().Split('.')[0])
    if ($majorVersion -lt 9) {
        Fail ".NET SDK $sdkVersion found, but NativeAOT publish needs SDK 9+ — install it (https://dotnet.microsoft.com/download or 'winget install Microsoft.DotNet.SDK.9')"
    }
}

# NativeAOT on Windows hard-requires the MSVC C++ toolchain (link.exe).
# Checked up front so the failure is actionable instead of a raw linker
# error halfway through dotnet publish.
function Assert-MsvcToolchain {
    if (Test-MsvcToolchainPresent) { return }
    Fail ("MSVC C++ toolchain not found — NativeAOT publish requires it. " +
        "Install 'Visual Studio Build Tools' with the 'Desktop development with C++' workload " +
        "(https://visualstudio.microsoft.com/downloads/ -> Tools for Visual Studio -> Build Tools), then re-run this script.")
}

function Test-MsvcToolchainPresent {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $installationPath = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
        return -not [string]::IsNullOrWhiteSpace("$installationPath")
    }
    # Fallback when vswhere is absent: probe VS instance roots for link.exe.
    foreach ($visualStudioRoot in @("$env:ProgramFiles\Microsoft Visual Studio", "${env:ProgramFiles(x86)}\Microsoft Visual Studio")) {
        $linkExePattern = Join-Path $visualStudioRoot '*\*\VC\Tools\MSVC\*\bin\Hostx64\x64\link.exe'
        if (Get-Item -Path $linkExePattern -ErrorAction SilentlyContinue) { return $true }
    }
    return $false
}

function Test-UserPathContains([string]$directory, [string]$userPath) {
    $pathEntries = "$userPath" -split ';' | Where-Object { $_ -ne '' } | ForEach-Object { $_.TrimEnd('\') }
    return $pathEntries -contains $directory.TrimEnd('\')
}

Assert-DotnetSdk
Assert-MsvcToolchain

$repoRoot = (& git rev-parse --show-toplevel)
if ($LASTEXITCODE -ne 0) { Fail 'not inside a git repository — run from the csharp-formatter clone' }
Set-Location $repoRoot

$installDir = Join-Path $env:LOCALAPPDATA 'csf\bin'
$publishDir = 'publish/win-x64'

Write-Host '[install-local] publishing NativeAOT (Release, win-x64)…'
dotnet publish src/Csf.Cli/Csf.Cli.csproj -c Release -r win-x64 `
    -p:PublishAot=true -p:StripSymbols=true -o $publishDir --nologo -v quiet
if ($LASTEXITCODE -ne 0) { Fail 'dotnet publish failed (see output above)' }

New-Item -ItemType Directory -Force -Path $installDir | Out-Null
$installedCsf = Join-Path $installDir 'csf.exe'
Copy-Item -Force (Join-Path $publishDir 'csf.exe') $installedCsf

$userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
if (-not (Test-UserPathContains $installDir $userPath)) {
    $separator = if ([string]::IsNullOrEmpty($userPath) -or $userPath.EndsWith(';')) { '' } else { ';' }
    [Environment]::SetEnvironmentVariable('Path', "$userPath$separator$installDir", 'User')
    Write-Warning "[install-local] added $installDir to your user Path — only NEW shells pick it up"
}

$installedVersion = & $installedCsf --version
if ($LASTEXITCODE -ne 0) { Fail "installed binary failed the smoke test ($installedCsf --version)" }
Write-Host "[install-local] installed $installedVersion → $installedCsf"
