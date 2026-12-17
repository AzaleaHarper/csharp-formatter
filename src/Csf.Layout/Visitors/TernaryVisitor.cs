using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a conditional expression: the condition on its line, then <c>?</c> and
/// <c>:</c> each starting a line one level in.
/// </summary>
internal static class TernaryVisitor
{
    public static Doc Build(
        ConditionalExpressionSyntax ternary)
        => new DocConcat(
            [
                ExpressionVisitor
                    .Build(
                        ternary
                            .Condition),
                ConditionComment(
                    ternary
                        .Condition),
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            DocLine.Hard,
                            CommentVisitor
                                .BuildLeading(
                                    ternary
                                        .QuestionToken),
                            CommentVisitor
                                .TokenThen(
                                    "? ",
                                    ternary
                                        .QuestionToken,
                                    ExpressionVisitor
                                        .Build(
                                            ternary
                                                .WhenTrue)),
                            // The false branch's same-line comment is the caller's, as for
                            // any expression's last token.
                            CommentVisitor
                                .BuildSameLineTrailing(
                                    ternary
                                        .WhenTrue
                                        .GetLastToken()),
                            DocLine.Hard,
                            CommentVisitor
                                .BuildLeading(
                                    ternary
                                        .ColonToken),
                            CommentVisitor
                                .TokenThen(
                                    ": ",
                                    ternary
                                        .ColonToken,
                                    ExpressionVisitor
                                        .Build(
                                            ternary
                                                .WhenFalse)),
                        ])),
            ]);

    // A broken binary condition already ends with its last operand's comment, so it gets
    // nothing more here.
    private static Doc ConditionComment(
        ExpressionSyntax condition)
        => condition is BinaryExpressionSyntax binary
            && ExpressionWrapping
                .Breaks(
                    binary)
            ? DocEmpty.Instance
            : CommentVisitor
                .BuildSameLineTrailing(
                    condition
                        .GetLastToken());
}
