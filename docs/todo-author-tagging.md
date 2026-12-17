# csf — TODO author tagging — design

**STATUS (2026-12-16):** done — `TodoAuthorRewriter` and `CanonicalTodoRewriter` (Csf.Layout) with `GitBlameProvider` (Csf.Io) ship as designed; the plan and its completion note are in `archive/`; this spec stays here because three test files cite it by this path.

> Plan 5, sub-project 1 of 4 (the others: formatting daemon · incremental
> caches · Razor — Razor is sequenced last). This is the smallest and
> lowest-risk Plan 5 sub-project.
>
> ⚠️ **Brainstormed solo while the user was unavailable.** Every decision below
> marked **⚠ BEST-GUESS** was made without the user and must be confirmed when
> they return. The rest follow directly from the existing codebase.

## Summary

`csf` already canonicalizes TODO-family comment markers — `CanonicalTodoRewriter`
(Plan 3 Task 3) rewrites `// todo`, `//FIXME`, `// Hack:` etc. to a canonical
`// TODO`, `// FIXME`, `// HACK`, `// XXX`. Its doc comment notes the deferred
piece: *"Author tagging (`TODO(@user)`) is deferred — needs git blame data not
available here."*

This sub-project adds that author tag. An untagged marker gains a `(@handle)`
naming whoever last touched that line, per `git blame`:

```
// TODO: handle the empty case
        becomes
// TODO(@handle): handle the empty case
```

## Goals

- Tag untagged `TODO` / `FIXME` / `HACK` / `XXX` markers with the line's last
  author, resolved by `git blame`.
- Leave already-tagged markers (`// TODO(@x): …`) untouched — the rewrite is
  idempotent.
- Degrade cleanly: when the file is not in a git repository, git is
  unavailable, or the line is not yet committed, the marker is left untagged
  (still canonicalized by `CanonicalTodoRewriter`). Tagging never fails a
  format run.

## Non-goals

- Any non-`.cs` file type.

`CanonicalTodoRewriter` was extended alongside this work so its *case*
canonicalization covers the same four comment kinds as author tagging (D7) —
both rewriters share the `CommentLineEditor` scaffolding.

## Decisions

| # | Decision | Status |
|---|----------|--------|
| D1 | **Markers tagged:** `TODO`, `FIXME`, `HACK`, `XXX` — the four `CanonicalTodoRewriter` already recognizes. | Follows existing code. |
| D2 | **Tag placement:** `(@handle)` is inserted immediately after the marker word, before any `:` or text — `// TODO: x` → `// TODO(@h): x`, `// TODO x` → `// TODO(@h) x`. | Follows the `TODO(@user)` form named in the spec. |
| D3 | **Handle = the git author's e-mail local-part** (the text before `@`): `azalea.leah.harper@gmail.com` → `@azalea.leah.harper`. | **User-confirmed.** |
| D4 | **Author source:** `git blame --porcelain <file>` → for each line, the *commit* author (`author-mail`). | **User-confirmed** (author, not committer). |
| D5 | **Uncommitted lines:** a marker on a line `git blame` reports as not-yet-committed is tagged with the **current `git config user.email`** handle — whoever is editing now. When that config is unset the line is left untagged. | **User-confirmed** (changed from the original best-guess of "leave untagged"). |
| D6 | **Already-tagged markers:** a marker immediately followed by *any* `(…)` — an author tag or another annotation such as `(Task 20)` — is left untouched. | Required for idempotency; avoids `TODO(@h)(Task 20)` double-parens. |
| D7 | **Comment scope:** all comment kinds — `//`, `///` XML-doc, `/* … */`, `/** … */`. The marker is located per physical line, so a multi-line block comment tags the right line; the reconstructed trivia is re-parsed so a `///` comment stays a doc comment. | **User-confirmed** (changed from the original best-guess of "`//` only"). |
| D8 | **No-git fallback:** not a repo / `git` not on `PATH` / blame fails → tagging is skipped silently for that file; the format run still succeeds. | Follows the "tagging never fails a run" goal. |
| D9 | **Marker strictness:** a marker is tagged only when immediately followed by `:` — `// TODO: x` is a task; `// TODO author tagging` (the word in prose) is not. (A marker followed by `(…)` is a real marker too but already parenthesized, so D6 leaves it.) | **User-confirmed** (added after the autonomous run tagged a non-task comment). |

## Architecture

### The line-number problem

