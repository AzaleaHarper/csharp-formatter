# csf — opinionated C# formatter

`csf` is a high-performance, near-zero-config formatter for C# source code, Razor views and .NET project files. It applies a single, opinionated layout to every file — no flags change it. What a team may choose is which of csf's *rewrites* run — the changes to code rather than to its layout, such as `var`, guard clauses, member order or the removal of unused private members: each can be switched off in `.editorconfig` (see [Choosing rewrites per repository](#choosing-rewrites-per-repository)). With no `.editorconfig` at all, every rewrite is on.

> **Status:** csf formats `.cs` files, Razor views and pages (`.cshtml`) and project files (`.csproj`, `.props`, `.targets`, `.slnx` and their like)
> end to end: every rule in the spec, the semantic rewrites, whole-solution member and parameter
> reordering backed by a project loader. It
> builds as one NativeAOT binary. It does not format Razor components (`.razor`).
> The numbered, citable spec is `docs/formatting-spec.md`.

## Quickstart

Install the prebuilt binary of the latest
[release](https://github.com/AzaleaHarper/csharp-formatter/releases); no .NET
install is needed, and the same line again updates:

```bash
scripts/install.sh        # Linux x64 and macOS arm64: ~/.local/bin/csf
```

```powershell
.\scripts\install.ps1     # Windows x64: %LOCALAPPDATA%\csf\bin\csf.exe (docs/windows-setup.md)
```

The scripts verify the download against the release's `SHA256SUMS`; `--version
v1.2.3` (`-Version` on Windows) picks a tag instead of the latest release, and
`CSF_RELEASE_URL` points them at a mirror (see [Releases](#releases)). To build
from source instead, which needs the .NET SDK, run `scripts/install-local.sh` or
`.\scripts\install-local.ps1`.

```bash
# Format files or folders in place
csf path/to/file.cs src/

# Check mode, for CI: exits 1 if anything would change, and writes no source file
csf --check src/

# The same check, with the lines that would change printed as a diff
csf --check --diff src/

# Open the interactive dashboard
csf tui

# Help
csf --help
```

From a clone, `dotnet run --project src/Csf.Cli -- <arguments>` runs the same
commands without installing.

`csf <path>` does its work in a background server, which it starts the first
time it needs one, so later runs start warm. A run there is the run csf makes
in its own process: the same files, output and exit code (see
[The background server](#the-background-server)). Pass `--no-daemon`, or set
`CSF_NO_DAEMON=1`, to run in the process itself: in CI, in sandboxes, and
wherever no process may be left behind.

## CLI reference

There are three things you type:

```text
csf [OPTIONS] <PATH>...     Format the given files/directories in place
csf --check <PATH>...       Report what would change; write no source file
csf --staged [PATH]         Format the files staged in git under PATH
csf --since <REV> [PATH]    Format the tracked files changed since REV
csf --stdin <PATH>          Format standard input as PATH; result on stdout
csf tui                     Open the interactive dashboard
```

csf formats `.cs` files, Razor views (`.cshtml`) and [project files](#project-files). `PATH` arguments are files, directories (formatted recursively), or globs:
`*` and `?` match within a name, `**` across folders (`src/**/*.cs`,
`'**/*Tests.cs'`). A glob is a walk of the folders before its first wildcard,
kept to the files whose path under them matches, with a walk's skips; a shell
expands an unquoted glob itself, PowerShell and cmd hand it to csf as written.
A directory walk skips `bin`, `obj`, `node_modules` and `.git`, skips the files
git ignores (never a file git tracks), skips git submodules, and follows no
symbolic link; each file is formatted once, however many of the paths reach it. A
file named on the command line is always formatted, and a walk of a folder git
ignores, or of a submodule or a folder in one (`csf vendor/parts`), takes its
files.
Multiple paths are accepted. A run goes through the background server by
default (see [The background server](#the-background-server)); `--no-daemon`
runs it in csf's own process.

### Options

| Flag | Description |
|------|-------------|
| `-c`, `--check` | Write no source file; exit 1 if any file would be reformatted. CI-friendly. Loading a project still restores it when its assets are missing or stale, which writes `obj/`. |
| `--diff` | With `--check`: print the lines that would change as a unified diff on standard output, under each file's `would format:` line. See [The lines a check would change](#the-lines-a-check-would-change). |
| `--staged` | Format only the `.cs`, `.cshtml` and project files staged in the git repository that holds `PATH` (the current folder when none is given), as the pre-commit hooks do. See [Changed files](#changed-files). |
| `--since <REV>` | Format only the tracked `.cs`, `.cshtml` and project files changed since `REV`, in commits or in the working tree. Untracked files are not included. See [Changed files](#changed-files). |
| `--stdin` | Read the source from standard input and format it as the content of `PATH`, writing the result to standard output. The editor integration primitive; see [Editor integration](#editor-integration). |
| `--no-daemon` | Run in csf's own process instead of through the background server. Also settable via the `CSF_NO_DAEMON` env var. Use it in CI and sandboxes. |
| `--no-workspace` | Format without loading projects. The file binds against the BCL with the SDK's implicit usings (`System`, `System.Collections.Generic`, `System.IO`, `System.Linq`, `System.Net.Http`, `System.Threading`, `System.Threading.Tasks`) as global usings, at the newest C# (an older project's file may get syntax it cannot compile); a type of the project's own or of a package binds to nothing, and the chain layout reads such a name by its casing (spec § 4). There is no reorder across files and no unused-member removal, and a private method whose uses the BCL alone cannot bind keeps its place (spec § 7). Nothing is reported about what was left out. |
| `-V`, `--version` | Print the version and the build's commit (`csf 0.7.0-dev+<git describe>`; `0.7.0-dev` alone when the build ran outside a clone) and exit. |
| `-h`, `--help`, `-?` | Show the built-in help text and exit. |

### What a run prints

A run says one line for each file it has something to say about, and counts
them at the end:

```console
$ csf --check src/ test/Totals.cs
would format: src/Shape.cs
error: test/Totals.cs:3:27: parse error: CS1525: Invalid expression term ';'
1 would change, 1 refused
```

| Line | Where | When |
|------|-------|------|
| `formatted: PATH` | stdout | the file was rewritten |
| `would format: PATH` | stdout | under `--check`: the file would be rewritten |
| `rewrote caller: PATH` | stdout | a parameter reorder rewrote the calls in a file outside the paths given |
| `would rewrite caller: PATH` | stderr | the same under `--check` |
| `error: PATH[:LINE[:COLUMN]]: ...` | stderr | csf refused the file; the run exits 2 |
| `warning: PATH[:LINE]: ...` | stderr | something to know about a file; the exit code stays |
| `3 changed, 1 refused` | stdout | the run's last line; `3 would change, 1 refused` under `--check` |

- **Paths are as you typed them.** A file under a relative path is named from
  the folder csf runs in (`src/Shape.cs`, `../lib/Shape.cs`), a file under an
  absolute path by its full path; with both kinds in one run, each file goes by
  the path that chose it. A file no path names (one git reports for `--staged`
  or `--since`, a caller a reorder rewrites elsewhere) is named from the folder
  csf runs in, unless every path given was absolute.
- **What csf refuses.** A file that does not parse, or that csf cannot read as
  text. Every file that parses is formatted; the errors about comments and the
  round trip below are the check behind that promise, so one of them on a file
  that compiles is a bug in csf, worth reporting, and the file is untouched.
- **An error says where.** A syntax error has its line and column. A comment
  csf cannot keep is quoted with its line in the file as you have it: `csf
  cannot place the comment "..."` when the output would lack it, `csf would
  write ... twice`, `csf would change ...` or `csf would move ...` otherwise.
  When a rewrite, not the layout, would lose it, the rewrite is named (`(...
  would drop it)`). Where several comments have the same text and csf cannot
  tell which one it is, it gives every line the comment may be on (`one of the
  2 comments "..." (on lines 5 and 10)`), and the error's own line is the first
  of them. A failure that is not about a comment keeps the check's reason
  (`round-trip check failed: ...`) and has no line.
- **A refused file stays as it is.** `file left as it is` means csf wrote
  nothing to it: no layout, no member order, not a byte. There is one
  exception. A parameter reorder also rewrites the calls in other files, so a
  refused file that reorder changed gets the reorder and nothing else, to keep
  declaration and calls in step; its error ends `wrote the parameter reorder
  only, the file could not be formatted`, and the line named is the comment's
  in the file as written. Under `--check` nothing is written at all.
- **The count** is the last line on standard output: the files changed (or,
  under `--check`, that would change), callers rewritten outside the paths
  included, then the files refused, each part only when it is not zero. A run
  with nothing to report prints no count, and neither does `--stdin`, whose
  standard output is the formatted text alone.
- **Exit codes:** 0 when every file is formatted (or, under `--check`, already
  was); 1 when a check found a file that would change; 2 when a file was
  refused, whatever else the run did; 3 when the arguments could not be used.

A script that reads these lines can rely on the words before the first colon
and on the count's form; the text after an `error:` or `warning:` path is for
people and may change.

### Changed files

`csf --staged` and `csf --since <rev>` ask git which files changed and format
those, so a run over a large repository costs what the change costs:

```bash
csf --staged                 # the files staged for the next commit
csf --check --since main     # the tracked files this branch changed
csf --since HEAD~3 src/      # only those under src/
```

`--staged` lists the index (`git diff --cached --diff-filter=ACMR`); `--since`
lists what differs from the revision, committed or in the working tree
(`git diff <rev>`), which leaves untracked files out. Both take at most one
path, a folder or a file, and keep to the changes under it; the current folder
when none is given. A changed file csf does not format is dropped, and so
is one git lists that is no longer in the working tree (staged, then deleted).
The workspace is the one a run over the same files would load, so the
cross-file rewrites still apply: a parameter reorder rewrites its callers
outside the changed set as it would for any run. Everything else is as for a
run over paths: `--check`, the exit codes, the background server and
`--no-daemon`. With no changed file to format csf says nothing and exits 0, so
a hook stays silent on a commit without either. A path outside a git repository, or
a revision git does not know, is an error (exit 3); git must be on the `PATH`.
In a git hook csf reads the index the commit is made from (`GIT_INDEX_FILE`),
so `git commit -a` and `git commit <path>` format what they commit.

### The lines a check would change

`csf --check` names the files that would change. With `--diff` it prints the
lines too, so the log of a failed check shows what to fix:

```console
$ csf --check --diff src/
would format: src/Shape.cs
diff --git a/src/Shape.cs b/src/Shape.cs
--- a/src/Shape.cs
+++ b/src/Shape.cs
@@ -1,4 +1,5 @@
 public class Shape
 {
-        public int Sides() => 3;
+    public int Sides()
+        => 3;
 }
1 would change
```

The diff is in git's unified form with three lines of context, on standard
output under the file's `would format:` line. In the diff the file is named
from the folder csf runs in, with forward slashes (`a/src/Shape.cs`), however
its path was typed; a file outside that folder is named by its full path. The
`would format:` lines, the run's closing count and the exit codes are those of
a check without `--diff` (see [What a run prints](#what-a-run-prints)), and a
check that finds nothing prints nothing. `git apply` takes the output as it
is: it passes over the lines that are not part of a diff.

- It goes with every way of choosing the files: paths, `--staged`, `--since`,
  and `--stdin`, where the diff is all that standard output holds. A run
  through the background server prints what `--no-daemon` prints.
- A caller that a parameter reorder would rewrite outside the files given is
  named on stderr (`would rewrite caller:`), and its diff is printed as well.
- Lines are compared with their line endings and printed without them, so a
  CRLF file shows the lines that change and no others. A last line without a
  newline is followed by `\ No newline at end of file`, as git writes it.
- The diff is of the text. A file that would only gain its byte order mark
  (`charset = utf-8-bom`) has no line to show, and its diff says so in one
  sentence.
- At most 200 lines of diff are printed for a file and 2000 for a run, so that
  a check over an unformatted repository does not fill the log. A diff that is
  cut ends with a line that counts what is left out (`csf: diff cut here; 403
  more lines are not shown (at most 200 lines per file)`). Once the run's lines
  are used, the files after that keep their `would format:` line, and the
  run's last line counts them (`csf: the diffs of 3 more files are not shown
  (at most 2000 lines per run)`).
- `--diff` without `--check` is refused (exit 3). A run without `--check`
  writes the files, so csf neither takes the option as a check nor prints a
  diff beside the writes.

### Editor integration

`csf --stdin <path>` formats one buffer. The editor pipes the buffer's text to
csf's standard input and names the file it holds; csf writes the formatted text
to standard output, and nothing else there:

```bash
csf --stdin src/Thing.cs < buffer.cs > formatted.cs
```

The contract:

- `<path>` chooses the project, the language version and the `.editorconfig`;
  the file need not exist on disk, and if it does, its content is not read: the
  input stands for it. A path no project compiles formats against the BCL and
  the SDK's implicit usings, as `--no-workspace` would.
- The input is UTF-8 (a byte order mark is dropped), and so is the output on a
  pipe or in a file, without a byte order mark, whatever the console's code
  page or the locale says; a terminal gets its own encoding. The file's
  `charset` applies when the file is written, not here. Line endings follow the
  input, as they do for a file.
- Exit 0: stdout holds the formatted text, the input unchanged when it was
  already formatted. Exit 2: the input could not be formatted (a syntax error,
  a failed safety check); stdout is empty and stderr says why, so the editor
  keeps the buffer. Exit 3, stdout empty as well: the run did not start, for
  instance because the repository asks for another `csf`
  ([Pin the version](#pin-the-version)). Warnings go to stderr with exit 0.
- With `--check`, csf writes nothing and exits 1 when it would change the text,
  0 when the text is already formatted.
- The run goes through the background server like any other, so a keystroke's
  format-on-save is served from a warm workspace; `--no-daemon` formats in
  process. The whole-set parameter reorder does not run from standard input: it
  rewrites the callers in other files, and a run over one buffer writes no
  file. The next `csf` over the file, or the pre-commit hook, makes that
  reorder; the member reorder within the file does run.

[docs/editors.md](docs/editors.md) has a set-up to copy for Zed, Visual Studio
Code, Rider and Visual Studio, each for a key and for every save, and says what
format on save changes besides the layout.

### `csf tui` — interactive dashboard

`csf tui` opens a full-screen terminal UI for the running server (auto-spawning
one if none is running):

```
┌──────────────────────────────────────────────────────────────────────┐
│ csf daemon — 3 sessions · 12 evictions                               │
├──────────────────────────────────────────────────────────────────────┤
│  WORKSPACE                       LOADED       FILES LEASES  IDLE  M  │
│> /home/.../proj-a/All.slnx       2026-05-31…   7631      0  2m 4s  -  │
│  /home/.../proj-b/B.csproj       2026-05-30…    245      1  0m 5s  -  │
├──────────────────────────────────────────────────────────────────────┤
│ Event log                                                            │
│ 17:42:01  list-sessions          ok       (3 entries)                │
│ 17:42:05  add-workspace          ok       loadedAt=…                 │
├──────────────────────────────────────────────────────────────────────┤
│ [j/k]select [a]add [d]remove [r]reload [g/G]top/bot [?]help [q]quit │
└──────────────────────────────────────────────────────────────────────┘
```

Each row is a workspace session: the solution (or, with none, the projects) the
files of a run belong to, when it was loaded, and the files it watches for the
next run (its sources and its project inputs). A run makes the session for its
solution on first use and refreshes it on every use; `a` makes the session a run
over a folder would use, loaded now. The session table auto-refreshes every
second; the header shows the pool aggregate. The event log records every
TUI-initiated op (add / remove / reload) with the response status and a
one-line summary. Vim-style key bindings:

| Key | Action |
|---|---|
| `j` / `↓` | Select next row |
| `k` / `↑` | Select previous row |
| `g` | Jump to first row |
| `G` | Jump to last row |
| `a` | Add workspace (prompts for root path) |
| `d` | Remove selected workspace (deferred if leased) |
| `r` | Reload selected workspace |
| `?` | Toggle help row |
| `q`, `Esc`, `Ctrl-C` | Quit |

### The background server

`csf <path>` starts the server when it needs one; you never have to manage it.

- **The same run.** The client sends the server its arguments, the files it
  found, its working folder and its environment. The server runs csf's own
  pipeline on them, and what the run writes comes back to the client's stdout
  and stderr as it is written; its exit code is the client's. So a run through
  the server writes the files, output and exit code that `csf --no-daemon`
  would; `DaemonParityTests` compares the two.
- **One run at a time.** While the server serves a run, another `csf` runs in
  its own process, after one line on stderr saying so (`csf: the daemon is
  serving another run; formatting in this process`): that run pays a cold
  start, and the line says why.
- **Version-guarded.** A server from another csf build is stopped and a new one
  started, so a rebuilt csf never talks to an old server.
- **Lifetime.** The server runs until it is stopped or killed; it does not stop
  when idle (unless it was started with `--idle-timeout`). It holds none of the streams of the run that started it, so
  `$(csf ...)`, a pipe or a git hook ends when its run ends. What it says
  outside a run (its start, an evicted workspace, a run that failed) goes to
  `csf-daemon.log` beside its socket (`$XDG_RUNTIME_DIR/csf/`, else
  `/tmp/csf/`; on Windows, where the server has a named pipe and no socket, a
  file in the temporary folder), one line each with the UTC time, truncated when
  a server starts; `csf daemon --status` prints the path. A run with another
  `XDG_RUNTIME_DIR` has a server of its own, on Windows too. A server started by hand says
  the same on its stderr, or in the file `--log <path>` names. Several `csf` runs
  starting at once with no server start one server between them: the first takes
  the spawn lock beside the socket and starts it, the others wait for it to answer.
  A csf run as `dotnet csf.dll` starts the server as `dotnet csf.dll daemon`.
- **Bounded waits.** A run waits ten seconds for the server to take its
  connection and send its first response. A server that takes the connection
  and never answers is reported, with its process id, and the run formats
  in-process; `csf daemon --stop` and `--status` report it and exit 1. No second
  server is started over it: end it, and the next run starts a fresh one.
- **Workspaces.** A run takes its workspace from a session keyed by the
  solution its files belong to (the project set, with no solution), made by the
  first run over it and listed by `csf tui` and `csf daemon --status`. Before
  each run the session compares what the workspace was built from with the
  disk: a changed source file is parsed again into the loaded compilations; a
  changed, added or removed project input (project, solution, props, targets,
  `global.json`, assets and lock files, `.editorconfig`, those above the
  project folders included), a source file added or removed, a changed
  environment or project set loads the workspace again. The run's own writes
  are seen by the next run. The session also keeps the parameter-reorder
  analysis made over its workspace: a run over an unchanged workspace gets it
  back whatever files it formats, and a run after a source edit plans again
  only the compilations the edit rebuilt (the file's projects and those that
  reference them), unless the edit added or removed a reorder candidate, when
  everything is planned again. `.editorconfig` is still read by every run.
  `csf daemon --add-workspace <root>` loads the session a run over the folder
  would use, and answers when the load ends, however long it takes; `--status`
  shows the server's managed memory, which is mostly the sessions'
  compilations. A load in progress holds up no other request: `--status` and
  every client's check that the server is up answer at once, a loading session
  listed as it was before the load.

`csf daemon --stop` stops the server, and `csf tui` shows it. The `daemon`
subcommand's other verbs (`--status`, `--add-workspace`, `--remove-workspace`,
`--max-sessions`, `--session-idle`, `--idle-timeout`, `--log`,
`--workspace`) remain for scripting and are left out of `--help`. A relative
folder given to them is resolved against the folder csf runs in. `--status`
never starts a server: with none running it says so and exits 0, and
`--status --json` prints an empty session list. A workspace
session is dropped after an hour unused (the server looks for idle sessions once
a minute); `--session-idle 0` keeps them until the server stops.

## Rules and configuration

`csf` is opinionated: its layout is not configurable and needs no
`.editorconfig`. The layout keys an `.editorconfig` often carries change
nothing: whatever `indent_size`, `indent_style` and `insert_final_newline` say,
`csf` indents with four spaces, writes no tabs and ends a file with exactly one
newline. Its rewrites — the rules that change code rather than its
layout — are on by default, and each can be switched off per repository or per
directory ([below](#choosing-rewrites-per-repository)). One of them,
`unused_private_member`, **removes** code, so it is described in full first.

### `unused_private_member`

Removes private members that the **compiler itself** proves are unused across
the whole project compilation:

- **Unused private fields** — a field flagged `CS0169` ("the field is never
  used"), plus the safe subset of `CS0414` ("assigned but never read") where
  every assignment lives in the declaring file and has a side-effect-free
  right-hand side (so the declaration and each dead assignment are removed
  together).
- **Unreferenced private methods** — a private method unreachable from any live
  anchor in the compilation.

It is **on by default.** Because deleting code on *absence* of usage is the most
dangerous thing a formatter can do, the rule is deliberately conservative — it
acts only on positive, compiler-proven non-usage and **keeps** a member whenever
any of these hold:

- the member (or its containing type) carries **any** attribute — known
  reflection / serialization / DI / test markers *and* any unknown/custom
  attribute — or the type carries a type-level serialization marker
  (`[Serializable]` / `[DataContract]` / `[JsonSerializable]`);
- the member is structurally special: a constructor, either part of a partial
  method, an explicit interface implementation, an `extern`/`[DllImport]`
  method, an operator/conversion, or the program entry point;
- the member's name appears in disabled `#if` text the pass cannot see;
- the workspace did not load **fully sound** — a degraded/failed workspace, or
  single-file mode, skips removal entirely.

That last point means the rule is **workspace-mode only**: it never fires for a
plain `csf <file.cs>` (no workspace ⇒ no proof of cross-file non-usage), so the
default-on flip is byte-safe for single-file runs and the golden snapshot suite.
A field or method used only by an SDK-generated partial (MVVM
`[ObservableProperty]`, `[GeneratedRegex]`, …) is seen as used and kept.

**Turning it off.** Drop an `.editorconfig` at (or above) the files you want to
exempt:

```ini
[*.cs]
# Either of these disables unused_private_member:
csf_rule_unused_private_member = false
dotnet_diagnostic.IDE0051.severity = none
```

Both forms work; `csf_rule_unused_private_member` takes precedence over the
`dotnet_diagnostic.<id>.severity` alias if you set both (so
`csf_rule_unused_private_member = true` re-enables the rule even alongside
`dotnet_diagnostic.IDE0051.severity = none`).

### Views

A Razor view needs no project: csf reads its text alone, so a run over views only
loads nothing. The layout of a view, and of the C# in it, is § 13 of the
[spec](docs/formatting-spec.md). What a repository may set, under `[*.cshtml]`:

- `csf_rule_sort_attributes = false` keeps the attributes of a tag in the order
  they were written.
- Any other rewrite csf makes by the syntax alone, and `csf_reorder_members` for
  the members of `@functions`, by the same keys as for `.cs` files. A key for
  views says nothing about the `.cs` files, nor the other way round. A rewrite
  into C# that a project's `LangVersion` may not allow is never made in a view.
- `generated_code = true` leaves the matching views as they are; so does
  `@* @csformat-skip *@` at the top of one.

csf compares the page before and after, and keeps a construct as it was written
where the two would differ. In a view that is no HTML, such as a `robots.txt`, a
text mail or a feed, or that sets a `ContentType` without `html` in it, the text
keeps its lines as they are. `dotnet format` formats Razor files as well from
SDK 11.0.2xx on; let only one of the two format a repository's views.

csf refuses a view only when Razor itself cannot read it. The Razor of ASP.NET
Core cannot read `@helper`, which ended with ASP.NET MVC 5, so `--check` fails on
such a view. Leave it out, with `@* @csformat-skip *@` at its top or for a folder
in the `.editorconfig`:

```ini
[Legacy/**.cshtml]
generated_code = true
```

What the view itself does not say, csf cannot know. A class with
`white-space: pre-wrap` in a style sheet, or a tag helper that reads its content
line by line, such as one for Markdown (`<markdown>`), makes the whitespace csf
changes count. Put `@* @csformat-skip *@` at the top of such a view; for
`white-space` a `style` on the element itself will do as well. The
[spec](docs/formatting-spec.md#what-a-view-does-not-say) lists all of these.

### Project files

csf formats `.csproj`, `.vbproj`, `.sqlproj`, `.proj`, `.props`, `.targets` and
`.slnx` files, each by its own text alone. The layout is § 16 of the
[spec](docs/formatting-spec.md#16-project-files): 2 spaces a level, one element
to a line, a tag's attributes on its line however long, and the package and
project references of a plain group sorted by name. Before csf writes a project
file it reads its result back and compares the two: every element, value,
condition and comment must be there in its order, or the file is refused.

- `csf_rule_sort_references = false`, under a section such as `[*.csproj]`, keeps
  references in the order they were written.
- `generated_code = true` leaves the matching files as they are; so does
  `<!-- @csformat-skip -->` before the root element.
- `dotnet add package` writes a space before `/>` and csf takes it out, so run
  csf after it; the [pre-commit hook](#the-pre-commit-hook) does.
- A project file is newer than its restored packages once csf has written it. The
  next run over the code restores each such project once.

### Choosing rewrites per repository

A repository picks its rewrites in `.editorconfig`, so a team adopting `csf`
decides which of them it wants:

```ini
# .editorconfig at the repository root
[*.cs]
# keep members in the order they were written
csf_reorder_members = false
# keep parameters, and the arguments of every call to them, in the order written
# (or `internal`: keep only the signatures other repositories can call)
csf_reorder_parameters = false
# switch off one rewrite by its id
csf_rule_invert_if = false
```

- `csf_reorder_members` and `csf_reorder_parameters` apply to the whole run: if
  any file in scope turns one off, `csf` skips it everywhere in that run
  (reordering parameters rewrites the call sites in other files too). Put them in
  the root `.editorconfig`.
- `csf_reorder_parameters = internal` is for a library: a repository whose
  callers are in repositories `csf` does not see, because it ships as a package.
  `csf` rewrites the calls in every project it loads, and a caller elsewhere
  would go on passing its arguments in the old order, which still compiles, with
  the values swapped, where two parameters share a type. With `internal`, every
  signature that code outside the repository can call keeps its parameter order:
  a public or protected member of a public type, and with it the whole family it
  overrides or implements. Every other signature is sorted as before, with its
  calls, and `csf` says once per run how many signatures the value kept.
  `InternalsVisibleTo` is not read, so an internal signature is sorted. The value
  is the run's, like `false`: of the values the run's files resolve to, the one
  that keeps most decides, `false` before `internal` before `true`. The default
  stays `true`, which sorts public signatures too.
- `csf_rule_<id> = false` turns one rewrite off for the files its section
  matches; `true` turns it back on, for a subdirectory say. It wins over the
  standard keys below when both are set.

| id | what it does | standard keys that also turn it off |
|---|---|---|
| `alphabetize_call_sites` | sorts named arguments, object and `with` initializer members and an attribute's named arguments by name, where that cannot change what the code runs and no comment sits among the items | |
| `compound_assignment` | `x = x + y` → `x += y` | `dotnet_style_prefer_compound_assignment = false`; IDE0054, IDE0074 |
| `concat_to_interpolation` | `"a" + x + "b"` → `$"a{x}b"` | |
| `explicit_access` | writes the implicit `private` / `internal` | `dotnet_style_require_accessibility_modifiers = never` or `omit_if_default` |
| `invert_if` | an `if` around the rest of a `void` method becomes a guard clause | |
| `linq_query_to_method` | `from x in xs where p select f` → `xs.Where(…).Select(…)` | |
| `long_string_to_raw` | a string literal longer than 80 columns → a raw string literal | |
| `modifier_order` | sorts modifiers: `public internal protected private virtual extern override abstract new static async sealed unsafe volatile readonly file required` | `csharp_preferred_modifier_order` set to an order this one breaks |
| `null_check_to_pattern` | `x == null` → `x is null`, `x != null` → `x is not null` | `csharp_style_prefer_pattern_matching = false` |
| `redundant_base_qualifier` | drops a `base.` the member binds the same without | |
| `redundant_cast` | drops a cast to the type the value already has | IDE0004 |
| `redundant_else` | drops the `else` after a branch that always exits | |
| `redundant_null_forgiving` | drops a `!` that changes nothing | |
| `strip_redundant_parens` | drops parentheses that cannot change the meaning | `dotnet_style_parentheses_in_* = always_for_clarity` |
| `switch_to_expression` | a `switch` statement of returns or assignments → a switch expression | `csharp_style_prefer_switch_expression = false`; IDE0066 |
| `target_typed_default` | `default(T)` → `default` | `csharp_prefer_simple_default_expression = false`; IDE0034 |
| `target_typed_new` | `List<int> x = new List<int>()` → `List<int> x = new()` | `csharp_style_implicit_object_creation_when_type_is_apparent = false`; IDE0090 |
| `this_qualifier_strip` | drops a `this.` the member binds the same without | `dotnet_style_qualification_for_* = true`; IDE0003 |
| `unused_private_member` | removes private members the compiler proves unused ([above](#unused_private_member)) | IDE0051 |
| `unused_using` | removes `using` directives the compiler proves unnecessary | IDE0005 |
| `var_vs_explicit` | `var` wherever the inferred type is the declared type | `csharp_style_var_* = false`; IDE0007 |

An IDE id stands for `dotnet_diagnostic.<id>.severity = none` (or `silent`).
A boolean style key with that severity (`csharp_style_var_elsewhere = true:none`)
turns its rule off too. A `csharp_preferred_modifier_order` that lists only some
modifiers ranks the ones it leaves out after all the listed ones, as the
compiler's IDE0036 does, so a list made of `csf`'s first modifiers in its order
keeps `modifier_order` on. Whatever is configured, `csf` never writes syntax the
project's language version lacks: raw strings need C# 11, `new()` C# 9, switch
expressions and `default` C# 8. A project that targets several frameworks gets
only what the oldest of them compiles. `csf` also reads a file at the version
its project compiles it at, since C# 14 changed what some older code means: in a
C# 13 project, `field` in a property accessor is still the field of that name,
and a call on an array still takes an `IEnumerable` overload where C# 14 takes a
span one. A project that targets several frameworks is read at each one's
version, and a cast, a `!` or a `using` goes only when every framework's build
can do without it. A file its project's version cannot parse, such as a C# 14
`extension` block in an `#else` the build turns off, is formatted, but no
semantic rule touches it.

`csf` formats the code of every `#if` branch, the ones the build leaves off
included, and a parameter reorder rewrites the calls there too: `csf` builds
each project again with the `#if` symbols it names switched, and those around
the declarations of the projects it references, in every combination of up to
four of them (in a Debug build, `#if !DEBUG` code is built without `DEBUG`), and
rewrites what binds to the reordered method in each build. If a build with other
symbols binds a call to another method, through an overload, a `using` or a
method group only that build sees, `csf` keeps that method's parameters as
written, as it does when a call binds to another method in one of a project's
target frameworks. Past four symbols `csf` switches each one alone, and says so.
Code no set of symbols compiles (`#if false`) is left as written. A call there
that may reach a reordered method, and a call in a branch that binds to nothing
even with its symbols defined, are reported on stderr as
`warning: <file>:<line>: …`, so you can check their arguments.

### Line endings

`csf` keeps each file's own line endings. A file whose line breaks are all CRLF
(a Windows checkout with `core.autocrlf`, say) stays CRLF, and an LF file stays
LF, so the same commit formats identically on Windows and on Linux; the
newlines inside a multi-line verbatim or raw string, which are part of its
value, come back byte for byte. A file that mixes CRLF and LF is left unchanged
with a warning, since `csf` cannot tell which kind it means. `end_of_line` in
`.editorconfig` decides only for a file with no line break yet.

A file is read as UTF-8, or as UTF-16 with a byte-order mark. One saved in an
older one-byte encoding with letters outside ASCII is refused: save it as UTF-8
first.

## Using csf in a repository

### Adopt it

Format the whole repository once, in a commit that holds nothing else, and
list that commit in `.git-blame-ignore-revs` so `git blame` looks past it:

```bash
csf .
git commit -am "style: format with csf"
git rev-parse HEAD >> .git-blame-ignore-revs
git add .git-blame-ignore-revs
git commit -m "blame: look past the csf format commit"
git config blame.ignoreRevsFile .git-blame-ignore-revs   # once per clone
```

GitHub's blame view reads `.git-blame-ignore-revs` at the repository root by
itself.

### Pin the version

`csf`'s output changes between minor versions, so everyone who formats a
repository needs the same one: two people on two versions reformat each other's
lines, and a check in CI fails for one of them. Name the version in the root
`.editorconfig`:

```ini
[*.cs]
csf_required_version = 0.3
```

A `csf` of another major or minor version then stops before it formats a file,
with exit code 3 and the install line for the version asked for:

```
csf: this repository asks for csf 0.3 (csf_required_version in .editorconfig); this is csf 0.4.0
csf: install it with: scripts/install.sh --version v0.3.0
```

The key came with 0.3.0: `csf` 0.2.0 and earlier do not know it and format
anyway, so update those by hand.

Only major and minor are compared, so a patch release never stops anyone; a
patch number in the key (`0.3.2`) is the one the install line names. A value
that is not a version stops the run too, so a typing mistake cannot switch the
check off. `csf --version` prints the version; a build from source reports the
number in `src/Csf.Cli/Csf.Cli.csproj`, followed by `+<commit>`. Between two
releases that number is the next release's with `-dev` (`0.7.0-dev`), so a build
of main satisfies a pin on `0.7` before 0.7.0 is tagged, as a pre-release does.

### The pre-commit hook

A pre-commit hook formats the `.cs`, `.cshtml` and project files a commit changes, plus the callers of
a method whose parameters it reorders, so later diffs hold your changes and
little else. Both hooks run `csf --staged` (see [Changed files](#changed-files)):
csf picks the staged files itself, from the index the commit is made from, and
the hook stages what csf changed. There are two hooks, which behave the same:

- `.githooks/pre-commit` formats this repository. Activate it once per clone
  with `git config core.hooksPath .githooks`. It builds csf from the clone
  first, so each commit is formatted by the rules it carries, and runs with
  `--no-daemon`. The golden test cases under `test/Csf.GoldenTests/Cases/` are
  marked `generated_code = true` in the repository's `.editorconfig`, so csf
  leaves them alone wherever it is run from; benchmark inputs are `.txt` files,
  and generated code is never formatted.
- `scripts/csf-pre-commit.sh` is for a repository that uses csf, and is not
  committed to it. Copy it to that repository's `.git/hooks/pre-commit`, and
  again after it changes. It needs `csf` on the PATH (see
  [Quickstart](#quickstart)), refusing the commit without it. It runs through
  the background server, whose warm workspace formats a few staged files in
  well under a second once loaded.

What the hook commits:

- csf formats whole files, so a staged file that also has unstaged changes
  aborts the commit: staging csf's result would commit those changes too. This
  is the one question the hook still asks git about the staged files.
- A parameter reorder rewrites the method's callers, which may lie outside the
  staged set. A caller with no changes of yours is committed with the change; a
  caller with changes of yours aborts the commit.
- Nothing is staged until every check has passed, so an aborted commit leaves
  the index as it was. What is staged is everything csf changed, the staged
  files it formatted and the callers it rewrote.

When the hook stands aside:

- A commit that concludes a merge, cherry-pick or revert, or that is made while
  a rebase is stopped, leaves its files as they are. Git's own `--continue`
  never runs a pre-commit hook, and formatting there would bury the merged or
  replayed changes in csf's edits. Format the files you resolved before you
  push.
- `CSF_HOOK=check git commit` reports the staged files csf would format,
  changes nothing, and commits them as staged, a partially staged file
  included. `git commit --no-verify` skips the hook altogether.

`scripts/test-hooks.sh` tests both hooks end to end in sandbox repositories,
and CI runs it.

### Continuous integration

To make CI fail when any tracked C# file, view or project file is not formatted, run `csf` in check
mode — it exits non-zero if a file would change and never writes. Pass
`--no-daemon` so the one-shot stays hermetic and never auto-spawns a server:

```yaml
- name: csf --check
  run: csf --no-daemon --check $(git ls-files '*.cs' '*.cshtml' '*.csproj' '*.props' '*.targets' '*.slnx')
```

With `--diff` beside `--check`, the job's log also shows the lines that would
change (see [The lines a check would change](#the-lines-a-check-would-change)).

This repository's CI runs the same check (the Format Check job) as a hard gate,
so unformatted code fails the build. The `.githooks/pre-commit` hook above and
the Format Check job in `.gitea/workflows/ci.yml` are working references for
wiring `csf` into a project.

## Native binary

Build a single-binary native version:

```bash
dotnet publish src/Csf.Cli -c Release -r linux-x64 -p:PublishAot=true -o publish/linux-x64
./publish/linux-x64/csf --version
```

### Releases

Pushing a tag `v<major>.<minor>.<patch>` (a `-suffix` marks a prerelease) to the
GitHub repository runs `.github/workflows/release.yml`, which builds a NativeAOT
binary on each platform's runner, smoke-tests it, and checks it before anything
is published: each of the three binaries formats the golden inputs on its own
runner and must agree with the JIT build the test suite covers, for LF and for
CRLF files (`scripts/aot-parity-check.sh`), and the Windows and the macOS result
must be the same bytes as the Linux one; and each binary is given a buffer on
standard input the way an editor sends one, and must answer with the same bytes
formatted (`scripts/test-stdin.ps1`). Then it publishes a release named after
the tag (with `csf --version` reporting that version) holding `csf-linux-x64`,
`csf-win-x64.exe`, `csf-osx-arm64` and `SHA256SUMS`. One difference publishes
nothing.

The tag has to carry the three numbers of `<Version>` in
`src/Csf.Cli/Csf.Cli.csproj` (`scripts/release-tag-check.sh`): a build from
source reports that number, a released binary reports the tag, and
`csf_required_version` is compared with either. A tag for another number
publishes nothing. After a release, a pull request moves `<Version>` on to the
next one with `-dev` (after `v0.6.0`: `0.7.0-dev`).

The release's notes are written from the history (`scripts/release-notes.sh`):
the titles of the pull requests merged since the release before, and one line
that says whether `csf` formats differently than that release. It does when an
expected result of the golden cases the release before had is another one now,
and the line then says to format the repository once after updating.

The same build and the same checks run as a rehearsal that publishes nothing,
every Monday and whenever the workflow or one of its scripts changes on main, so
a release day is never the first time the Windows and the macOS binary format a
file, and the notes the next tag would get are on the rehearsal's page before
the tag is made. `.github/workflows/windows.yml` runs the test suite and the
hook tests on a Windows runner, every Monday and on each release tag; the
pull-request checks themselves run on Linux. Both write their results on the
run's page.

`scripts/install.sh` and `scripts/install.ps1` download from
`https://github.com/AzaleaHarper/csharp-formatter/releases/latest/download/`,
or the tag named by `--version` / `-Version`. `CSF_RELEASE_URL` replaces that
base URL for a mirror that serves the same file names, and `CSF_RELEASE_TOKEN`
is sent as an `Authorization: token` header for a host that needs one.

## Diagnostics

These are opt-in environment variables, off by default, for finding out what
csf does. Most of them write to stderr; `CSF_DEBUG_DUMP_BROKEN` writes files
next to the source. `CSF_REORDER_SEQ` and `CSF_VERIFY_PLAN` write nothing: they
change how the reorder plan is made, and they are the only ones that can change
what csf formats, as their rows say. The two timing variables cost nothing when
unset, so they are safe to leave wired into a build. A run with any of them set
runs in its own process, never in the background server, because several of
them are read once per process and the timings add up from run to run.

| Env var | What it does |
|---------|--------------|
| `CSF_PHASE_TIMINGS=1` | Print the top-level phase breakdown at the end of a run: workspace load (with `(project, TFM)` compilation count), parameter reorder, dead-candidate analysis, and per-file format. The first place to look when a run feels slow. |
| `CSF_FINE_TIMINGS=1` | Print a fine-grained per-file profile: the pipeline seams (`parse` / `bindPrimary` / `rewrite` / `bindRender` / `build` / `render` / `roundtrip`), the `rewrite` sub-stages (`semanticPipeline` / `syntacticPipeline` / `newspaper` / …), and **every semantic rule by descending cost** (`[perf-rule]`). Times are CPU-seconds summed across the parallel loop — the ratios are the signal. Use it to find which rule or phase dominates before optimizing. |
| `CSF_DEBUG_REFS=1` | Print the specific reference behind every project that loads *degraded* — the package DLL or project reference that did not resolve. A degraded project keeps the workspace from *fully sound*, which disables `unused_private_member`; this names the missing piece. (The default-on degradation summary only names the project + category.) |
| `CSF_DEBUG_DUMP_BROKEN=1` | When the round-trip check fails on a file, writes `{file}.csf-broken` (the renderer's output) and `{file}.csf-rewritten` (the rewriter's pre-render tree as canonical text) next to the source. Diff them to see where the renderer diverged from the AST. Used during corpus triage. |
| `CSF_REORDER_DIAG=<names>` | Logs, as `[reorder-diag]` lines, every decision of the whole-set reorder that touches a member whose name contains one of the comma-separated names. Diff two runs' lines to see where a verdict changed between them. |
| `CSF_REORDER_SEQ=1` | Runs both phases of the whole-set reorder plan on one thread; `gate` runs only the gate on one thread. `0` runs the collect phase in parallel, as csf once did, which let the plan differ between identical runs. For tracking down a plan that differs between runs. |
| `CSF_VERIFY_PLAN=1` | Checks the whole-set parameter reorder against compilations of the reordered code, and leaves a method's parameters as written when reordering them would add a compiler error. Slow: minutes on a large solution. Use it when adopting csf on an unfamiliar codebase, or in CI, to prove no reorder breaks the build. |
| `CSF_NO_DAEMON=1` | Run in csf's own process instead of through the background server (same as `--no-daemon`). |

Quick benchmark of where time goes on a whole repo:

```bash
CSF_PHASE_TIMINGS=1 CSF_FINE_TIMINGS=1 csf --no-daemon --check src/ 2>&1 | grep '\[perf'
```

## Project layout

```
src/
  Csf.Domain/     ← Doc IR types, spec constants, PerfTimers
  Csf.Render/     ← Wadler/Hughes pretty-printer
  Csf.Io/         ← read/write with BOM-aware encoding, running git
  Csf.Layout/     ← SyntaxTree → Doc IR (per the spec), the rewriters
  Csf.ProjectFiles/ ← project files: their layout, the check that the project is the same
  Csf.Razor/      ← views: the parts of a page, their layout, the check that the page is the same
  Csf.RazorParser/ ← Microsoft's Razor parser, copied (its own licence, README.md there)
  Csf.Workspace/  ← project loader (.sln/.slnx + msbuild eval), semantic models
  Csf.Daemon/     ← the background server: runs, workspace sessions, the TUI's protocol
  Csf.Cli/        ← entry point, file discovery, parallelism, round-trip safety
test/
  Csf.*.Tests/    ← per-component unit tests
  Csf.GoldenTests/Cases/<N>-<name>/{input.cs,expected.cs}, or .cshtml, .csproj ...
                  ← snapshot regression suite (the spec encoder)
```

## Adding a regression case

1. Create `test/Csf.GoldenTests/Cases/NNN-name/input.cs` and `expected.cs` (input is what you have, expected is what you want); for a view, `input.cshtml` and `expected.cshtml`; for a project file, its own extension.
2. Run `dotnet test test/Csf.GoldenTests`.
3. If it fails, the formatter has a bug — fix the code, not the expected.

## The comment sweep

csf never loses a comment and refuses no file that compiles over one: a comment no layout
rule places goes back between the two tokens it stood between, and the round-trip check
then compares the whole output with the source. `CommentSweepTests` (in
`test/Csf.GoldenTests`) holds csf to that for every place a comment can stand. It writes
into every gap between two tokens of every golden input, once each, `/* c */`, `// c` with
the rest of the line moved down, `// c` on a line of its own, and a directive, and requires
that csf formats the text, keeps what was written exactly once, and leaves its own output
alone on a second pass.

`ViewCommentSweepTests` does the same for the golden views, with Razor, HTML and C# comments
in their whitespace. `GeneratedViewTests` makes views by chance, compiles them with the SDK's
own Razor compiler, runs each before and after csf, and compares what a browser shows.

- A plain `dotnet test` judges a fixed sample of the placements (one in twenty at the end
  of a line, one in two hundred in the middle of one). The scheduled workflow
  `.gitea/workflows/comment-sweep.yml` judges every placement each night; locally that is
  `CSF_COMMENT_SWEEP=full DOTNET_gcServer=1 dotnet test test/Csf.GoldenTests --filter FullyQualifiedName~CommentSweepTests`.
- `CSF_COMMENT_SWEEP_CASES=NNN-name,...` judges those cases only.
- `CSF_COMMENT_SWEEP_REPORT=<file>` writes every judged placement, the tokens around it
  and its outcome to a tab-separated file.

## Spec

- **Spec**: `docs/formatting-spec.md` — every formatting rule, numbered for citation (`spec § N`), each with the code before and after.
- The spec's examples are tests (`SpecExamplesTests` in `test/Csf.GoldenTests`): after a rule change, `CSF_UPDATE_SPEC_EXAMPLES=1 dotnet test test/Csf.GoldenTests` rewrites the after blocks from csf's output; review the diff, then run the tests again without the variable.

## License

csf is source-available under the [PolyForm Noncommercial License 1.0.0](LICENSE.md):
free to use for personal, educational, non-profit and other noncommercial
purposes. Use by or for a business requires a [commercial licence](COMMERCIAL-LICENSE.md):
one flat annual fee per organisation, no seats, no keys, and a free 60-day
evaluation. Contributions are accepted under the terms in
[CONTRIBUTING.md](CONTRIBUTING.md).

csf reads views with a copy of Microsoft's Razor parser, `src/Csf.RazorParser/Vendor`,
which is under the [MIT License](src/Csf.RazorParser/LICENSE-roslyn.txt).
