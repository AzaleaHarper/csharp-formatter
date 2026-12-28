#!/usr/bin/env bash
# aot-parity-check.sh — the NativeAOT binary must format as the tested JIT build does, and the same whether a
# file's lines end in LF or in CRLF.
#
#   scripts/aot-parity-check.sh <aot-csf> <jit-csf.dll> <folder-with-files> [more folders...]
#
# 1. Parity. Copies every .cs, .cshtml and project file under the folders (a golden case's input and expected file,
#    named after the case) into two fresh folders, formats one with the AOT binary and one with the JIT build
#    (--no-daemon --no-workspace, so the files stand alone and bind the host BCL), and compares them byte
#    for byte.
# 2. Line endings. Formats a third copy, every line ending turned into CRLF, with the AOT binary. Each line
#    of the result must still end in CRLF, and with the CRs taken out the result must be the first one,
#    byte for byte: a Windows checkout (core.autocrlf) and a Linux checkout of one commit format alike.
# 3. With CSF_PARITY_MANIFEST=<file> in the environment: writes one line per file the AOT binary formatted,
#    "<git blob id><TAB><name>", sorted by name. The release workflow compares the manifests of the Linux,
#    the Windows and the macOS binary, which must be the same file.
#
# Exit 0 when all of that holds and every run exited 0; exit 1 otherwise, naming the first differing files.
# Runs under the bash of each release runner: Linux, macOS (bash 3.2, BSD tools) and Git for Windows.
# Needs perl for the line endings (see to_crlf below); exit 2 when the tools of the shell cannot be used.
#
# Why: the AOT binary once bound no BCL for a file outside a project (its trusted-platform list is
# empty) and formatted 22 of the golden inputs differently from the JIT build CI tests (audit AOT1); and
# until December 2026 csf wrote LF into a CRLF file, or refused it when it held a multi-line doc comment.
set -u
if [ $# -lt 3 ]; then sed -n 2,24p "$0"; exit 2; fi
[ -x "$1" ] || { echo "aot-parity-check: $1 is not an executable" >&2; exit 2; }
[ -f "$2" ] || { echo "aot-parity-check: $2 is not a file" >&2; exit 2; }
# absolute, because the runs happen inside the copies
aot=$(realpath "$1"); jit=$(realpath "$2"); shift 2
manifest=${CSF_PARITY_MANIFEST:-}
[ -z "$manifest" ] || manifest=$(cd "$(dirname "$manifest")" && pwd)/$(basename "$manifest")

# The line endings, all three on standard input and through perl with binmode, which reads and writes
# bytes on every system. awk cannot do this everywhere: the awk of Git for Windows reads its input in
# text mode, so a CRLF reaches the awk program as LF (gawk, posix/gawkmisc.c, under MSYS).
#   to_crlf          ends every line in CRLF: a line that ends in CRLF already stays as it is, and a last
#                    line without a line break gets one
#   crlf_lines_only  says whether every line ends in CRLF and holds no other CR
#   without_cr       takes every CR out
to_crlf() { perl -e 'binmode STDIN; binmode STDOUT; while (<STDIN>) { s/\r?\n\z//; print $_, "\r\n" }'; }
crlf_lines_only() { perl -e 'binmode STDIN; while (<STDIN>) { exit 1 unless s/\r\n\z//; exit 1 if /\r/ } exit 0'; }
without_cr() { perl -e 'binmode STDIN; binmode STDOUT; while (<STDIN>) { tr/\r//d; print }'; }
# A shell whose tools hide or add a CR would make every file look right, or wrong, so the three are
# tried on made-up lines first, and a trial that fails says which one and what came out.
bytes() { od -An -tx1 | tr -d ' \n'; }
tool_check() { # <what> <expected> <got>
  [ "$2" = "$3" ] && return 0
  echo "aot-parity-check: the line-ending check cannot run in this shell: $1 gave $3, not $2 (perl: $(command -v perl || echo not found))" >&2
  exit 2
}
tool_check "to_crlf on LF lines and a last line without a break" 610d0a620d0a "$(printf 'a\nb' | to_crlf | bytes)"
tool_check "to_crlf on CRLF lines" 610d0a620d0a "$(printf 'a\r\nb\r\n' | to_crlf | bytes)"
tool_check "without_cr" 610a620a "$(printf 'a\r\nb\r\n' | without_cr | bytes)"
tool_check "crlf_lines_only on CRLF lines" 0 "$(printf 'a\r\nb\r\n' | crlf_lines_only; echo $?)"
tool_check "crlf_lines_only on a line that ends in LF" 1 "$(printf 'a\nb\r\n' | crlf_lines_only; echo $?)"
tool_check "crlf_lines_only on a CR inside a line" 1 "$(printf 'a\rb\r\n' | crlf_lines_only; echo $?)"

work=$(mktemp -d "${TMPDIR:-/tmp}/csf-aot-parity.XXXXXX")
trap 'rm -rf "$work"' EXIT
mkdir -p "$work/aot" "$work/jit" "$work/crlf"
count=0
for folder in "$@"; do
  while IFS= read -r -d '' file; do
    rel=${file#"$folder"/}
    name=${rel//\//_}
    cp "$file" "$work/aot/$name" && to_crlf < "$file" > "$work/crlf/$name" \
      && printf '%s\n' "$name" >> "$work/names" && count=$((count + 1))
  done < <(find "$folder" \( -name '*.cs' -o -name '*.cshtml' -o -name '*.*proj' -o -name '*.props' -o -name '*.targets' -o -name '*.slnx' \) -not -path '*/bin/*' -not -path '*/obj/*' -print0 | sort -z)
done
[ "$count" -gt 0 ] || { echo "aot-parity-check: no .cs, .cshtml or project files under: $*" >&2; exit 2; }
cp -R "$work/aot/." "$work/jit"
(cd "$work/aot" && "$aot" --no-daemon --no-workspace . > "$work/aot.log" 2>&1); rc_aot=$?
(cd "$work/jit" && dotnet "$jit" --no-daemon --no-workspace . > "$work/jit.log" 2>&1); rc_jit=$?
(cd "$work/crlf" && "$aot" --no-daemon --no-workspace . > "$work/crlf.log" 2>&1); rc_crlf=$?
differing=$(diff -rq "$work/aot" "$work/jit" | wc -l | tr -d ' ')
echo "aot-parity-check: $count files; aot rc=$rc_aot ($(grep -c '^formatted' "$work/aot.log") formatted); jit rc=$rc_jit ($(grep -c '^formatted' "$work/jit.log") formatted); differing: $differing"
if [ "$rc_aot" != 0 ] || [ "$rc_jit" != 0 ]; then
  echo "--- aot log (tail):"; tail -5 "$work/aot.log"; echo "--- jit log (tail):"; tail -5 "$work/jit.log"
  exit 1
fi
if [ "$differing" != 0 ]; then
  diff -rq "$work/aot" "$work/jit" | head -20
  first=$(diff -rq "$work/aot" "$work/jit" | head -1 | awk '{print $2}')
  [ -n "$first" ] && diff -u "$first" "$work/jit/${first##*/}" | head -40
  exit 1
fi

# Line endings: the CRLF copy keeps CRLF on every line and is otherwise the LF result.
not_crlf=0; not_same=0; first_not_crlf=; first_not_same=
for file in "$work/crlf"/*; do
  name=${file##*/}
  if ! crlf_lines_only < "$file"; then
    not_crlf=$((not_crlf + 1)); [ -n "$first_not_crlf" ] || first_not_crlf=$name
  fi
  if ! without_cr < "$file" | cmp -s - "$work/aot/$name"; then
    not_same=$((not_same + 1)); [ -n "$first_not_same" ] || first_not_same=$name
  fi
done
echo "aot-parity-check: the same $count files with CRLF line endings; aot rc=$rc_crlf ($(grep -c '^formatted' "$work/crlf.log") formatted); no longer CRLF on every line: $not_crlf; differing from the LF result: $not_same"
if [ "$rc_crlf" != 0 ]; then
  echo "--- aot log of the CRLF copy (tail):"; tail -5 "$work/crlf.log"
  exit 1
fi
if [ "$not_crlf" != 0 ]; then
  echo "--- $first_not_crlf: the first lines that do not end in CRLF, or hold a CR elsewhere (line number, text):"
  perl -e 'binmode STDIN; while (<STDIN>) { my $text = $_; next if $text =~ s/\r\n\z// && $text !~ /\r/;
    $text =~ s/\n\z//; $text =~ s/\r/<CR>/g; print "$.: $text\n"; last if ++$shown == 5 }' \
    < "$work/crlf/$first_not_crlf"
  exit 1
fi
if [ "$not_same" != 0 ]; then
  echo "--- $first_not_same: CRLF result (CRs taken out) against the LF result:"
  without_cr < "$work/crlf/$first_not_same" | diff -u - "$work/aot/$first_not_same" | head -40
  exit 1
fi

if [ -n "$manifest" ]; then
  LC_ALL=C sort "$work/names" > "$work/sorted"
  (cd "$work/aot" && git hash-object --no-filters --stdin-paths < "$work/sorted") | paste - "$work/sorted" > "$manifest"
  listed=$(awk -F '\t' 'length($1) >= 40 && $2 != ""' "$manifest" | wc -l | tr -d ' ')
  if [ "$listed" != "$count" ]; then
    echo "aot-parity-check: the manifest $manifest lists $listed files with a blob id, of $count" >&2
    exit 1
  fi
  echo "aot-parity-check: manifest of $count files written to $manifest"
fi
