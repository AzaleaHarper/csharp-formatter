using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

internal static class AwaitVisitor
{
    public static Doc Build(
        AwaitExpressionSyntax awaitExpression)
        => new DocConcat(
            [
                CommentVisitor.TokenThen(
                    $"{awaitExpression
                        .AwaitKeyword
                        .Text} ",
                    awaitExpression.AwaitKeyword,
                    ExpressionVisitor.Build(
                        awaitExpression.Expression)),
            ]);
}
