#!/usr/bin/env bash
# Acceptance gate for the project loader: format the corpus with csf, then
# verify csf did not introduce any new compile errors. The corpus is a real
# multi-project solution with its own pre-existing errors (broken callers,
# undefined helpers, etc. that pre-date any csf work) — comparing the
# formatted-build log to a baseline taken BEFORE formatting is the only way
# to attribute an error to csf rather than to the corpus.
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

CSF_DLL="$REPO_ROOT/src/Csf.Cli/bin/Release/net11.0/csf.dll"

echo "==> restoring the corpus"
dotnet restore "$WORK_DIR" -v quiet

# Phase 1: baseline build of the UNFORMATTED corpus. Any error that fires here
# is a pre-existing corpus bug; csf is not responsible for it. Capture the
# fingerprints so we can subtract them from the post-format set.
echo "==> baseline build of the UNFORMATTED corpus"
BUILD_LOG_BEFORE="$WORK_DIR/build-before.log"
set +e
dotnet build "$WORK_DIR" -c Debug -v quiet >"$BUILD_LOG_BEFORE" 2>&1
BUILD_STATUS_BEFORE=$?
set -e

# Fingerprint = "<relative-source-path>: error CSxxxx: <message>". csf reflows
# lines, so the same logical bug appears on different (line,col) coordinates
# in the BEFORE vs. AFTER builds; stripping the parenthesised position keeps
# the fingerprint stable. The trailing `[csproj]` marker and the absolute
# work-dir prefix are also stripped so the same error in different temp dirs
# compares equal.
fingerprint_errors() {
  local log="$1"
  # `|| true` on grep: a CLEAN baseline (0 errors) is now the common case for the
  # conformed corpus, and `set -o pipefail` would otherwise kill the script when grep
  # matches nothing. (Mirrors repo-build-check.sh.)
  { grep -E ': error ' "$log" || true; } \
    | sed -E "s|$WORK_DIR/||g; s|\\([0-9]+,[0-9]+\\)||; s| \[[^]]+\]$||" \
    | sort -u
}

# Parallel of fingerprint_errors for WARNINGS. The null-forgiving `!` removal rule's
# worst case is a re-introduced nullable warning (never a compile error), so a net-new
# warning is the only signal that a `!` was wrongly dropped — this gate is that rule's
# safety net. Same position-stripping sed so the same warning compares equal across the
# BEFORE/AFTER builds despite csf reflowing line breaks.
fingerprint_warnings() {
  local log="$1"
  { grep -E ': warning ' "$log" || true; } \
    | sed -E "s|$WORK_DIR/||g; s|\\([0-9]+,[0-9]+\\)||; s| \[[^]]+\]$||" \
    | sort -u
}

ERRORS_BEFORE_FILE="$WORK_DIR/errors-before.txt"
fingerprint_errors "$BUILD_LOG_BEFORE" >"$ERRORS_BEFORE_FILE"
ERROR_COUNT_BEFORE=$(wc -l <"$ERRORS_BEFORE_FILE" | tr -d ' ')

WARNINGS_BEFORE_FILE="$WORK_DIR/warnings-before.txt"
fingerprint_warnings "$BUILD_LOG_BEFORE" >"$WARNINGS_BEFORE_FILE"
WARNING_COUNT_BEFORE=$(wc -l <"$WARNINGS_BEFORE_FILE" | tr -d ' ')
echo "==> baseline build exit status: $BUILD_STATUS_BEFORE; compile errors: $ERROR_COUNT_BEFORE; warnings: $WARNING_COUNT_BEFORE"

