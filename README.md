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
