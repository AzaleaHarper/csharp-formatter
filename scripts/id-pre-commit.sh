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
set -euo pipefail

repo_root="$(git rev-parse --show-toplevel)"
cd "$repo_root"

# Staged .cs files, minus paths a formatter must not touch.
mapfile -t staged < <(
  git diff --cached --name-only --diff-filter=ACM -- '*.cs' \
    | grep -vE '(^|/)(bin|obj)/' \
    | grep -vE '\.(g|designer)\.cs$' \
    | grep -vE '\.AssemblyInfo\.cs$' \
    | grep -vE '(^|/)GlobalUsings\.g\.cs$' \
    || true
)

if [[ ${#staged[@]} -eq 0 ]]; then
  exit 0
fi

if ! command -v csf >/dev/null; then
  echo "pre-commit: csf not on PATH — run scripts/install-local.sh in the csf repo" >&2
  exit 1
fi

# Files with unstaged edits BEFORE the hook runs (usually a handful).
mapfile -t dirty_before < <(git diff --name-only)

# Guard 1: a staged file that also has unstaged edits (partial staging).
for file in "${dirty_before[@]}"; do
  for staged_file in "${staged[@]}"; do
    if [[ "$file" == "$staged_file" ]]; then
      echo "pre-commit: '$file' is partially staged — csf would sweep your unstaged hunks into the commit. Stage the whole file, or commit with --no-verify. Commit aborted." >&2
      exit 1
    fi
  done
done

# Snapshot content hashes of the dirty files so csf-caused edits to them are
# distinguishable from the user's own work (Guard 2 below).
declare -A dirty_hash_before=()
for file in "${dirty_before[@]}"; do
  [[ -f "$file" ]] || continue
  dirty_hash_before["$file"]="$(git hash-object -- "$file")"
done

if ! csf "${staged[@]}"; then
  echo "pre-commit: csf reported an error — commit aborted" >&2
  exit 1
fi

git add -- "${staged[@]}"

# Ripple guard (Guard 2): pick up csf's edits outside the staged set.
mapfile -t dirty_after < <(git diff --name-only)
for file in "${dirty_after[@]}"; do
  [[ -f "$file" ]] || continue
  if [[ -n "${dirty_hash_before[$file]:-}" ]]; then
    if [[ "$(git hash-object -- "$file")" != "${dirty_hash_before[$file]}" ]]; then
      echo "pre-commit: csf modified '$file', which already had your unstaged edits — resolve manually. Commit aborted." >&2
      exit 1
    fi
    continue  # the user's own dirty file; csf did not touch it
  fi
  git add -- "$file"  # clean before the hook ⇒ purely csf's edit — stage it
done

exit 0
