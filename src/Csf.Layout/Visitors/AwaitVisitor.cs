using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for an <c>await</c> expression.
/// </summary>
internal static class AwaitVisitor
{
    public static Doc Build(
        AwaitExpressionSyntax awaitExpression)
        => new DocConcat(
            [
                CommentVisitor
                    .TokenThen(
                        $"{awaitExpression
                            .AwaitKeyword
                            .Text} ",
                        awaitExpression
                            .AwaitKeyword,
                        ExpressionVisitor
                            .Build(
                                awaitExpression
                                    .Expression)),
            ]);
}
