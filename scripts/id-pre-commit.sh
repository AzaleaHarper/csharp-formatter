#!/usr/bin/env bash
# id pre-commit hook — formats staged C# files with csf (daemon-backed).
#
# LOCAL ONLY: lives at <id>/.git/hooks/pre-commit, never committed to id.
# Source of truth: the csf repo, scripts/id-pre-commit.sh. Reinstall after
# edits with:  cp scripts/id-pre-commit.sh <id>/.git/hooks/pre-commit
#
# Design notes:
# - Daemon ON (no --no-daemon): id is large; only a warm workspace keeps the
#   hook fast. The first commit after boot/rebuild pays the cold load.
# - Partial staging (git add -p) is ABORTED, not silently absorbed: csf
#   formats the working-tree file, so re-staging would sweep your unstaged
#   hunks into the commit.
# - Ripple guard: whole-set parameter reorder can edit call sites OUTSIDE the
#   staged set. csf-caused edits to previously-clean files are staged too;
#   csf edits to files you had already dirtied abort the commit for manual
#   resolution.
# - Nothing is staged until both guards have passed, so an aborted commit
#   leaves the index as it was.
# - Paths are read NUL-separated (spaces and non-ASCII names arrive intact),
#   and a renamed file counts as staged under its new path.
#
# Tested end to end by scripts/test-hooks.sh (CI: Build & Test).
set -euo pipefail

repo_root="$(git rev-parse --show-toplevel)"
cd "$repo_root"

# Staged .cs files, minus paths a formatter must not touch.
staged=()
while IFS= read -r -d '' path; do
  case "$path" in
    bin/* | */bin/* | obj/* | */obj/*) continue ;;
    *.g.cs | *.designer.cs | *.AssemblyInfo.cs) continue ;;
  esac
  staged+=("$path")
done < <(git diff --cached --name-only -z --diff-filter=ACMR -- '*.cs')

if [[ ${#staged[@]} -eq 0 ]]; then
  exit 0
fi

if ! command -v csf >/dev/null; then
  echo "pre-commit: csf not on PATH — run scripts/install-local.sh in the csf repo" >&2
  exit 1
fi

declare -A is_staged=()
for path in "${staged[@]}"; do
  is_staged["$path"]=1
done

# Files with unstaged edits BEFORE the hook runs (usually a handful).
mapfile -d '' -t dirty_before < <(git diff --name-only -z)

# Guard 1: a staged file that also has unstaged edits (partial staging).
for path in "${dirty_before[@]}"; do
  if [[ -n "${is_staged[$path]:-}" ]]; then
    echo "pre-commit: '$path' is partially staged — csf would sweep your unstaged hunks into the commit. Stage the whole file, or commit with --no-verify. Commit aborted." >&2
    exit 1
  fi
done

# Snapshot content hashes of the dirty files so csf-caused edits to them are
# distinguishable from the user's own work (Guard 2 below).
declare -A dirty_hash=()
for path in "${dirty_before[@]}"; do
  if [[ -f "$path" ]]; then
    dirty_hash["$path"]="$(git hash-object -- "$path")"
  fi
done

if ! csf "${staged[@]}"; then
  echo "pre-commit: csf reported an error — commit aborted" >&2
  exit 1
fi

# Ripple guard (Guard 2): pick up csf's edits outside the staged set. Checked
# in full before anything is staged.
to_stage=("${staged[@]}")
mapfile -d '' -t dirty_after < <(git diff --name-only -z)
for path in "${dirty_after[@]}"; do
  if [[ -n "${is_staged[$path]:-}" ]]; then
    continue
  fi
  if [[ -n "${dirty_hash[$path]:-}" ]]; then
    if [[ "$(git hash-object -- "$path")" != "${dirty_hash[$path]}" ]]; then
      echo "pre-commit: csf modified '$path', which already had your unstaged edits — resolve manually. Nothing was staged; commit aborted." >&2
      exit 1
    fi
    continue  # the user's own dirty file; csf did not touch it
  fi
  if [[ -f "$path" ]]; then
    to_stage+=("$path")  # clean before the hook ⇒ purely csf's edit
  fi
done

git add -- "${to_stage[@]}"
exit 0
