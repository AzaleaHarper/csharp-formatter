using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for an <c>await</c> expression: <c>await expr</c>. Spec § 4.9 —
/// single space between the keyword and operand.
/// </summary>
/// <remarks>Plan 2 / Task 19. Recurses into the operand via <see cref="ExpressionVisitor"/>.</remarks>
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
                        awaitExpression.AwaitKeyword,
                        ExpressionVisitor
                            .Build(
                                awaitExpression.Expression)),
            ]);
}
