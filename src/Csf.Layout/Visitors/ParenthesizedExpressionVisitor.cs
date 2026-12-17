using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a parenthesized expression (spec § 9: no space inside the parens).
/// </summary>
internal static class ParenthesizedExpressionVisitor
{
    public static Doc Build(
        ParenthesizedExpressionSyntax parenthesized)
        => new DocConcat(
            [
                CommentVisitor
                    .TokenThen(
                        "(",
                        parenthesized
                            .OpenParenToken,
                        ExpressionVisitor
                            .Build(
                                parenthesized
                                    .Expression)),
                new DocText(
                    ")"),
            ]);
}