echo "==> formatting the corpus with csf"
# csf exits 2 when any file errors (e.g. parse failures, round-trip mismatches).
# The build phase still needs to run so we can see whether what _did_ format
# compiles — so the formatter's exit code is captured, not fatal.
CSF_LOG="$WORK_DIR/csf.log"
set +e
# --no-daemon: deterministic one-shot CI check; no auto-spawned daemon.
dotnet "$CSF_DLL" --no-daemon "$WORK_DIR" >"$CSF_LOG" 2>&1
CSF_STATUS=$?
set -e
CSF_ERROR_COUNT="$(grep -cE '^error: ' "$CSF_LOG" || true)"
echo "==> csf exit status: $CSF_STATUS; per-file errors: $CSF_ERROR_COUNT"

# Phase 2: build of the FORMATTED corpus. Any error here that was NOT in the
# baseline is net-new — csf introduced it.
echo "==> building the FORMATTED corpus"
BUILD_LOG_AFTER="$WORK_DIR/build-after.log"
set +e
dotnet build "$WORK_DIR" -c Debug -v quiet >"$BUILD_LOG_AFTER" 2>&1
BUILD_STATUS_AFTER=$?
set -e

ERRORS_AFTER_FILE="$WORK_DIR/errors-after.txt"
fingerprint_errors "$BUILD_LOG_AFTER" >"$ERRORS_AFTER_FILE"
ERROR_COUNT_AFTER=$(wc -l <"$ERRORS_AFTER_FILE" | tr -d ' ')

WARNINGS_AFTER_FILE="$WORK_DIR/warnings-after.txt"
fingerprint_warnings "$BUILD_LOG_AFTER" >"$WARNINGS_AFTER_FILE"
WARNING_COUNT_AFTER=$(wc -l <"$WARNINGS_AFTER_FILE" | tr -d ' ')
echo "==> formatted build exit status: $BUILD_STATUS_AFTER; compile errors: $ERROR_COUNT_AFTER; warnings: $WARNING_COUNT_AFTER"

# Diff the fingerprint sets:
#   net-new errors = present in AFTER but not in BEFORE.
#   errors fixed   = present in BEFORE but not in AFTER (csf incidentally
#                    resolved them, typically by reflowing a line break that
#                    was hiding a downstream syntactic recovery).
NET_NEW_FILE="$WORK_DIR/net-new-errors.txt"
FIXED_FILE="$WORK_DIR/fixed-errors.txt"
comm -23 "$ERRORS_AFTER_FILE" "$ERRORS_BEFORE_FILE" >"$NET_NEW_FILE"
comm -13 "$ERRORS_AFTER_FILE" "$ERRORS_BEFORE_FILE" >"$FIXED_FILE"

NET_NEW_COUNT=$(wc -l <"$NET_NEW_FILE" | tr -d ' ')
FIXED_COUNT=$(wc -l <"$FIXED_FILE" | tr -d ' ')
UNCHANGED_COUNT=$((ERROR_COUNT_AFTER - NET_NEW_COUNT))

if [[ "$NET_NEW_COUNT" -ne 0 ]]; then
  echo "FAIL: csf introduced $NET_NEW_COUNT new compile error(s):" >&2
  head -40 "$NET_NEW_FILE" >&2
  exit 1
fi

# Same diff for WARNINGS: a warning present AFTER but not BEFORE is net-new and means
# csf re-introduced a suppressed diagnostic — the null-forgiving rule's failure mode.
NET_NEW_WARNINGS_FILE="$WORK_DIR/net-new-warnings.txt"
comm -23 "$WARNINGS_AFTER_FILE" "$WARNINGS_BEFORE_FILE" >"$NET_NEW_WARNINGS_FILE"
NET_NEW_WARNINGS_COUNT=$(wc -l <"$NET_NEW_WARNINGS_FILE" | tr -d ' ')

if [[ "$NET_NEW_WARNINGS_COUNT" -ne 0 ]]; then
  echo "FAIL: csf introduced $NET_NEW_WARNINGS_COUNT new warning(s):" >&2
  head -40 "$NET_NEW_WARNINGS_FILE" >&2
  exit 1
fi

echo "PASS: csf removed $FIXED_COUNT, added 0, left $UNCHANGED_COUNT pre-existing error(s) unchanged; 0 net-new warning(s)."
