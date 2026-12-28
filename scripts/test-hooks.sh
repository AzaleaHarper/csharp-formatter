#!/usr/bin/env bash
# End-to-end tests of the two pre-commit hooks: .githooks/pre-commit (this repo's) and scripts/csf-pre-commit.sh
# (the work-repo hook). Each scenario commits in a fresh sandbox repo, then checks what the commit, the index and
# the working tree hold.
#
# usage: scripts/test-hooks.sh [<csf build output dir>]
#   The default is src/Csf.Cli/bin/Release/net11.0, so build src/Csf.Cli -c Release first. Needs git and the
#   dotnet SDK. csf runs in-process (CSF_NO_DAEMON=1): no daemon is started.
set -euo pipefail

repo=$(cd "$(dirname "$0")/.." && pwd)
out_dir=$(cd "${1:-$repo/src/Csf.Cli/bin/Release/net11.0}" && pwd)
if [[ ! -f "$out_dir/csf.dll" ]]; then
  echo "test-hooks: no csf.dll in $out_dir: build src/Csf.Cli -c Release first" >&2
  exit 2
fi
real_dotnet=$(command -v dotnet)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

# The work-repo hook finds csf on PATH. The in-repo hook builds csf, then runs it from
# src/Csf.Cli/bin/Release/net11.0: in a sandbox there is nothing to build, so the dotnet shim skips exactly that
# `dotnet build src/Csf.Cli`, and that folder links to the real build output.
mkdir "$work/bin"
printf '#!/usr/bin/env bash\nexec "%s" "%s/csf.dll" "$@"\n' "$real_dotnet" "$out_dir" > "$work/bin/csf"
printf '#!/usr/bin/env bash\nif [[ "${1:-} ${2:-}" == "build src/Csf.Cli" ]]; then exit 0; fi\nexec "%s" "$@"\n' "$real_dotnet" > "$work/bin/dotnet"
chmod +x "$work/bin/csf" "$work/bin/dotnet"
export PATH="$work/bin:$PATH" CSF_NO_DAEMON=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

failures=0
check() {
  local what=$1
  shift
  if "$@"; then
    echo "  ok    $what"
  else
    echo "  FAIL  $what"
    failures=$((failures + 1))
  fi
}

# sandbox <hook> <name>: cd into a fresh repo holding a small library, committed without the hook. csf reorders
# Calc.Sub(int minuend, int a), so a change to Calc.cs rewrites the caller in Use.cs.
sandbox() {
  local hook=$1 dir="$work/$2"
  mkdir -p "$dir/Lib"
  cd "$dir"
  git init -q -b main
  git config user.email hooks@example.invalid
  git config user.name hooks
  git config commit.gpgsign false
  printf 'bin/\nobj/\n' > .gitignore
  printf '<Project Sdk="Microsoft.NET.Sdk">\n  <PropertyGroup>\n    <TargetFramework>net11.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n' > Lib/Lib.csproj
  printf 'namespace Lib;\n\ninternal static class Calc\n{\n    internal static int Sub(int minuend, int a) => minuend - a;\n}\n' > Lib/Calc.cs
  printf 'namespace Lib;\n\ninternal static class Use\n{\n    internal static int Run() => Calc.Sub(5, 3);\n}\n' > Lib/Use.cs
  printf 'namespace Lib;\n\ninternal static class Extra\n{\n    internal static int One() => 1;\n}\n' > Lib/Extra.cs
  if [[ $hook == repo ]]; then
    mkdir -p .githooks src/Csf.Cli/bin/Release
    cp "$repo/.githooks/pre-commit" .githooks/pre-commit
    ln -s "$out_dir" src/Csf.Cli/bin/Release/net11.0
    git config core.hooksPath .githooks
  else
    cp "$repo/scripts/csf-pre-commit.sh" .git/hooks/pre-commit
  fi
  "$real_dotnet" restore Lib/Lib.csproj > "$work/restore.log" 2>&1
  git add -A
  git commit -q --no-verify -m base
}

commit() {  # commit <message>: runs the hook; the exit code goes to $rc, the output to $work/commit.log
  rc=0
  git commit -q -m "$1" > "$work/commit.log" 2>&1 || rc=$?
}

is_clean() { [[ -z "$(git status --porcelain)" ]]; }
committed_differs() { ! git diff --quiet HEAD~1 HEAD -- "$1"; }
reordered() {
  git show HEAD:Lib/Calc.cs > "$work/calc.cs"
  ! grep -qF 'Sub(int minuend, int a)' "$work/calc.cs"
}
formatted() { csf --check "$1" > "$work/check.log" 2>&1; }
# log_names <text>: the hook's output holds the text. When it does not, the output is shown under the text looked for,
# so a failed check says what was there instead.
log_names() {
  # csf prints a path in the system's own separators: Lib\Extra.cs on Windows.
  grep -qF "$1" <(tr '\\' '/' < "$work/commit.log") && return 0
  echo "    looked for: $1"
  sed 's/^/    | /' "$work/commit.log"
  return 1
}
would_format() {  # csf --check exits 1 exactly when it would change the file
  local check_rc=0
  csf --check "$1" > "$work/check.log" 2>&1 || check_rc=$?
  [[ $check_rc -eq 1 ]]
}
commit_with() {  # commit_with <CSF_HOOK value> <message>
  rc=0
  CSF_HOOK=$1 git commit -q -m "$2" > "$work/commit.log" 2>&1 || rc=$?
}

