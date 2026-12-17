using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a conditional expression, broken in every position: the condition on
/// its line, its own operator lines at the statement's continuation level, then <c>?</c>
/// and <c>:</c> each starting a line at that same level; a branch steps its own
/// continuation from its <c>?</c> or <c>:</c> line (spec § 3).
/// </summary>
internal static class TernaryVisitor
{
    public static Doc Build(
        ConditionalExpressionSyntax ternary)
        => Build(
            ternary,
            continuationIndent: 1);

    /// <param name="continuationIndent">
    /// The indent of the <c>?</c> and <c>:</c> lines, in levels from the line the ternary
    /// starts on (<see cref="ExpressionVisitor.Build(ExpressionSyntax, int)"/>).
    /// </param>
    public static Doc Build(
        ConditionalExpressionSyntax ternary,
        int continuationIndent)
        => new DocConcat(
            [
                ExpressionVisitor.Build(
                    ternary.Condition,
                    continuationIndent),
                ConditionComment(
                    ternary.Condition),
                DocIndentation.Indented(
                    continuationIndent,
                    new DocConcat(
                        [
                            DocLine.Hard,
                            CommentVisitor.BuildLeading(
                                ternary.QuestionToken),
                            CommentVisitor.TokenThen(
                                "? ",
                                ternary.QuestionToken,
                                ExpressionVisitor.Build(
                                    ternary.WhenTrue)),
                            // The false branch's same-line comment is the caller's, as for
                            // any expression's last token.
                            CommentVisitor.BuildSameLineTrailing(
                                ternary
                                    .WhenTrue
                                    .GetLastToken()),
                            DocLine.Hard,
                            CommentVisitor.BuildLeading(
                                ternary.ColonToken),
                            CommentVisitor.TokenThen(
                                ": ",
                                ternary.ColonToken,
                                ExpressionVisitor.Build(
                                    ternary.WhenFalse)),
                        ])),
            ]);

    // A broken binary condition already ends with its last operand's comment, so it gets
    // nothing more here.
    private static Doc ConditionComment(
        ExpressionSyntax condition)
        => condition is BinaryExpressionSyntax binary
            && ExpressionWrapping.Breaks(
                binary)
            ? DocEmpty.Instance
            : CommentVisitor.BuildSameLineTrailing(
                condition
                    .GetLastToken());
}
