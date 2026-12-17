#!/usr/bin/env pwsh
# csf install (Windows): download the prebuilt csf.exe of the latest release and put it on PATH.
#
#   .\scripts\install.ps1 [-Version vX.Y.Z] [-DryRun]
#
# No .NET install and no MSVC toolchain are needed: csf-win-x64.exe is a native binary. The
# script downloads that asset together with SHA256SUMS, verifies the checksum, installs the
# binary as %LOCALAPPDATA%\csf\bin\csf.exe and runs `csf --version`. Run it again to update:
# the daemon's build-identity guard restarts a stale warm server on the next csf invocation.
# To build from source instead, see install-local.ps1.
#
# Where the assets come from: https://github.com/AzaleaHarper/csharp-formatter/releases
#   -Version vX.Y.Z      that tag instead of the latest non-prerelease release
#   CSF_RELEASE_URL      a base URL to download <asset> and SHA256SUMS from instead (a mirror);
#                        -Version does not apply to it
#   CSF_INSTALL_DIR      where csf.exe goes (default %LOCALAPPDATA%\csf\bin)
#   CSF_RELEASE_TOKEN    an access token for a host that needs one; sent as
#                        "Authorization: token ..." and never printed
# -DryRun resolves the URLs and prints what would be downloaded, touching nothing.
[CmdletBinding()]
param(
    [string]$Version = '',
    [switch]$DryRun
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # Invoke-WebRequest is many times slower with the progress bar
# Windows PowerShell 5.1 does not offer TLS 1.2 by default; PowerShell 7 ignores this.
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$releaseRepo = 'https://github.com/AzaleaHarper/csharp-formatter'
$asset = 'csf-win-x64.exe'

function Log([string]$message) { Write-Host "[install] $message" }
function Fail([string]$message) {
    [Console]::Error.WriteLine("[install] ERROR: $message")
    exit 1
}

function Test-PathContains([string]$directory, [string]$path) {
    $entries = "$path" -split ';' | Where-Object { $_ -ne '' } | ForEach-Object { $_.TrimEnd('\') }
    return $entries -contains $directory.TrimEnd('\')
}

if ($Version -ne '' -and -not $Version.StartsWith('v')) {
    Fail "-Version takes the tag as published, e.g. v1.2.3 (got '$Version')"
}

if (-not [string]::IsNullOrWhiteSpace($env:CSF_RELEASE_URL)) {
    $baseUrl = $env:CSF_RELEASE_URL.TrimEnd('/')
    if ($Version -ne '') { Write-Warning '[install] -Version is ignored when CSF_RELEASE_URL is set' }
} elseif ($Version -ne '') {
    $baseUrl = "$releaseRepo/releases/download/$Version"
} else {
    $baseUrl = "$releaseRepo/releases/latest/download"
}
if ($baseUrl -notmatch '^https?://') { Fail "release URL '$baseUrl' is not an http(s) URL" }

$installDir = if ([string]::IsNullOrWhiteSpace($env:CSF_INSTALL_DIR)) { Join-Path $env:LOCALAPPDATA 'csf\bin' } else { $env:CSF_INSTALL_DIR }
$installedCsf = Join-Path $installDir 'csf.exe'

Log "download:   $baseUrl/$asset"
Log "checksums:  $baseUrl/SHA256SUMS"
Log "install to: $installedCsf"
if ($DryRun) {
    Log 'dry run: nothing downloaded'
    exit 0
}

$headers = @{}
if (-not [string]::IsNullOrWhiteSpace($env:CSF_RELEASE_TOKEN)) {
    $headers['Authorization'] = "token $env:CSF_RELEASE_TOKEN"
}

$work = Join-Path ([IO.Path]::GetTempPath()) ("csf-install-" + [IO.Path]::GetRandomFileName())
New-Item -ItemType Directory -Path $work | Out-Null
try {
    $binaryPath = Join-Path $work $asset
    $sumsPath = Join-Path $work 'SHA256SUMS'
    Log "downloading $asset"
    try {
        Invoke-WebRequest -Uri "$baseUrl/$asset" -Headers $headers -OutFile $binaryPath
        Invoke-WebRequest -Uri "$baseUrl/SHA256SUMS" -Headers $headers -OutFile $sumsPath
    } catch {
        Fail "download failed from $baseUrl (is there a release? see $releaseRepo/releases): $($_.Exception.Message)"
    }

    $sumsLine = Get-Content $sumsPath |
        Where-Object { $parts = $_ -split '\s+'; $parts.Count -ge 2 -and $parts[1] -eq $asset } |
        Select-Object -First 1
    if (-not $sumsLine) { Fail "SHA256SUMS lists no entry for $asset" }
    $expected = ($sumsLine -split '\s+')[0].ToLowerInvariant()
    $actual = (Get-FileHash -Algorithm SHA256 $binaryPath).Hash.ToLowerInvariant()
    if ($actual -ne $expected) { Fail "checksum mismatch for ${asset}: expected $expected, got $actual" }
    Log 'checksum verified'

    New-Item -ItemType Directory -Force -Path $installDir | Out-Null
    Copy-Item -Force $binaryPath $installedCsf
} finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}

$installedVersion = & $installedCsf --version
if ($LASTEXITCODE -ne 0) { Fail "installed binary failed the smoke test ($installedCsf --version)" }
Log "installed $installedVersion -> $installedCsf"
Log "licence: PolyForm Noncommercial 1.0.0; business use needs a commercial licence (COMMERCIAL-LICENSE.md in the release)"

$userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
if (-not (Test-PathContains $installDir $env:Path) -and -not (Test-PathContains $installDir $userPath)) {
    Write-Warning ("[install] $installDir is not on PATH. Add it for your user with: " +
        "[Environment]::SetEnvironmentVariable('Path', `"`$([Environment]::GetEnvironmentVariable('Path', 'User'));$installDir`", 'User')" +
        " (new shells only)")
}
