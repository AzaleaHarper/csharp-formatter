using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a range expression: <c>a..b</c>, <c>a..</c>, <c>..b</c>, or <c>..</c>.
/// Spec § 4.9 — the <c>..</c> token renders tight (no surrounding spaces), matching the
/// idiomatic BCL form (e.g. <c>s[1..^1]</c>). Either operand may be omitted.
/// </summary>
/// <remarks>Plan 2 / Task 19. Recurses into present operands via <see cref="ExpressionVisitor"/>;
/// absent operands contribute nothing.</remarks>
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
            : ExpressionVisitor.Build(
                operand);
}
