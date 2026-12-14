# csf — opinionated C# / Razor formatter

`csf` is a high-performance, near-zero-config formatter for C# (and Razor) source code. It applies a single, opinionated layout to every file — no flags change it. What a team may choose is which of csf's *rewrites* run — the changes to code rather than to its layout, such as `var`, guard clauses, member order or the removal of unused private members: each can be switched off in `.editorconfig` (see [Choosing rewrites per repository](#choosing-rewrites-per-repository)). With no `.editorconfig` at all, every rewrite is on.

> **Status: C# formatting complete; corpus-hardening in progress.** `csf`
> formats `.cs` / `.csx` files end-to-end — every rule in § 4 of the spec, the
> semantic rewrites, whole-solution member/parameter reordering backed by a
> project loader, and an incremental format cache. It builds as a NativeAOT
> single binary. Razor (`.cshtml` / `.razor`) is **designed but not yet
> implemented** (see the parked spec). Current work hardens the whole-set
> reorder against real-world solutions. The numbered, citable spec is
> `docs/formatting-spec.md`; the active plan
> lives in `docs/plans/` and the completed roadmap in
> `docs/plans/`.

## Quickstart

```bash
# Build
dotnet build

# Install as an on-PATH NativeAOT binary (~/.local/bin/csf); re-run to update
scripts/install-local.sh
# See docs/windows-setup.md for the Windows laptop (install from source).

# Format a file (or directory) in place — just works
dotnet run --project src/Csf.Cli -- path/to/file.cs

# Check mode (CI-friendly): exits 1 if anything would change
dotnet run --project src/Csf.Cli -- --check src/

# Open the interactive dashboard
dotnet run --project src/Csf.Cli -- tui

# Help
dotnet run --project src/Csf.Cli -- --help
```

`csf <path>` formats your files transparently: behind the scenes the work runs
on a background server (auto-spawned, version-guarded, immortal) so repeated
runs stay warm and fast — no flag, no setup, no daemon to manage. Pass
`--no-daemon` (or set `CSF_NO_DAEMON=1`) to format in-process instead, for
hermetic one-shots like CI, sandboxes, and git hooks.

## CLI reference

There are three things you type:

```text
csf [OPTIONS] <PATH>...     Format the given files/directories in place
csf --check <PATH>...       Report what would change; write nothing
csf tui                     Open the interactive dashboard
```

