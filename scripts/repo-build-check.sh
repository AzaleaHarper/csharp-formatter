#!/usr/bin/env bash
# Generic version of corpus-build-check.sh: run csf over an arbitrary C#
# repo and verify it introduces no net-new compile errors. Same
# before/after fingerprint-diff methodology — the repo may have its own
# pre-existing errors (missing source-generator output csf can't run,
# platform-specific TFMs, etc.) and only csf-attributable regressions fail.
#
# Usage: repo-build-check.sh <repo-dir> [build-target]
#   <repo-dir>     path to a restored C# repo (a .sln or the dir to build)
#   [build-target] optional explicit .sln/.csproj to build (default: repo-dir)
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
TARGET_REPO="${1:?usage: repo-build-check.sh <repo-dir> [build-target]}"
BUILD_TARGET="${2:-$TARGET_REPO}"

if [[ ! -d "$TARGET_REPO" ]]; then
  echo "repo not found: $TARGET_REPO" >&2
  exit 2
fi

CSF_DLL="$REPO_ROOT/src/Csf.Cli/bin/Release/net11.0/csf.dll"
if [[ ! -f "$CSF_DLL" ]]; then
  echo "==> building csf"
  dotnet build "$REPO_ROOT/src/Csf.Cli/Csf.Cli.csproj" -c Release -v quiet
fi

echo "==> restoring $BUILD_TARGET"
dotnet restore "$BUILD_TARGET" -v quiet 2>&1 | tail -1 || true

fingerprint_errors() {
  local log="$1"
  # Only `CS####` C#-compiler errors count: csf is a formatter, not a per-project
  # style linter, so a repo that enforces its own editorconfig opinions as build
  # errors (IDE####/CA#### from EnforceCodeStyleInBuild) is expected to diverge
  # from csf's output and must not be scored as a csf regression. A real break —
  # csf turning compilable code uncompilable — always surfaces as CS####.
  # `|| true` on grep: a clean baseline (0 errors) is the common case for
  # external repos, and `set -o pipefail` would otherwise kill the script
  # when grep matches nothing.
  { grep -E ': error CS[0-9]' "$log" || true; } \
    | sed -E "s|$TARGET_REPO/||g; s|\\([0-9]+,[0-9]+\\)||; s| \[[^]]+\]$||" \
    | sort -u
}

echo "==> baseline build (UNFORMATTED)"
BUILD_LOG_BEFORE="$(mktemp)"
set +e
dotnet build "$BUILD_TARGET" -c Debug -v quiet >"$BUILD_LOG_BEFORE" 2>&1
set -e
ERRORS_BEFORE_FILE="$(mktemp)"
fingerprint_errors "$BUILD_LOG_BEFORE" >"$ERRORS_BEFORE_FILE"
ERROR_COUNT_BEFORE=$(wc -l <"$ERRORS_BEFORE_FILE" | tr -d ' ')
echo "==> baseline compile errors: $ERROR_COUNT_BEFORE"

echo "==> formatting with csf"
CSF_LOG="$(mktemp)"
set +e
# --no-daemon: this is a deterministic one-shot CI check; never auto-spawn a
# daemon, never leave one lingering on the runner.
dotnet "$CSF_DLL" --no-daemon "$TARGET_REPO" >"$CSF_LOG" 2>&1
CSF_STATUS=$?
set -e
CSF_ERROR_COUNT="$(grep -cE '^error: ' "$CSF_LOG" || true)"
echo "==> csf exit status: $CSF_STATUS; per-file errors: $CSF_ERROR_COUNT"

echo "==> building the FORMATTED repo"
BUILD_LOG_AFTER="$(mktemp)"
set +e
dotnet build "$BUILD_TARGET" -c Debug -v quiet >"$BUILD_LOG_AFTER" 2>&1
set -e
ERRORS_AFTER_FILE="$(mktemp)"
fingerprint_errors "$BUILD_LOG_AFTER" >"$ERRORS_AFTER_FILE"
ERROR_COUNT_AFTER=$(wc -l <"$ERRORS_AFTER_FILE" | tr -d ' ')
echo "==> formatted compile errors: $ERROR_COUNT_AFTER"

NET_NEW_FILE="$(mktemp)"
comm -23 "$ERRORS_AFTER_FILE" "$ERRORS_BEFORE_FILE" >"$NET_NEW_FILE"
NET_NEW_COUNT=$(wc -l <"$NET_NEW_FILE" | tr -d ' ')

if [[ "$NET_NEW_COUNT" -ne 0 ]]; then
  echo "FAIL [$(basename "$TARGET_REPO")]: csf introduced $NET_NEW_COUNT new compile error(s):" >&2
  head -40 "$NET_NEW_FILE" >&2
  # Keep the csf log + after-build log next to the repo for diagnosis.
  cp "$CSF_LOG" "$TARGET_REPO/.csf-check-csf.log" 2>/dev/null || true
  cp "$NET_NEW_FILE" "$TARGET_REPO/.csf-check-net-new.txt" 2>/dev/null || true
  exit 1
fi

echo "PASS [$(basename "$TARGET_REPO")]: csf added 0 net-new errors (baseline $ERROR_COUNT_BEFORE, after $ERROR_COUNT_AFTER)."
