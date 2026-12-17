using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a <c>checked(expr)</c> or <c>unchecked(expr)</c> expression with no
/// space inside the parentheses (spec § 9).
/// </summary>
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
                        checkedExpression
                            .Keyword,
                        CommentVisitor
                            .TokenThen(
                                "(",
                                checkedExpression
                                    .OpenParenToken,
                                ExpressionVisitor
                                    .Build(
                                        checkedExpression
                                            .Expression))),
                new DocText(
                    ")"),
            ]);
}
