using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a <c>checked(expr)</c> / <c>unchecked(expr)</c> expression. Spec
/// § 4.9 — no space inside the parentheses; the keyword sits directly against the
/// opening paren.
/// </summary>
/// <remarks>Plan 2 / Task 19. Recurses into the inner expression via
/// <see cref="ExpressionVisitor"/>.</remarks>
internal static class CheckedExpressionVisitor
{
    public static Doc Build(
        CheckedExpressionSyntax checkedExpression)
        => new DocConcat(
            [
                CommentVisitor
                    .TokenThen(
                        checkedExpression
                            .Keyword
                            .Text,
                        checkedExpression.Keyword,
                        CommentVisitor
                            .TokenThen(
                                "(",
                                checkedExpression.OpenParenToken,
                                ExpressionVisitor
                                    .Build(
                                        checkedExpression.Expression))),
                new DocText(
                    ")"),
            ]);
}
