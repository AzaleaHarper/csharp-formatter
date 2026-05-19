#!/usr/bin/env bash
# Acceptance gate for the project loader: format the corpus with csf, then build
# it with dotnet, and assert zero compile errors. The corpus is a real multi-project
# solution, so a stale reorder that breaks compilation surfaces here.
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
CORPUS_SRC="${CSF_CORPUS_ROOT:-$HOME/nas/projects/id}"
WORK_DIR="$(mktemp -d)"
if [[ -z "${CSF_KEEP_WORKDIR:-}" ]]; then
  trap 'rm -rf "$WORK_DIR"' EXIT
else
  trap 'echo "==> kept work dir: $WORK_DIR" >&2' EXIT
fi

if [[ ! -d "$CORPUS_SRC" ]]; then
  echo "corpus not found at $CORPUS_SRC — set CSF_CORPUS_ROOT" >&2
  exit 2
fi

echo "==> copying corpus to $WORK_DIR"
cp -r "$CORPUS_SRC/." "$WORK_DIR/"

echo "==> building csf"
dotnet build "$REPO_ROOT/src/Csf.Cli/Csf.Cli.csproj" -c Release -v quiet

CSF_DLL="$REPO_ROOT/src/Csf.Cli/bin/Release/net9.0/csf.dll"

echo "==> restoring the corpus"
dotnet restore "$WORK_DIR" -v quiet

echo "==> formatting the corpus with csf"
# csf exits 2 when any file errors (e.g. parse failures, round-trip mismatches).
# The build phase still needs to run so we can see whether what _did_ format
# compiles — so the formatter's exit code is captured, not fatal.
CSF_LOG="$WORK_DIR/csf.log"
set +e
dotnet "$CSF_DLL" "$WORK_DIR" >"$CSF_LOG" 2>&1
CSF_STATUS=$?
set -e
CSF_ERROR_COUNT="$(grep -cE '^error: ' "$CSF_LOG" || true)"
echo "==> csf exit status: $CSF_STATUS; per-file errors: $CSF_ERROR_COUNT"

echo "==> building the formatted corpus"
BUILD_LOG="$WORK_DIR/build.log"
set +e
dotnet build "$WORK_DIR" -c Debug -v quiet >"$BUILD_LOG" 2>&1
BUILD_STATUS=$?
set -e

ERROR_COUNT="$(grep -cE ': error ' "$BUILD_LOG" || true)"

echo "==> build exit status: $BUILD_STATUS; compile errors: $ERROR_COUNT"

if [[ "$ERROR_COUNT" -ne 0 ]]; then
  echo "FAIL: the formatted corpus has $ERROR_COUNT compile error(s):" >&2
  grep -E ': error ' "$BUILD_LOG" | head -40 >&2
  exit 1
fi

echo "PASS: the formatted corpus builds with zero compile errors."