`PATH` arguments are files, directories (formatted recursively), or globs.
A directory walk skips `bin`, `obj`, `node_modules` and `.git`, skips the files
git ignores (never a file git tracks), and follows no symbolic link; each file is
formatted once, however many of the paths reach it. A file named on the command
line is always formatted, and a walk of a folder git ignores takes its files.
Multiple paths are accepted. Formatting runs via the background server by
default (see [Advanced: the daemon](#advanced-the-daemon)); `--no-daemon` opts
out to in-process formatting.

### Options

| Flag | Description |
|------|-------------|
| `-c`, `--check` | Don't write changes; exit 1 if any file would be reformatted. CI-friendly. |
| `--no-daemon` | Format in-process instead of via the background server. Also settable via the `CSF_NO_DAEMON` env var. Use for hermetic one-shots (CI, sandboxes, hooks). |
| `--no-workspace` | Disable the semantic layer; semantic rewriters degrade to warnings and fall back to a BCL-only compilation. |
| `--no-cache` | Disable the incremental format cache for this run. |
| `--clear-cache` | Delete each target repo's `.csf-cache/` and exit without formatting. |
| `-V`, `--version` | Print the version and exit. |
| `-h`, `--help`, `-?` | Show the built-in help text and exit. |

### `csf tui` — interactive dashboard

`csf tui` opens a full-screen terminal UI for the running server (auto-spawning
one if none is running):

```
┌──────────────────────────────────────────────────────────────────────┐
│ csf daemon — 3 sessions · 12 evictions · verify 2/127                │
├──────────────────────────────────────────────────────────────────────┤
│  WORKSPACE                       LOADED       FILES LEASES  IDLE  M  │
│> /home/.../proj-a                2026-05-31…    124      0  2m 4s  -  │
│  /home/.../proj-b                2026-05-30…     45      1  0m 5s  -  │
├──────────────────────────────────────────────────────────────────────┤
│ Event log                                                            │
│ 17:42:01  list-sessions          ok       (3 entries)                │
│ 17:42:05  add-workspace          ok       loadedAt=…                 │
├──────────────────────────────────────────────────────────────────────┤
│ [j/k]select [a]add [d]remove [r]reload [g/G]top/bot [?]help [q]quit │
└──────────────────────────────────────────────────────────────────────┘
```

The session table auto-refreshes every second; the header shows the pool
aggregate. The event log records every TUI-initiated op (add / remove / reload)
with the response status and a one-line summary. Vim-style key bindings:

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

### Advanced: the daemon

You never have to think about the daemon — `csf <path>` manages it for you. It
is an auto-managed implementation detail, documented here only for power users:

- **Auto-managed.** The first `csf <path>` that needs a server spawns one; later
  runs reuse it. The server is **version-guarded** — on a build-identity
  mismatch (you rebuilt `csf`) it is shut down and a fresh one is spawned, so
  the immortal server never serves stale formatting rules.
- **Immortal.** The server does not idle-shut-down; it lives until you stop it,
  a version mismatch restarts it, or the process is killed. The **workspaces**
  pooled inside it are the timed accessories — each is evicted after **1h** of
  no formatting activity by default.
- **`csf daemon --stop`** stops a running server.
- **`csf tui`** inspects it (live session table + event log).

The `daemon` subcommand and its admin verbs (`--status`, `--add-workspace`,
`--remove-workspace`, `--max-sessions`, `--session-idle`, `--idle-timeout`,
`--verify`, `--workspace`, `--stop`) remain functional for scripting and
auto-spawn but are intentionally omitted from `--help`. `--session-idle 0`
disables workspace eviction (keeping warm workspaces immortal alongside the
server).

## Rules and configuration

`csf` is opinionated: its layout is not configurable and needs no
`.editorconfig`. Its rewrites — the rules that change code rather than its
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

> **Cache note.** `unused_private_member` is a *cross-file* rule: its verdict for
> one file can depend on its siblings, so when the rule is enabled (the default)
> `csf` folds the workspace fingerprint into each file's cache-key in workspace
> mode. A change anywhere in the compilation that could revive or kill a private
> member therefore correctly busts the cache. In single-file mode no fingerprint
> is folded (the rule cannot run), so single-file cache keys are unchanged.

### Choosing rewrites per repository

A repository picks its rewrites in `.editorconfig`, so a team adopting `csf`
decides which of them it wants:

```ini
# .editorconfig at the repository root
[*.cs]
# keep members in the order they were written
csf_reorder_members = false
# keep parameters, and the arguments of every call to them, in the order written
csf_reorder_parameters = false
# switch off one rewrite by its id
csf_rule_invert_if = false
```

- `csf_reorder_members` and `csf_reorder_parameters` apply to the whole run: if
  any file in scope turns one off, `csf` skips it everywhere in that run
  (reordering parameters rewrites the call sites in other files too). Put them in
  the root `.editorconfig`.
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

### Line endings

`csf` keeps each file's own line endings. A file whose line breaks are all CRLF
(a Windows checkout with `core.autocrlf`, say) stays CRLF, and an LF file stays
LF, so the same commit formats identically on Windows and on Linux; the
newlines inside a multi-line verbatim or raw string, which are part of its
value, come back byte for byte. A file that mixes CRLF and LF is left unchanged
with a warning, since `csf` cannot tell which kind it means. `end_of_line` in
`.editorconfig` decides only for a file with no line break yet.

## Pre-commit hook

The repo is formatted by its own formatter and kept that way. A tracked
`pre-commit` hook formats staged `.cs` files before each commit. Activate it
once per clone:

```bash
git config core.hooksPath .githooks
```

The hook skips test fixtures (`test/Csf.GoldenTests/Cases/`), benchmark inputs,
build output, and generated code, and formats with `--no-daemon` so a commit
never leaves a daemon lingering. CI runs the same check (`format-check` job) as
a hard gate, so unformatted code fails the build.

What the hook commits:

- csf formats whole files, so a staged file that also has unstaged changes
  aborts the commit: staging csf's result would commit those changes too.
- A parameter reorder rewrites the method's callers, which may lie outside the
  staged set. A caller with no changes of yours is committed with the change; a
  caller with changes of yours aborts the commit.
- Nothing is staged until every check has passed, so an aborted commit leaves
  the index as it was.

When the hook stands aside:

- A commit that concludes a merge, cherry-pick or revert, or that is made while
  a rebase is stopped, leaves its files as they are. Git's own `--continue`
  never runs a pre-commit hook, and formatting there would bury the merged or
  replayed changes in csf's edits. Format the files you resolved before you
  push.
- `CSF_HOOK=check git commit` reports the staged files csf would format,
  changes nothing, and commits them as staged, a partially staged file
  included. `git commit --no-verify` skips the hook altogether.

`scripts/test-hooks.sh` tests this hook and the work-repo hook
(`scripts/id-pre-commit.sh`) end to end in sandbox repos; CI runs it.

### Adopting csf in an existing repository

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
itself. From then on the hook formats only what each commit changes, plus the
callers of a method whose parameters it reorders, so later diffs hold your
changes and little else.

## Continuous integration

To make CI fail when any tracked C# file is not formatted, run `csf` in check
mode — it exits non-zero if a file would change and never writes. Pass
`--no-daemon` so the one-shot stays hermetic and never auto-spawns a server:

```yaml
- name: csf --check
  run: csf --no-daemon --check $(git ls-files '*.cs')
```

The `.githooks/pre-commit` hook above and `.github/workflows/` in this
repository are working references for wiring `csf` into a project.

## Caching

`csf` keeps an incremental format cache so repeated runs skip files it has
already formatted. Each file whose exact content was formatted before by the
same `csf` build (and, in workspace mode, against the same workspace
fingerprint — see the cache note under
[`unused_private_member`](#unused_private_member)) is served from the cache and
the formatting pipeline is skipped — speeding up the pre-commit hook,
editor-on-save, the CI check, and repeated `csf .` runs.

The cache lives in a `.csf-cache/` directory at the git repository root of the
files being formatted. It is self-ignoring — `csf` writes a
`.csf-cache/.gitignore` containing `*`, so it never shows up in `git status`
and you do not edit your own `.gitignore`. Files outside any git repository are
formatted normally, uncached.

The cache holds **one entry per file** — each file's entry is superseded in
place every time the file is reformatted — so the cache is bounded by the
number of files `csf` has formatted in the repository, not by edit churn.
Entries from older `csf` builds are dropped automatically. To reclaim space,
run `csf --clear-cache .` or delete the `.csf-cache/` directory.

- `--no-cache` — disable the cache for one run.
- `--clear-cache` — delete the `.csf-cache/` of each given path's repository and exit.

## Native binary

Build a single-binary native version:

```bash
dotnet publish src/Csf.Cli -c Release -r linux-x64 -p:PublishAot=true -o publish/linux-x64
./publish/linux-x64/csf --version
```

## Diagnostics

All of these are opt-in environment variables, off by default, and **none change formatting** —
they only emit extra information to stderr. The two timing variables are zero-overhead when unset,
so they are safe to leave wired into a build.

| Env var | What it does |
|---------|--------------|
| `CSF_PHASE_TIMINGS=1` | Print the top-level phase breakdown at the end of a run: workspace load (with `(project, TFM)` compilation count), parameter reorder, dead-candidate analysis, and per-file format. The first place to look when a run feels slow. |
| `CSF_FINE_TIMINGS=1` | Print a fine-grained per-file profile: the pipeline seams (`parse` / `bindPrimary` / `rewrite` / `bindRender` / `build` / `render` / `roundtrip`), the `rewrite` sub-stages (`semanticPipeline` / `syntacticPipeline` / `newspaper` / …), and **every semantic rule by descending cost** (`[perf-rule]`). Times are CPU-seconds summed across the parallel loop — the ratios are the signal. Use it to find which rule or phase dominates before optimizing. |
| `CSF_DEBUG_REFS=1` | Print the specific reference behind every project that loads *degraded* — the package DLL or project reference that did not resolve. A degraded project keeps the workspace from *fully sound*, which disables `unused_private_member`; this names the missing piece. (The default-on degradation summary only names the project + category.) |
| `CSF_DEBUG_DUMP_BROKEN=1` | When the round-trip check fails on a file, writes `{file}.csf-broken` (the renderer's output) and `{file}.csf-rewritten` (the rewriter's pre-render tree as canonical text) next to the source. Diff them to see where the renderer diverged from the AST. Used during corpus triage. |
| `CSF_NO_DAEMON=1` | Format in-process instead of via the background server (same as `--no-daemon`). |

Quick benchmark of where time goes on a whole repo:

```bash
CSF_PHASE_TIMINGS=1 CSF_FINE_TIMINGS=1 csf --no-daemon --check src/ 2>&1 | grep '\[perf'
```

## Project layout

```
src/
  Csf.Domain/     ← Doc IR types, spec constants, PerfTimers
  Csf.Render/     ← Wadler/Hughes pretty-printer
  Csf.Io/         ← read/write with BOM-aware encoding, the format cache
  Csf.Layout/     ← SyntaxTree → Doc IR (per spec § 4), the rewriters
  Csf.Workspace/  ← project loader (.sln/.slnx + msbuild eval), semantic models
  Csf.Daemon/     ← the background server + warm workspace session pool
  Csf.Cli/        ← entry point, file discovery, parallelism, round-trip safety
test/
  Csf.*.Tests/    ← per-component unit tests
  Csf.GoldenTests/Cases/<N>-<name>/{input.cs,expected.cs}
                  ← snapshot regression suite (the spec encoder)
```

## Adding a regression case

1. Create `test/Csf.GoldenTests/Cases/NNN-name/input.cs` and `expected.cs` (input is what you have, expected is what you want).
2. Run `dotnet test test/Csf.GoldenTests`.
3. If it fails, the formatter has a bug — fix the code, not the expected.

## Spec & plans

- **Spec**: `docs/formatting-spec.md` — every formatting rule, numbered for citation.
- **Active plan**: `docs/plans/` — the in-flight work (the corpus reorder-hardening plan).
- **Completed roadmap**: `docs/plans/` — the executed plans + their completion docs, from "empty solution" through the project loader.

## License

(TBD — pick a license before public release.)
