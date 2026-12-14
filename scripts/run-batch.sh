#!/usr/bin/env bash
# Batch viability sweep: shallow-clone each repo from scripts/external-repos.list,
# run repo-build-check.sh over it, and collect PASS/FAIL results. A single repo
# failure does NOT abort the batch — all 20 are attempted.
#
# Usage: run-batch.sh
#   CSF_KEEP_WORKDIR=1   keep the per-repo clone dirs for diagnosis (mirroring
#                        corpus-build-check.sh / corpus tests convention)
#   TMPDIR=/var/tmp      (default) scratch space; /tmp is a small tmpfs on this
#                        machine so /var/tmp is safer for 20 shallow clones
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
REPOS_LIST="$SCRIPT_DIR/external-repos.list"

if [[ ! -f "$REPOS_LIST" ]]; then
  echo "repo list not found: $REPOS_LIST" >&2
  exit 2
fi

# Build csf once up front so each per-repo check can skip the build step.
CSF_DLL="$REPO_ROOT/src/Csf.Cli/bin/Release/net11.0/csf.dll"
if [[ ! -f "$CSF_DLL" ]]; then
  echo "==> building csf"
  dotnet build "$REPO_ROOT/src/Csf.Cli/Csf.Cli.csproj" -c Release -v quiet
fi

# Scratch root for all clones in this run.
BATCH_TMPDIR="${TMPDIR:-/var/tmp}"
BATCH_WORK_DIR="$(mktemp -d -p "$BATCH_TMPDIR")"
if [[ -z "${CSF_KEEP_WORKDIR:-}" ]]; then
  trap 'rm -rf "$BATCH_WORK_DIR"' EXIT
else
  trap 'echo "==> kept batch work dir: $BATCH_WORK_DIR" >&2' EXIT
fi

PASSED=()
FAILED=()
TOTAL=0

while IFS= read -r line; do
  # Skip blank lines and comment lines.
  [[ -z "$line" || "$line" == \#* ]] && continue

  OWNER_REPO="$line"
  REPO_NAME="${OWNER_REPO##*/}"
  CLONE_DIR="$BATCH_WORK_DIR/$REPO_NAME"
  TOTAL=$(( TOTAL + 1 ))

  echo ""
  echo "==> [$TOTAL] $OWNER_REPO"

  # Shallow-clone into the batch scratch dir.
  set +e
  git clone --depth 1 --quiet "https://github.com/$OWNER_REPO.git" "$CLONE_DIR" 2>&1
  CLONE_STATUS=$?
  set -e

  if [[ "$CLONE_STATUS" -ne 0 ]]; then
    echo "FAIL [$REPO_NAME]: git clone failed (exit $CLONE_STATUS)" >&2
    FAILED+=("$OWNER_REPO (clone failed)")
    continue
  fi

  # Run the per-repo check; capture status without aborting the batch.
  set +e
  bash "$SCRIPT_DIR/repo-build-check.sh" "$CLONE_DIR" 2>&1
  CHECK_STATUS=$?
  set -e

  # repo-build-check.sh exits 0 on PASS, 1 on FAIL and 2 when it has nothing to judge.
  if [[ "$CHECK_STATUS" -eq 0 ]]; then
    PASSED+=("$OWNER_REPO")
  elif [[ "$CHECK_STATUS" -eq 2 ]]; then
    FAILED+=("$OWNER_REPO (could not be judged)")
  else
    FAILED+=("$OWNER_REPO")
  fi

  # Clean up clone unless the caller asked to keep it.
  if [[ -z "${CSF_KEEP_WORKDIR:-}" ]]; then
    rm -rf "$CLONE_DIR"
  fi

done <"$REPOS_LIST"

PASS_COUNT=${#PASSED[@]}
FAIL_COUNT=${#FAILED[@]}

echo ""
echo "=============================="
echo "SUMMARY: $PASS_COUNT/$TOTAL PASSED."
if [[ "$FAIL_COUNT" -gt 0 ]]; then
  echo "Failures:"
  for repo in "${FAILED[@]}"; do
    echo "  - $repo"
  done
fi
echo "=============================="

[[ "$FAIL_COUNT" -eq 0 ]]
