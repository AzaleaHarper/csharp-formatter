#!/usr/bin/env bash
# csf install: download the prebuilt binary of the latest release and put `csf` on PATH.
#
#   scripts/install.sh [--version vX.Y.Z] [--dry-run]
#
# No SDK is needed. The script downloads the release asset for this machine (csf-linux-x64 or
# csf-osx-arm64) together with SHA256SUMS, verifies the checksum, installs the binary as
# ~/.local/bin/csf and runs `csf --version`. Run it again to update: the daemon's build-identity
# guard restarts a stale warm server on the next csf invocation. To build from source instead,
# see install-local.sh.
#
# Where the assets come from: https://github.com/AzaleaHarper/csharp-formatter/releases
#   --version vX.Y.Z     that tag instead of the latest non-prerelease release
#   CSF_RELEASE_URL      a base URL to download <asset> and SHA256SUMS from instead (a mirror);
#                        --version does not apply to it
#   CSF_INSTALL_DIR      where the binary goes (default ~/.local/bin)
#   CSF_RELEASE_TOKEN    an access token for a host that needs one; sent as
#                        "Authorization: token ..." and never printed
# --dry-run resolves the URLs and prints what would be downloaded, touching nothing.
set -euo pipefail

release_repo="https://github.com/AzaleaHarper/csharp-formatter"

log() { echo "[install] $*"; }
fail() { echo "[install] ERROR: $*" >&2; exit 1; }

dry_run=false
version=""
while [ $# -gt 0 ]; do
  case "$1" in
    --dry-run) dry_run=true ;;
    --version)
      [ $# -ge 2 ] || fail "--version needs a tag, e.g. --version v1.2.3"
      version=$2; shift ;;
    --version=*) version=${1#--version=} ;;
    -h|--help) sed -n '2,20p' "$0"; exit 0 ;;
    *) fail "unknown argument: $1 (try --help)" ;;
  esac
  shift
done
case "$version" in
  ""|v*) ;;
  *) fail "--version takes the tag as published, e.g. v1.2.3 (got '$version')" ;;
esac

# --- which asset ------------------------------------------------------------
os=$(uname -s); arch=$(uname -m)
case "$os/$arch" in
  Linux/x86_64) asset="csf-linux-x64" ;;
  Darwin/arm64) asset="csf-osx-arm64" ;;
  Linux/*|Darwin/*) fail "no prebuilt binary for $os/$arch yet; build from source with scripts/install-local.sh" ;;
  *) fail "unsupported platform $os/$arch; on Windows use scripts/install.ps1" ;;
esac

# --- where from -------------------------------------------------------------
if [ -n "${CSF_RELEASE_URL:-}" ]; then
  base_url=${CSF_RELEASE_URL%/}
  [ -z "$version" ] || log "WARN: --version is ignored when CSF_RELEASE_URL is set" >&2
elif [ -n "$version" ]; then
  base_url="$release_repo/releases/download/$version"
else
  base_url="$release_repo/releases/latest/download"
fi
case "$base_url" in
  https://*|http://*) ;;
  *) fail "release URL '$base_url' is not an http(s) URL" ;;
esac

install_dir="${CSF_INSTALL_DIR:-$HOME/.local/bin}"

log "download:   $base_url/$asset"
log "checksums:  $base_url/SHA256SUMS"
log "install to: $install_dir/csf"
if $dry_run; then
  log "dry run: nothing downloaded"
  exit 0
fi

# --- download ---------------------------------------------------------------
command -v curl >/dev/null || fail "curl is required"
auth=()
if [ -n "${CSF_RELEASE_TOKEN:-}" ]; then
  auth=(-H "Authorization: token $CSF_RELEASE_TOKEN")
fi
fetch() { curl -sSL --fail-with-body ${auth[@]+"${auth[@]}"} "$@"; }

work=$(mktemp -d "${TMPDIR:-/tmp}/csf-install.XXXXXX")
trap 'rm -rf "$work"' EXIT

log "downloading $asset"
fetch -o "$work/$asset" "$base_url/$asset" ||
  fail "download failed: $base_url/$asset (is there a release? see $release_repo/releases)"
fetch -o "$work/SHA256SUMS" "$base_url/SHA256SUMS" || fail "download failed: $base_url/SHA256SUMS"

# --- verify -----------------------------------------------------------------
expected=$(awk -v f="$asset" '$2 == f { print $1 }' "$work/SHA256SUMS")
[ -n "$expected" ] || fail "SHA256SUMS lists no entry for $asset"
if command -v sha256sum >/dev/null; then
  actual=$(sha256sum "$work/$asset" | awk '{ print $1 }')
else
  actual=$(shasum -a 256 "$work/$asset" | awk '{ print $1 }')
fi
[ "$actual" = "$expected" ] || fail "checksum mismatch for $asset: expected $expected, got $actual"
log "checksum verified"

# --- install ----------------------------------------------------------------
mkdir -p "$install_dir"
install -m 755 "$work/$asset" "$install_dir/csf"
log "installed $("$install_dir/csf" --version) -> $install_dir/csf"
log "licence: PolyForm Noncommercial 1.0.0; business use needs a commercial licence (COMMERCIAL-LICENSE.md in the release)"

case ":$PATH:" in
  *":$install_dir:"*) ;;
  *) log "WARN: $install_dir is not on PATH; add to your shell profile: export PATH=\"$install_dir:\$PATH\"" >&2 ;;
esac
