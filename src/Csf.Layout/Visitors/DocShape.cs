using Csf.Domain;

namespace Csf.Layout.Visitors;

/// <summary>
/// Structural predicates over a built <see cref="Doc"/> tree. Lets a visitor decide
/// layout based on what a child Doc will actually render as — without a width budget
/// or a <c>DocRenderer</c> reference.
/// </summary>
/// <remarks>
/// Plan 4 / Task 24c. The <c>=</c>-newline rule for assignment statements wraps only
/// when the right-hand side is multi-line; <see cref="IsMultiLine"/> answers that by
/// scanning the RHS Doc for a hard line break (or a blank line). A chain, a wrapped
/// binary, a chopped argument list, a ternary, a switch expression, and a braced
/// initializer all emit a <see cref="DocLine"/> with <see cref="LineMode.Hard"/>; a
/// simple identifier / literal / member access does not.
/// </remarks>
internal static class DocShape
{
    /// <summary>
    /// True when <paramref name="doc"/> renders on more than one line — i.e. it
    /// contains a hard line break or a blank line anywhere in its tree.
    /// </summary>
    /// <remarks>
    /// A non-forced <see cref="DocGroup"/> is width-dependent: it renders flat whenever
    /// it fits, which this width-blind probe cannot know. It reports the group's FLAT
    /// projection (a <see cref="DocIfBreak"/> inside resolves to its
    /// <see cref="DocIfBreak.WhenFlat"/> arm) — the common, fits case — so a short
    /// may-break group (issue #297's lambda-argument list) keeps the same answer the
    /// old always-flat rendering gave. A forced group reports its broken content.
    /// </remarks>
    public static bool IsMultiLine(
        Doc doc)
        => IsMultiLine(assumeFlat: false, doc: doc);

    private static bool IsMultiLine(
        bool assumeFlat,
        Doc doc)
        => doc switch
        {
            DocBlankLine => true,
            DocLine line => line.Mode == LineMode.Hard,
            DocConcat concat =>
                concat
                    .Items
                    .Any(item => IsMultiLine(assumeFlat, item)),
            DocGroup group =>
                group
                    .ShouldBreak
                    ? IsMultiLine(
                        assumeFlat: false,
                        doc: group
                            .Inner)
                    : IsMultiLine(
                        assumeFlat: true,
                        doc: group
                            .Inner),
            DocIfBreak ifBreak =>
                assumeFlat
                    ? IsMultiLine(
                        assumeFlat: true,
                        doc: ifBreak
                            .WhenFlat)
                    : IsMultiLine(assumeFlat: false, doc: ifBreak.WhenBroken) || IsMultiLine(assumeFlat: false, doc: ifBreak.WhenFlat),
            DocIndent indent => IsMultiLine(
                assumeFlat,
                indent
                    .Inner),
            DocOutdent outdent => IsMultiLine(
                assumeFlat,
                outdent
                    .Inner),
            _ => false,
        };
}
