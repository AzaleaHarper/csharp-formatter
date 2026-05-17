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
    public static bool IsMultiLine(
        Doc doc)
        => doc switch
        {
            DocBlankLine => true,
            DocLine line => line.Mode == LineMode.Hard,
            DocConcat concat =>
                concat
                    .Items
                    .Any(
                        IsMultiLine),
            DocGroup group => group.ShouldBreak || IsMultiLine(group.Inner),
            DocIfBreak ifBreak => IsMultiLine(ifBreak.WhenBroken) || IsMultiLine(ifBreak.WhenFlat),
            DocIndent indent => IsMultiLine(
                indent
                    .Inner),
            DocOutdent outdent => IsMultiLine(
                outdent
                    .Inner),
            _ => false,
        };
}
