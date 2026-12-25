# Contributing to csf

Bug reports with a minimal `.cs` input and the output you expected are the
most useful contribution: they become golden cases.

## Code

- Clone, build with the .NET SDK pinned in `global.json`, run `dotnet test`.
- Every formatting change needs a golden case under `test/Csf.GoldenTests/Cases`
  and must leave the whole tree formatted as csf itself formats it (CI checks).
- The spec's examples are tests: after a rule change, run
  `CSF_UPDATE_SPEC_EXAMPLES=1 dotnet test test/Csf.GoldenTests` to regenerate the
  `after` blocks in `docs/formatting-spec.md`, then commit the document.
- A new golden case takes part in the comment sweep: list the comment placements
  csf refuses in it with the command under "Adding a regression case" in the
  README. That list may only shrink otherwise.
- Keep the one layout: csf is opinionated by design, so options are not added
  for taste; see the numbered rules in the spec.

## Licence of contributions

csf is licensed to the public under the PolyForm Noncommercial License 1.0.0
and to organisations under a separate commercial licence. For that to remain
possible, contributions come with the following terms, which you accept by
opening a pull request:

1. You confirm that you wrote the contribution, or otherwise have the right to
   submit it under these terms, and that it is not subject to an employer's or
   other party's claim that would prevent this.
2. You grant the author of csf a perpetual, worldwide, non-exclusive,
   royalty-free, irrevocable licence to use, reproduce, modify, distribute,
   sublicense and relicense your contribution, in whole or in part, under any
   terms, including the commercial licence.
3. You keep the copyright in your contribution and may use it elsewhere as you
   wish.

Add a `Signed-off-by: Name <email>` line to each commit (`git commit -s`) to
record your acceptance.
