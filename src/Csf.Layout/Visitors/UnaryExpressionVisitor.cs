using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for the unary expression forms: prefix (<c>-x</c>, <c>!x</c>,
/// <c>~x</c>, <c>++x</c>, <c>--x</c>, <c>^x</c>) and postfix (<c>x++</c>, <c>x--</c>,
/// <c>x!</c> suppress-nullable). Spec § 4.9 — no space between operator and operand.
/// </summary>
/// <remarks>Plan 2 / Task 16. Recurses into the operand via <see cref="ExpressionVisitor"/>.</remarks>
internal static class UnaryExpressionVisitor
{
    public static Doc Build(
        PostfixUnaryExpressionSyntax postfix)
        => new DocConcat(
            [
                ExpressionVisitor
                    .Build(
                        postfix.Operand),
                new DocText(
                    postfix
                        .OperatorToken
                        .Text),
            ]);

    public static Doc Build(
        PrefixUnaryExpressionSyntax prefix)
        => new DocConcat(
            [
                CommentVisitor
                    .TokenThen(
                        prefix
                            .OperatorToken
                            .Text,
                        prefix.OperatorToken,
                        ExpressionVisitor
                            .Build(
                                prefix.Operand)),
            ]);
}
