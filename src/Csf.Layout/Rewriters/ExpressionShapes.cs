using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Expression shapes several rules recognise the same way: predicates on syntax alone, with
/// no model, that name the shape rather than spell its pattern at each site.
/// </summary>
internal static class ExpressionShapes
{
    /// <summary>
    /// A <c>nameof(x)</c>, which parses as an invocation but is a compile-time constant string.
    /// Its callee is the contextual <c>nameof</c> keyword surfaced as an identifier, never a
    /// bound method, so a real call is told from it here.
    /// </summary>
    public static bool IsNameOf(
        InvocationExpressionSyntax invocation)
        => invocation
            .Expression is IdentifierNameSyntax
        {
            Identifier.ValueText: "nameof"
        };

    /// <summary>
    /// A prefix operator that only transforms its operand's value: <c>!</c>, unary <c>-</c>/<c>+</c>
    /// and bitwise <c>~</c>. <c>++</c>/<c>--</c> are not in the set (they write the operand), nor is
    /// <c>&amp;</c>/<c>*</c> (address and dereference) or <c>^</c> (an index from the end).
    /// </summary>
    public static bool IsPureUnaryOperator(
        SyntaxKind kind)
        => kind is SyntaxKind.LogicalNotExpression
            or SyntaxKind.UnaryMinusExpression
            or SyntaxKind.UnaryPlusExpression
            or SyntaxKind.BitwiseNotExpression;
}
