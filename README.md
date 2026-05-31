# csf — opinionated C# / Razor formatter

`csf` is a high-performance, zero-config formatter for C# (and Razor) source code. It applies a single, opinionated style to every file. There is no configuration. There are no flags that change formatting behavior.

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

# Format a file in place
dotnet run --project src/Csf.Cli -- path/to/file.cs

# Check mode (CI-friendly): exits 1 if anything would change
dotnet run --project src/Csf.Cli -- --check src/

# Help
dotnet run --project src/Csf.Cli -- --help
```

## CLI reference

`csf` has two top-level modes: a stateless **one-shot** formatter (the default), and a long-lived **daemon** that holds warm workspace sessions across requests. The full grammar:

```text
csf [OPTIONS] [PATHS...]
csf daemon [--workspace <root>]... [--idle-timeout <duration>] [--max-sessions <n>] [--session-idle <duration>] [--verify <rate>]
csf daemon --add-workspace <root> [--json]
csf daemon --remove-workspace <root> [--json]
csf daemon --status [--json]
csf daemon --tui
```

### One-shot options

| Flag | Description |
|------|-------------|
| `-c`, `--check` | Don't write changes; exit 1 if any file would be reformatted. CI-friendly. |
| `--daemon` | Route the format through a running `csf daemon` over its Unix socket instead of formatting in-process. Spawns the daemon automatically if not already running. |
| `--workspace` | Enable semantic rewrites backed by a per-file `SemanticModel` (default). |
| `--no-workspace` | Disable the semantic layer; semantic rewriters degrade to warnings and fall back to a BCL-only compilation. |
| `--no-cache` | Disable the incremental format cache for this run. |
| `--clear-cache` | Delete each target repo's `.csf-cache/` and exit without formatting. |
| `-V`, `--version` | Print the version and exit. |
| `-h`, `--help`, `-?` | Show the built-in help text and exit. |

`PATHS` are files, directories (formatted recursively), or globs. Multiple paths are accepted.

### `csf daemon` — server mode

Starts a daemon that listens on a per-workspace Unix domain socket. Requests for workspaces that weren't pre-warmed still work — they lazy-load on first use, then stay warm under the LRU pool until evicted.

| Flag | Default | Description |
|------|---------|-------------|
| `--workspace <root>` | none | Pre-warm a workspace at startup. Repeatable: pass multiple times to pre-warm several workspaces. |
| `--idle-timeout <duration>` | disabled | Auto-shut-down the daemon process after this much idle time. Duration is a number with an `s` / `m` / `h` suffix (e.g. `30s`, `5m`, `2h`). |
| `--max-sessions <n>` | `16` | Cap the multi-workspace session pool at `n` entries. LRU evicts the least-recently-used idle session when the cap is exceeded. `0` means unbounded. |
| `--session-idle <duration>` | disabled | Evict idle warm sessions from the pool after this long without an acquire. Per-session, distinct from `--idle-timeout`'s process-wide shutdown. Same `s` / `m` / `h` grammar. |
| `--verify <rate>` | `0.02` | Sample `rate` (0–1) of requests through a second cacheless format pass and assert byte-equality against the warm result. `0` disables; `1.0` verifies every request (CI / soak mode). Mismatches go to stderr and `${XDG_STATE_HOME:-~/.local/state}/csf/verify-mismatches.log`. |

Multiple concurrent format requests are served in parallel:
- Across distinct workspaces, requests run fully independently (per-request `AsyncLocal` workspace publish).
- Within the same workspace, requests share an immutable `WorkspaceSnapshot` captured under a brief read lock; the format itself runs without holding any session lock. Writers (`op:reload`, file-system watcher) take a short write lock to swap state.

### `csf daemon --status` — admin verb

Reads the running daemon's session table and prints one row per warm workspace: workspace root, `loadedAt` (ISO-8601), tracked-file count, lease count, and the eviction marker. Suitable for ad-hoc inspection and TUI integrations.

| Flag | Description |
|------|-------------|
| `--status` | Print the warm-session table to stdout. |
| `--json` | Emit the raw protocol response as JSON instead of the formatted table. Pair with `--status` for tool integrations. |

### `csf daemon --tui` — interactive dashboard

Launches a full-screen terminal UI for the running daemon:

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

The table auto-refreshes every second from `op:list-sessions`; the header shows the pool aggregate from `op:ping`. The event log records every TUI-initiated op (add / remove / reload) with the response status and a one-line summary.

Vim-style key bindings:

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

Auto-spawns the daemon if one isn't already running, matching the existing `--status` / `--add-workspace` / `--remove-workspace` admin verbs.

## Pre-commit hook

The repo is formatted by its own formatter and kept that way. A tracked
`pre-commit` hook formats staged `.cs` files before each commit. Activate it
once per clone:

```bash
git config core.hooksPath .githooks
```

The hook skips test fixtures (`test/Csf.GoldenTests/Cases/`), benchmark inputs,
build output, and generated code. CI runs the same check (`format-check` job)
as a hard gate, so unformatted code fails the build.

## Continuous integration

To make CI fail when any tracked C# file is not formatted, run `csf` in check
mode — it exits non-zero if a file would change and never writes:

```yaml
- name: csf --check
  run: csf --check $(git ls-files '*.cs')
```

The `.githooks/pre-commit` hook above and `.github/workflows/` in this
repository are working references for wiring `csf` into a project.

## Caching

`csf` keeps an incremental format cache so repeated runs skip files it has
already formatted. Each file whose exact content was formatted before by the
same `csf` build is served from the cache and the formatting pipeline is
skipped — speeding up the pre-commit hook, editor-on-save, the CI check, and
repeated `csf .` runs.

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

| Env var | Default | What it does |
|---------|---------|--------------|
| `CSF_DEBUG_DUMP_BROKEN=1` | unset | When the round-trip check fails on a file, writes `{file}.csf-broken` (the renderer's output) and `{file}.csf-rewritten` (the rewriter's pre-render tree as canonical text) next to the source. Diff them to see where the renderer diverged from the AST. Used during corpus triage — does not change formatting. |

## Project layout

```
src/
  Csf.Domain/   ← Doc IR types + spec constants
  Csf.Render/   ← Wadler/Hughes pretty-printer
  Csf.Io/       ← read/write with BOM-aware encoding
  Csf.Layout/   ← SyntaxTree → Doc IR (per spec § 4)
  Csf.Cli/      ← entry point, file discovery, parallelism, round-trip safety
test/
  Csf.*.Tests/  ← per-component unit tests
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