# diverge: branch "other" and main both add a method to Lib/Extra.cs, so merging, cherry-picking or rebasing one
# onto the other stops on a conflict. resolve keeps both methods as written (csf would format them), stages the
# file and keeps the staged blob in $work/staged.cs.
diverge() {
  git checkout -q -b other
  printf 'namespace Lib;\n\ninternal static class Extra\n{\n    internal static int One() => 1;\n    internal static int Two(){return 2;}\n}\n' > Lib/Extra.cs
  git commit -q --no-verify -am other
  git checkout -q main
  printf 'namespace Lib;\n\ninternal static class Extra\n{\n    internal static int One() => 1;\n    internal static int Three(){return 3;}\n}\n' > Lib/Extra.cs
  git commit -q --no-verify -am mine
}
resolve() {
  printf 'namespace Lib;\n\ninternal static class Extra\n{\n    internal static int One() => 1;\n    internal static int Two(){return 2;}\n    internal static int Three(){return 3;}\n}\n' > Lib/Extra.cs
  git add Lib/Extra.cs
  git show :Lib/Extra.cs > "$work/staged.cs"
}
holds_as_staged() {
  git show HEAD:Lib/Extra.cs > "$work/head.cs"
  cmp -s "$work/staged.cs" "$work/head.cs"
}

