#!/usr/bin/env bash
# aot-parity-check.sh — the NativeAOT binary and the JIT build must format the same input the same way.
#
#   scripts/aot-parity-check.sh <aot-csf> <jit-csf.dll> <folder-with-.cs-files> [more folders...]
#
# Copies every .cs file under the folders (a golden case's input.cs and expected.cs, named after the case) into two
# fresh folders, formats one with the AOT binary and one with the JIT build (--no-daemon --no-workspace,
# so the files stand alone and bind the host BCL), and compares them byte for byte. Exit 0 when the two
# trees are identical and both runs exited 0; exit 1 otherwise, naming the first differing files.
#
# Why: the AOT binary once bound no BCL for a file outside a project (its trusted-platform list is
# empty) and formatted 22 of the golden inputs differently from the JIT build CI tests (audit AOT1).
set -u
if [ $# -lt 3 ]; then sed -n 2,13p "$0"; exit 2; fi
[ -x "$1" ] || { echo "aot-parity-check: $1 is not an executable" >&2; exit 2; }
[ -f "$2" ] || { echo "aot-parity-check: $2 is not a file" >&2; exit 2; }
# absolute, because the runs happen inside the copies
aot=$(realpath "$1"); jit=$(realpath "$2"); shift 2
work=$(mktemp -d "${TMPDIR:-/tmp}/csf-aot-parity.XXXXXX")
trap 'rm -rf "$work"' EXIT
mkdir -p "$work/aot" "$work/jit"
count=0
for folder in "$@"; do
  while IFS= read -r -d '' file; do
    rel=${file#"$folder"/}
    name=$(printf '%s' "$rel" | tr '/' '_')
    cp "$file" "$work/aot/$name" && cp "$file" "$work/jit/$name" && count=$((count + 1))
  done < <(find "$folder" -name '*.cs' -not -path '*/bin/*' -not -path '*/obj/*' -print0 | sort -z)
done
[ "$count" -gt 0 ] || { echo "aot-parity-check: no .cs files under: $*" >&2; exit 2; }
(cd "$work/aot" && "$aot" --no-daemon --no-workspace . > "$work/aot.log" 2>&1); rc_aot=$?
(cd "$work/jit" && dotnet "$jit" --no-daemon --no-workspace . > "$work/jit.log" 2>&1); rc_jit=$?
differing=$(diff -rq "$work/aot" "$work/jit" | wc -l)
echo "aot-parity-check: $count files; aot rc=$rc_aot ($(grep -c '^formatted' "$work/aot.log") formatted); jit rc=$rc_jit ($(grep -c '^formatted' "$work/jit.log") formatted); differing: $differing"
if [ "$rc_aot" != 0 ] || [ "$rc_jit" != 0 ]; then
  echo "--- aot log (tail):"; tail -5 "$work/aot.log"; echo "--- jit log (tail):"; tail -5 "$work/jit.log"
  exit 1
fi
if [ "$differing" != 0 ]; then
  diff -rq "$work/aot" "$work/jit" | head -20
  first=$(diff -rq "$work/aot" "$work/jit" | head -1 | awk '{print $2}')
  [ -n "$first" ] && diff -u "$first" "$work/jit/$(basename "$first")" | head -40
  exit 1
fi
