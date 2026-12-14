#!/usr/bin/env bash
# csf pre-commit hook for a repository that uses csf — formats staged C# files (daemon-backed).
#
# LOCAL ONLY: lives at <repo>/.git/hooks/pre-commit, never committed to that repository.
# Source of truth: the csf repo, scripts/csf-pre-commit.sh. Reinstall after
# edits with:  cp scripts/csf-pre-commit.sh <repo>/.git/hooks/pre-commit
#
# Design notes:
# - Daemon ON (no --no-daemon): the run goes to the background server, whose
#   warm process starts it sooner than a fresh csf would. Each run still loads
#   its own workspace (letting runs reuse the server's workspace sessions is a
#   later step); the first commit after a boot or a rebuild starts the server.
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
# - A commit that concludes a merge, cherry-pick or revert, or that is made
#   while a rebase is stopped, leaves its files as they are: git's own
#   --continue never runs this hook, and formatting there would bury the merged
#   or replayed changes in csf's edits.
# - CSF_HOOK=check reports the staged files csf would format, changes nothing
#   and lets the commit through, a partially staged file included. --no-verify
#   skips the hook altogether.
#
# Tested end to end by scripts/test-hooks.sh (CI: Build & Test).
set -euo pipefail

repo_root="$(git rev-parse --show-toplevel)"
cd "$repo_root"

# CSF_HOOK=check reports instead of formatting; any other value is a typo, not a mode.
mode="${CSF_HOOK:-format}"
if [[ "$mode" != format && "$mode" != check ]]; then
  echo "pre-commit: CSF_HOOK=$mode is not a mode: set CSF_HOOK=check to report without formatting, or leave it unset. Commit aborted." >&2
  exit 1
fi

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

# A commit that concludes a merge, cherry-pick or revert, or one made while a
# rebase is stopped: git keeps that state in these files, a rebase in a folder.
for state in MERGE_HEAD CHERRY_PICK_HEAD REVERT_HEAD rebase-merge rebase-apply; do
  if [[ -e "$(git rev-parse --git-path "$state")" ]]; then
    case "$state" in
      MERGE_HEAD) what="concludes a merge" ;;
      CHERRY_PICK_HEAD) what="concludes a cherry-pick" ;;
      REVERT_HEAD) what="concludes a revert" ;;
      *) what="is made while a rebase is stopped" ;;
    esac
    echo "pre-commit: this commit $what, so csf leaves its files as they are, as git's --continue would. Format the files you resolved before you push." >&2
    exit 0
  fi
done

if ! command -v csf >/dev/null; then
  echo "pre-commit: csf not on PATH — run scripts/install-local.sh in the csf repo" >&2
  exit 1
fi

# CSF_HOOK=check: csf --check lists what it would change; the commit goes ahead
# as staged whatever it finds.
if [[ "$mode" == check ]]; then
  rc=0
  csf --check "${staged[@]}" || rc=$?
  case $rc in
    0) ;;
    1) echo "pre-commit: CSF_HOOK=check: csf would format the files listed above; committed as staged." >&2 ;;
    *) echo "pre-commit: CSF_HOOK=check: csf could not check every file (exit $rc); committed as staged." >&2 ;;
  esac
  exit 0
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
    echo "pre-commit: '$path' is partially staged — csf would sweep your unstaged hunks into the commit. Stage the whole file, or commit it as staged with CSF_HOOK=check (csf reports, changes nothing) or --no-verify. Commit aborted." >&2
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
