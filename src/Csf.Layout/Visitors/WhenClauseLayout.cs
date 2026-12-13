using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// The <c>when</c> clause of a switch expression arm or of a <c>case</c> label (her ruling,
/// 2026-12-13), placed as <see cref="DocBreakBeforeTail"/> places a tail after an empty head:
/// on the line before it while that line fits through what follows the clause (a result's
/// first line, <c>:</c>); else on the next line, one level in, while that line fits so; else
/// on the line before it while that line fits up to <c> =&gt;</c>, the result going below;
/// else on the next line so; else on the line before it with its condition broken there,
/// since moving it would gain nothing. The
/// condition stays on one line while it fits, as an if condition does. A compound
/// <c>&amp;&amp;</c>/<c>||</c> chops by its shape (<see cref="ConditionDoc.IsCompound"/>), its
/// operators one level in from the line <c>when</c> is on, the clause on the line before it
/// while its first operand fits there; so does a condition holding a comment that the
/// visitors chop, since its flat text cannot carry the comment. Until 2026-12-13 a condition
/// the visitors chop by shape chopped at any width (<c>when item</c> above <c>.IsReady</c>),
/// and a clause too long for its line broke inside its condition on the pattern's line.
/// </summary>
internal static class WhenClauseLayout
{
    /// <summary>
    /// The clause, from the space before <c>when</c>. <paramref name="tail"/> follows a
    /// condition on one line or one chopped by its shape, and places itself (a result stays
    /// after <c>=&gt;</c> while it fits); <paramref name="tailAfterBroken"/> follows a
    /// condition broken because it did not fit even on a line of its own.
    /// </summary>
    public static Doc Build(
        Doc tail,
        Func<Doc> tailAfterBroken,
        WhenClauseSyntax whenClause)
    {
        var condition
            = whenClause
                .Condition;

        if (ChopsByShape(condition))
        {
            DocConcat chopped
                = new(
                    [
                        new DocText(
                            "when "),
                        ExpressionVisitor
                            .BuildBodyLevelInline(
                                condition),
                        tail,
                    ]);

            return new DocBreakBeforeTail(
                Head: DocEmpty.Instance,
                Tail: chopped);
        }

        // The condition is read as one line in every placement but the last, so the result
        // alone decides whether the line breaks after ` =>`; a condition holding a comment
        // stays one text at any width, as FlatWhileItFits keeps it.
        DocConcat flat
            = new(
                [
                    new DocText(
                        "when "),
                    new DocText(
                        NormalizedText
                            .SafeNormalizedText(
                                condition)
                            .Trim()),
                    CommentVisitor
                        .OwnedTrailingCommentOfText(
                            condition),
                    tail,
                ]);

        return new DocBreakBeforeTail(
            Fallback: CommentVisitor
                .HasNothingButWhitespaceInside(
                    condition)
                ? new DocConcat(
                    [
                        new DocText(
                            "when "),
                        ExpressionVisitor
                            .BuildBodyLevelInline(
                                condition),
                        tailAfterBroken(),
                    ])
                : flat,
            Head: DocEmpty.Instance,
            Tail: flat);
    }

    private static bool ChopsByShape(
        ExpressionSyntax condition)
        => ConditionDoc
            .IsCompound(
                condition)
            || !CommentVisitor
                .HasNothingButWhitespaceInside(
                    condition)
                && ExpressionWrapping
                    .Wraps(
                        condition);
}
