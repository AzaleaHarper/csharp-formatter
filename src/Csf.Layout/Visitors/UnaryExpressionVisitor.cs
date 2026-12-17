using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for prefix and postfix unary expressions (spec § 9: no space after a unary
/// operator).
/// </summary>
internal static class UnaryExpressionVisitor
{
    public static Doc Build(
        PostfixUnaryExpressionSyntax postfix)
        => new DocConcat(
            [
                ExpressionVisitor
                    .Build(
                        postfix
                            .Operand),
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
                        prefix
                            .OperatorToken,
                        ExpressionVisitor
                            .Build(
                                prefix
                                    .Operand)),
            ]);
}