for hook in repo work-repo; do
  echo "== $hook hook: the caller of a reordered method is committed with it"
  sandbox "$hook" "$hook-ripple"
  printf '// Arithmetic helpers.\n' | cat - Lib/Calc.cs > "$work/calc.new"
  cat "$work/calc.new" > Lib/Calc.cs
  git add Lib/Calc.cs
  commit ripple
  check "the commit succeeds" test "$rc" -eq 0
  check "csf reordered Sub's parameters (the scenario's precondition)" reordered
  check "the commit holds the rewritten caller" committed_differs Lib/Use.cs
  check "nothing is left unstaged" is_clean

  echo "== $hook hook: a staged view is formatted, with no C# staged beside it"
  sandbox "$hook" "$hook-view"
  printf '<ul><li>1</li><li>2</li></ul>\n' > Page.cshtml
  git add Page.cshtml
  commit view
  check "the commit succeeds" test "$rc" -eq 0
  check "nothing is left unstaged" is_clean
  check "the committed view is formatted" test "$(git show HEAD:Page.cshtml | wc -l)" -eq 4

  echo "== $hook hook: a staged project file is formatted, with no C# staged beside it"
  sandbox "$hook" "$hook-project"
  printf '<Project>\n    <ItemGroup><PackageReference Include="Seeds" /></ItemGroup>\n</Project>\n' > Extra.props
  git add Extra.props
  commit project
  check "the commit succeeds" test "$rc" -eq 0
  check "nothing is left unstaged" is_clean
  check "the committed project file is formatted" test "$(git show HEAD:Extra.props | wc -l)" -eq 5

  echo "== $hook hook: a caller with your own unstaged changes aborts, index untouched"
  sandbox "$hook" "$hook-dirty-caller"
  printf '// my unstaged note\n' >> Lib/Use.cs
  printf '// Arithmetic helpers.\n' | cat - Lib/Calc.cs > "$work/calc.new"
  cat "$work/calc.new" > Lib/Calc.cs
  git add Lib/Calc.cs
  head_before=$(git rev-parse HEAD)
  index_before=$(git write-tree)
  commit dirty-caller
  check "the commit is refused" test "$rc" -ne 0
  check "the message names the caller" log_names Lib/Use.cs
  check "HEAD is unchanged" test "$(git rev-parse HEAD)" = "$head_before"
  check "the index is unchanged" test "$(git write-tree)" = "$index_before"

  echo "== $hook hook: a partially staged file aborts, index untouched"
  sandbox "$hook" "$hook-partial"
  printf '// staged\n' >> Lib/Extra.cs
  git add Lib/Extra.cs
  printf '// not staged\n' >> Lib/Extra.cs
  head_before=$(git rev-parse HEAD)
  index_before=$(git write-tree)
  commit partial
  check "the commit is refused" test "$rc" -ne 0
  check "the message names the file" log_names Lib/Extra.cs
  check "HEAD is unchanged" test "$(git rev-parse HEAD)" = "$head_before"
  check "the index is unchanged" test "$(git write-tree)" = "$index_before"

  echo "== $hook hook: a renamed file is formatted"
  sandbox "$hook" "$hook-rename"
  git mv Lib/Extra.cs Lib/Renamed.cs
  printf 'namespace Lib;\n\ninternal static class Extra\n{\n    internal static int One() => 1;\n    internal static int Five(int x){return x*5;}\n}\n' > Lib/Renamed.cs
  git add Lib/Renamed.cs
  git diff --cached --name-status -M > "$work/status.txt"
  check "git sees a rename (the scenario's precondition)" grep -q '^R' "$work/status.txt"
  commit rename
  check "the commit succeeds" test "$rc" -eq 0
  check "nothing is left unstaged" is_clean
  check "the committed file is formatted" formatted Lib/Renamed.cs

  echo "== $hook hook: a file with a non-ASCII name is formatted"
  sandbox "$hook" "$hook-non-ascii"
  printf 'namespace Lib;\n\ninternal static class Umlaut\n{\n    internal static int Two(){return 2;}\n}\n' > "Lib/Ümlaut.cs"
  git add "Lib/Ümlaut.cs"
  commit non-ascii
  check "the commit succeeds" test "$rc" -eq 0
  check "nothing is left unstaged" is_clean
  check "the committed file is formatted" formatted "Lib/Ümlaut.cs"

  echo "== $hook hook: a commit that concludes a conflicted merge leaves the merged files as they are"
  sandbox "$hook" "$hook-merge"
  diverge
  git merge -q other > /dev/null 2>&1 || true
  check "the merge stops on a conflict (the scenario's precondition)" test -e .git/MERGE_HEAD
  resolve
  check "csf would format the resolution (the scenario's precondition)" would_format Lib/Extra.cs
  commit merge
  check "the commit succeeds" test "$rc" -eq 0
  check "it is the merge commit" test "$(git rev-list --parents -n 1 HEAD | wc -w)" -eq 3
  check "the commit holds the resolution as staged" holds_as_staged
  check "the hook says why" log_names "concludes a merge"
  check "nothing is left unstaged" is_clean

  echo "== $hook hook: a commit that concludes a conflicted cherry-pick leaves its files as they are"
  sandbox "$hook" "$hook-cherry-pick"
  diverge
  git cherry-pick other > /dev/null 2>&1 || true
  check "the cherry-pick stops on a conflict (the scenario's precondition)" test -e .git/CHERRY_PICK_HEAD
  resolve
  commit cherry-pick
  check "the commit succeeds" test "$rc" -eq 0
  check "the commit holds the resolution as staged" holds_as_staged
  check "the hook says why" log_names "concludes a cherry-pick"

  echo "== $hook hook: a commit made while a rebase is stopped leaves its files as they are"
  sandbox "$hook" "$hook-rebase"
  diverge
  git checkout -q other
  git rebase main > /dev/null 2>&1 || true
  check "the rebase stops on a conflict (the scenario's precondition)" test -d .git/rebase-merge
  resolve
  commit rebase
  check "the commit succeeds" test "$rc" -eq 0
  check "the commit holds the resolution as staged" holds_as_staged
  check "the hook says why" log_names "while a rebase is stopped"

  echo "== $hook hook: CSF_HOOK=check reports a partially staged file and commits it as staged"
  sandbox "$hook" "$hook-check"
  printf 'namespace Lib;\n\ninternal static class Extra\n{\n    internal static int One() => 1;\n    internal static int Two(){return 2;}\n}\n' > Lib/Extra.cs
  git add Lib/Extra.cs
  git show :Lib/Extra.cs > "$work/staged.cs"
  printf '// not staged\n' >> Lib/Extra.cs
  cp Lib/Extra.cs "$work/worktree.cs"
  commit_with check check-mode
  check "the commit succeeds" test "$rc" -eq 0
  check "the commit holds the file as staged" holds_as_staged
  check "the working tree is as it was" cmp -s "$work/worktree.cs" Lib/Extra.cs
  check "the hook names the file" log_names Lib/Extra.cs

  echo "== $hook hook: an unknown CSF_HOOK value aborts, index untouched"
  sandbox "$hook" "$hook-bad-mode"
  printf '// staged\n' >> Lib/Extra.cs
  git add Lib/Extra.cs
  head_before=$(git rev-parse HEAD)
  index_before=$(git write-tree)
  commit_with chek bad-mode
  check "the commit is refused" test "$rc" -ne 0
  check "the message names the value" log_names "CSF_HOOK=chek"
  check "HEAD is unchanged" test "$(git rev-parse HEAD)" = "$head_before"
  check "the index is unchanged" test "$(git write-tree)" = "$index_before"
done

cd "$repo"
if [[ $failures -ne 0 ]]; then
  echo "test-hooks: $failures check(s) failed"
  exit 1
fi
echo "test-hooks: all checks passed"
