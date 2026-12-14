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
#
# Exit status: 0 PASS; 1 FAIL (csf added a compile error, or csf itself failed);
# 2 nothing to judge (no such repo, or a baseline build that compiled no project).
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

# Every file the check writes goes here, and none outlives it.
WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT

# A failed restore is not fatal on its own: the projects it did restore can still
# be judged, and a baseline that compiled nothing is caught below.
echo "==> restoring $BUILD_TARGET"
set +e
dotnet restore "$BUILD_TARGET" -v quiet >"$WORK_DIR/restore.log" 2>&1
RESTORE_STATUS=$?
set -e
echo "==> restore exit status: $RESTORE_STATUS"
if [[ "$RESTORE_STATUS" -ne 0 ]]; then
  tail -5 "$WORK_DIR/restore.log"
fi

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

# At minimal verbosity every project that builds prints "<name> -> <output>" (quiet
# prints nothing for it), so these lines count the projects a build compiled.
count_built_projects() {
  { grep -cE '^ +[^ ].* -> /' "$1" || true; }
}

# The compiler ran for some project when one built, or when it reported an error in a
# C# source file. A build with neither stopped before the compiler (an ambiguous or
# missing project, a failed restore, a target that fails first): the build after csf
# would stop the same way, so it can say nothing about csf.
compiled_anything() {
  grep -qE '^ +[^ ].* -> /|\.cs\([0-9]+,[0-9]+\): error ' "$1"
}

echo "==> baseline build (UNFORMATTED)"
BUILD_LOG_BEFORE="$WORK_DIR/build-before.log"
set +e
dotnet build "$BUILD_TARGET" -c Debug -v minimal >"$BUILD_LOG_BEFORE" 2>&1
BUILD_STATUS_BEFORE=$?
set -e
ERRORS_BEFORE_FILE="$WORK_DIR/errors-before.txt"
fingerprint_errors "$BUILD_LOG_BEFORE" >"$ERRORS_BEFORE_FILE"
ERROR_COUNT_BEFORE=$(wc -l <"$ERRORS_BEFORE_FILE" | tr -d ' ')
BUILT_BEFORE="$(count_built_projects "$BUILD_LOG_BEFORE")"
echo "==> baseline build exit status: $BUILD_STATUS_BEFORE; projects built: $BUILT_BEFORE; compile errors: $ERROR_COUNT_BEFORE"

if ! compiled_anything "$BUILD_LOG_BEFORE"; then
  echo "CANNOT JUDGE [$(basename "$TARGET_REPO")]: the baseline build compiled no project (exit $BUILD_STATUS_BEFORE):" >&2
  tail -20 "$BUILD_LOG_BEFORE" >&2
  exit 2
fi

echo "==> formatting with csf"
CSF_LOG="$WORK_DIR/csf.log"
set +e
# --no-daemon: this is a deterministic one-shot CI check; never auto-spawn a
# daemon, never leave one lingering on the runner.
dotnet "$CSF_DLL" --no-daemon "$TARGET_REPO" >"$CSF_LOG" 2>&1
CSF_STATUS=$?
set -e
CSF_ERROR_COUNT="$(grep -cE '^error: ' "$CSF_LOG" || true)"
echo "==> csf exit status: $CSF_STATUS; per-file errors: $CSF_ERROR_COUNT"

# csf exits 0 when it formatted every file and 2 when it left some file alone (one
# "error:" line each). Any other status means csf crashed or gave up part way, and
# the tree it left is not a csf result.
if [[ "$CSF_STATUS" -ne 0 && "$CSF_STATUS" -ne 2 ]]; then
  echo "FAIL [$(basename "$TARGET_REPO")]: csf exited $CSF_STATUS:" >&2
  tail -20 "$CSF_LOG" >&2
  cp "$CSF_LOG" "$TARGET_REPO/.csf-check-csf.log" 2>/dev/null || true
  exit 1
fi

echo "==> building the FORMATTED repo"
BUILD_LOG_AFTER="$WORK_DIR/build-after.log"
set +e
dotnet build "$BUILD_TARGET" -c Debug -v minimal >"$BUILD_LOG_AFTER" 2>&1
BUILD_STATUS_AFTER=$?
set -e
ERRORS_AFTER_FILE="$WORK_DIR/errors-after.txt"
fingerprint_errors "$BUILD_LOG_AFTER" >"$ERRORS_AFTER_FILE"
ERROR_COUNT_AFTER=$(wc -l <"$ERRORS_AFTER_FILE" | tr -d ' ')
BUILT_AFTER="$(count_built_projects "$BUILD_LOG_AFTER")"
echo "==> formatted build exit status: $BUILD_STATUS_AFTER; projects built: $BUILT_AFTER; compile errors: $ERROR_COUNT_AFTER"

NET_NEW_FILE="$WORK_DIR/net-new.txt"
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

if [[ "$CSF_ERROR_COUNT" -ne 0 ]]; then
  echo "==> files csf left as they were:"
  { grep -E '^error: ' "$CSF_LOG" || true; } | head -20
fi
echo "PASS [$(basename "$TARGET_REPO")]: csf added 0 net-new errors (baseline $ERROR_COUNT_BEFORE, after $ERROR_COUNT_AFTER; csf exit $CSF_STATUS)."