Author tagging needs each marker's **original** source line, because that is
what `git blame` indexes. Every rewriter that runs before the tagging pass can
shift line numbers (`AttributeListSplitterRewriter`, the semantic rewriters,
…). Therefore the tagging pass must run **first** — on the freshly parsed tree,
whose positions still match the file on disk exactly.

### Components

- **`GitBlameProvider`** (new, in `Csf.Io`) — its static `Blame(filePath)` runs
  `git blame --porcelain <file>` as a subprocess and returns a `line → handle?`
  map (an uncommitted line maps to the current `git config user.email` handle).
  Each file is blamed once per format run. A not-a-repo / no-git / error result
  resolves to `null` ("blame unavailable") without throwing.
- **`TodoAuthorRewriter`** (new, in `Csf.Layout.Rewriters`) — a
  `CSharpSyntaxRewriter` over comment trivia. Constructed per file with the
  file's `line → handle?` map. For each single-line comment that (a) matches a
  TODO-family marker and (b) is not already tagged, it looks up the comment's
  line, and if a handle is found, inserts `(@handle)` after the marker. It does
  **not** canonicalize case — it matches case-insensitively and leaves casing
  to `CanonicalTodoRewriter`.
- **Pipeline wiring** — `TodoAuthorRewriter` runs as the very first transform,
  before the semantic pipeline and before `RewriterPipeline.Default`. Because
  it is per-file (it needs blame data) it cannot live in the static
  `RewriterPipeline.Default`; `FormatRunner` builds it from the file path and
  applies it first, the same way the semantic pipeline is built per file.
  `CanonicalTodoRewriter` (already in `RewriterPipeline.Default`) then
  canonicalizes `// todo(@h)` → `// TODO(@h)` later in the pipeline — its regex
  treats `(@h)` as part of the trailing `rest` group, so the tag survives.

### Data flow

```
FormatRunner.FormatAsync(path)
  → GitBlameProvider.Blame(path)    → line → handle? map  (or null = "unavailable")
  → parse source → tree
  → TodoAuthorRewriter(map).Visit(tree)        ← FIRST, line numbers intact
  → semantic pipeline → RewriterPipeline.Default (incl. CanonicalTodoRewriter)
  → layout → render → round-trip check → write
```

## Performance

`git blame` is a subprocess per file — too expensive to run on every file. The
provider is invoked **only for files that contain a TODO-family marker** (a
cheap substring/regex pre-scan of the source gates it). Most files have no
marker and pay nothing. The corpus run (4289 files) blames only the marker-
bearing subset; the corpus test's existing 30 s budget is re-measured during
implementation and the budget raised if the marker subset is large.

## Error handling

- Tagging never throws into the format pipeline: any `GitBlameProvider` failure
  (no git, not a repo, blame error, timeout) resolves to "blame unavailable"
  and the file formats normally, markers untagged (D8).
- Round-trip safety: inserting `(@handle)` only changes comment trivia — the
  same class of change `CanonicalTodoRewriter` already makes — so the existing
  spec § 8 round-trip check is unaffected.
- Idempotency: a second run sees `// TODO(@h):` as already-tagged (D6) and
  makes no change. `format(format(x)) == format(x)` holds.

## Testing

- **Unit tests** — `TodoAuthorRewriter` against a synthetic `line → handle`
  map: untagged marker tagged; already-tagged marker untouched; uncommitted
  (`null` handle) line untouched; each of the four markers; `///` doc comment;
  a non-marker comment (`// todos are fun`) untouched.
- **`GitBlameProvider`** — against a small throwaway git repo created in the
  test (commit a file, assert the blame map); not-a-repo path → unavailable.
- **Golden test** — a case under a fixture git repo, or a unit-level golden
  driven through `FormatRunner`, since goldens cannot otherwise carry git
  history. (**⚠ BEST-GUESS** on the golden mechanism — to validate in the
  plan; the existing golden harness has no git fixture.)
- Full suite green; corpus run still green and within (a re-measured) budget.

## Risks and open questions

- **R1 — handle form (D3).** The single most likely thing the user will want
  to change. Implementation isolates handle derivation in one method so a
  change is local.
- **R2 — golden testing with git history.** The golden harness formats files
  in isolation with no git repo. Author tagging needs blame data, so either the
  golden harness gains a per-case git-fixture mechanism, or author tagging is
  covered only by `FormatRunner`-level tests. To settle in the plan.
- **R3 — corpus performance.** Subprocess-per-marker-file could be slow on a
  marker-heavy corpus. Mitigated by the marker pre-scan gate; measured during
  implementation.
