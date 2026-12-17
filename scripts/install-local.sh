#!/usr/bin/env bash
# csf install from source — AOT-publish the CLI from this clone and put `csf` on PATH.
#
# Usage: scripts/install-local.sh
#
# This is the from-source path, for working on csf itself: it needs the .NET SDK.
# To install a prebuilt release binary instead (no SDK), run scripts/install.sh.
#
# Publishes src/Csf.Cli as a NativeAOT linux-x64 binary (the same flags CI's
# 'NativeAOT Publish' job uses) and installs it to ~/.local/bin/csf. Safe to
# re-run after any csf change: the daemon's build-identity version guard
# restarts a stale warm server on the next csf invocation, so an updated
# binary never talks to an old daemon.
set -euo pipefail

repo_root="$(git rev-parse --show-toplevel)"
cd "$repo_root"

install_dir="${HOME}/.local/bin"
publish_dir="publish/linux-x64"

echo "[install-local] publishing NativeAOT (Release, linux-x64)…"
dotnet publish src/Csf.Cli/Csf.Cli.csproj -c Release -r linux-x64 \
  -p:PublishAot=true -p:StripSymbols=true -o "$publish_dir" --nologo -v quiet

mkdir -p "$install_dir"
install -m 755 "$publish_dir/csf" "$install_dir/csf"

echo "[install-local] installed $("$install_dir/csf" --version) → $install_dir/csf"

case ":$PATH:" in
  *":$install_dir:"*) ;;
  *) echo "[install-local] WARN: $install_dir is not on PATH — add it to your shell profile" >&2 ;;
esac
