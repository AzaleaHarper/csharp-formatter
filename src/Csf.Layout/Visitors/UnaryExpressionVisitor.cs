using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for prefix and postfix unary expressions (spec § 9: no space after a unary
/// operator, except between two that would read as one: <c>- -x</c>).
/// </summary>
internal static class UnaryExpressionVisitor
{
    public static Doc Build(
        PostfixUnaryExpressionSyntax postfix)
        => new DocConcat(
            [
                ExpressionVisitor.Build(postfix.Operand),
                new DocText(
                    postfix
                        .OperatorToken
                        .Text),
            ]);

    public static Doc Build(
        PrefixUnaryExpressionSyntax prefix)
        => new DocConcat(
            [
                CommentVisitor.TokenThen(
                    prefix.OperatorToken,
                    ReadsAsOneOperator(prefix)
                        ? new DocConcat(
                            [
                                new DocText(" "),
                                ExpressionVisitor.Build(prefix.Operand),
                            ])
                        : ExpressionVisitor.Build(prefix.Operand)),
            ]);

    // `- -x`, `- --x`, `+ +x`, `& &x`: the operand's first token starts with the operator's
    // last character, and without a space the two are another operator.
    private static bool ReadsAsOneOperator(
        PrefixUnaryExpressionSyntax prefix)
        => prefix
            .OperatorToken
            .Text[^1] is '-'
        or '+'
        or '&'
        && prefix
            .Operand
            .GetFirstToken()
            .Text is
        {
            Length: > 0,
        } first
        && first[0]
            == prefix
                .OperatorToken
                .Text[^1];
}
