using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Rewrites <c>x == null</c> to <c>x is null</c> and <c>x != null</c> to
/// <c>x is not null</c> (spec § 4.12). A constant <c>null</c> pattern is the
/// canonical, allocation-free null test and reads better than an equality check.
/// </summary>
/// <remarks>
/// <para>
/// CORRECTNESS GUARD: the rewrite is sound only when <c>==</c>/<c>!=</c> resolves
/// to the built-in reference-equality operator. If the operand's type declares a
/// user-defined <c>operator ==</c>, then <c>x == null</c> <em>calls that operator</em>
/// and the <c>is null</c> pattern — which always tests reference identity — is not
/// equivalent. This rewriter therefore consults the <see cref="SemanticModel"/>:
/// it proceeds only when the resolved symbol is a
/// <see cref="MethodKind.BuiltinOperator"/> (or unresolved — the BCL reference
/// types resolve to no symbol when no user operator applies).
/// </para>
/// <para>
/// Either operand may be the <c>null</c> literal: both <c>x == null</c> and
/// <c>null == x</c> are rewritten, the non-null operand becoming the pattern's
/// input expression.
/// </para>
/// </remarks>
public sealed class NullCheckToPatternRewriter : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public NullCheckToPatternRewriter(SemanticModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        _model = model;
    }

    public override SyntaxNode? VisitBinaryExpression(BinaryExpressionSyntax node)
    {
        BinaryExpressionSyntax binaryExpression = (BinaryExpressionSyntax)base.VisitBinaryExpression(node)!;

        if (!IsRewritableNullComparison(node))
        {
            return binaryExpression;
        }

        return BuildNullPattern(binaryExpression);
    }

    private bool IsRewritableNullComparison(BinaryExpressionSyntax binaryExpression)
    {
        if (!IsEqualityComparison(binaryExpression))
        {
            return false;
        }

        if (!HasNullOperand(binaryExpression))
        {
            return false;
        }

        return ResolvesToBuiltinOperator(binaryExpression);
    }

    private static bool IsEqualityComparison(BinaryExpressionSyntax binaryExpression) =>
        binaryExpression.IsKind(SyntaxKind.EqualsExpression) ||
        binaryExpression.IsKind(SyntaxKind.NotEqualsExpression);

    private static bool HasNullOperand(BinaryExpressionSyntax binaryExpression) =>
        IsNullLiteral(binaryExpression.Left) || IsNullLiteral(binaryExpression.Right);

    private static bool IsNullLiteral(ExpressionSyntax expression) =>
        expression.IsKind(SyntaxKind.NullLiteralExpression);

    private bool ResolvesToBuiltinOperator(BinaryExpressionSyntax binaryExpression)
    {
        ISymbol? symbol = _model.GetSymbolInfo(binaryExpression).Symbol;

        // No symbol: reference-equality on a type with no user-defined operator —
        // the built-in comparison, which `is null` matches exactly.
        if (symbol is null)
        {
            return true;
        }

        return symbol is IMethodSymbol { MethodKind: MethodKind.BuiltinOperator };
    }

    private static IsPatternExpressionSyntax BuildNullPattern(BinaryExpressionSyntax binaryExpression)
    {
        ExpressionSyntax operand = IsNullLiteral(binaryExpression.Left)
            ? binaryExpression.Right
            : binaryExpression.Left;

        PatternSyntax pattern = BuildPattern(negated: binaryExpression.IsKind(SyntaxKind.NotEqualsExpression));

        SyntaxToken isKeyword = Token(SyntaxKind.IsKeyword)
            .WithLeadingTrivia(Space)
            .WithTrailingTrivia(Space);

        return IsPatternExpression(operand.WithoutTrivia(), isKeyword, pattern)
            .WithLeadingTrivia(binaryExpression.GetLeadingTrivia())
            .WithTrailingTrivia(binaryExpression.GetTrailingTrivia());
    }

    private static PatternSyntax BuildPattern(bool negated)
    {
        ConstantPatternSyntax nullPattern = ConstantPattern(
            LiteralExpression(SyntaxKind.NullLiteralExpression));

        if (!negated)
        {
            return nullPattern;
        }

        return UnaryPattern(
            Token(SyntaxKind.NotKeyword).WithTrailingTrivia(Space),
            nullPattern);
    }
}
