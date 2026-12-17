using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a range expression; <c>..</c> renders without surrounding spaces.
/// </summary>
internal static class RangeExpressionVisitor
{
    public static Doc Build(
        RangeExpressionSyntax rangeExpression)
        => new DocConcat(
            [
                Operand(
                    rangeExpression
                        .LeftOperand),
                new DocText(
                    rangeExpression
                        .OperatorToken
                        .Text),
                Operand(
                    rangeExpression
                        .RightOperand),
            ]);

    private static Doc Operand(
        ExpressionSyntax? operand)
        => operand is null
            ? DocEmpty.Instance
            : ExpressionVisitor
                .Build(
                    operand);
}
