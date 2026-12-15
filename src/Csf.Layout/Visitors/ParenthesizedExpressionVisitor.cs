using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a parenthesized expression: <c>(inner)</c>. Spec § 4.9 — no
/// space inside the parens.
/// </summary>
/// <remarks>Plan 2 / Task 15. Recurses into the inner expression via
/// <see cref="ExpressionVisitor"/>.</remarks>
internal static class ParenthesizedExpressionVisitor
{
    public static Doc Build(
        ParenthesizedExpressionSyntax parenthesized)
        => new DocConcat(
            [
                CommentVisitor
                    .TokenThen(
                        "(",
                        parenthesized.OpenParenToken,
                        ExpressionVisitor
                            .Build(
                                parenthesized.Expression)),
                new DocText(
                    ")"),
            ]);
}
