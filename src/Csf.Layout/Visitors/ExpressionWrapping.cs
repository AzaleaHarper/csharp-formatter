using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Whether a binary chain breaks, one operand per line (spec § 3, § 9): a <c>&amp;&amp;</c>,
/// <c>||</c> or <c>??</c> chain from one operator, any other from two, and a chain holding a
/// comment its one-line form cannot carry. The same answer in every position, so the
/// visitors never disagree about one chain.
/// </summary>
internal static class ExpressionWrapping
{
    public static bool Breaks(
        BinaryExpressionSyntax binary)
        => IsAlwaysChoppedOperator(
            binary
                .Kind())
            || CountBinaryOperators(binary) >= 2
            || AnyOperandCarriesSameLineTrailingComment(
                binary)
            || BinaryExpressionVisitor
                .HasCommentBeforeAnOperator(
                    binary);

    // `&&`, `||` and `??` chains chop from one operator (spec § 3); every other binary keeps
    // the two-operator rule.
    private static bool IsAlwaysChoppedOperator(
        SyntaxKind syntaxKind)
        => syntaxKind is SyntaxKind.LogicalAndExpression
            or SyntaxKind.LogicalOrExpression
            or SyntaxKind.CoalesceExpression;

    // The one-line form cannot carry a `//` comment after an operand (it would swallow the
    // rest of the chain), so such a chain takes the broken form, whose per-operand splice
    // preserves it.
    private static bool AnyOperandCarriesSameLineTrailingComment(
        BinaryExpressionSyntax binary)
    {
        var syntaxKind
            = binary
                .Kind();

        ExpressionSyntax expression
            = binary;

        while (expression is BinaryExpressionSyntax inner
            && inner
                .IsKind(
                    syntaxKind))
        {
            if (CommentVisitor
                .HasSameLineTrailingComment(
                    inner
                        .Right
                        .GetLastToken()))
            {
                return true;
            }

            expression
                = inner
                    .Left;
        }

        return CommentVisitor
            .HasSameLineTrailingComment(
                expression
                    .GetLastToken());
    }

    /// <summary>
    /// Returns true for the one lambda body the chop-always rule leaves on its line
    /// (spec § 3): exactly one binary operator whose operands are each at most one
    /// member deep (<c>x =&gt; x.A &amp;&amp; x.B</c>).
    /// </summary>
    public static bool IsSmallLambdaBinary(
        BinaryExpressionSyntax binary)
        => CountBinaryOperators(binary) == 1
            && IsShallowOperand(
                binary
                    .Left)
            && IsShallowOperand(
                binary
                    .Right);

    private static int CountBinaryOperators(
        ExpressionSyntax expression)
    {
        if (expression is not BinaryExpressionSyntax binary)
        {
            return 0;
        }

        return 1
            + CountBinaryOperators(
                binary
                    .Left)
            + CountBinaryOperators(
                binary
                    .Right);
    }

    private static bool IsShallowOperand(
        ExpressionSyntax expression)
        => expression switch
        {
            IdentifierNameSyntax
                or LiteralExpressionSyntax
                or DefaultExpressionSyntax => true,
            MemberAccessExpressionSyntax
            {
                Expression: IdentifierNameSyntax
                    or ThisExpressionSyntax
            } => true,
            _ => false,
        };
}
