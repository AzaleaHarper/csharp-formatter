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
public sealed class NullCheckToPatternRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public NullCheckToPatternRewriter(
        SemanticModel model)
    {
        ArgumentNullException.ThrowIfNull(
            model);

        _model = model;
    }

    private static IsPatternExpressionSyntax BuildNullPattern(
        BinaryExpressionSyntax binaryExpression)
    {
        var expressionSyntax
            = IsNullLiteral(
                binaryExpression
                    .Left)
                ? binaryExpression
                    .Right
                : binaryExpression
                    .Left;

        var patternSyntax = BuildPattern(
            negated: binaryExpression
                .IsKind(
                    SyntaxKind.NotEqualsExpression));

        var syntaxToken
            = Token(
                SyntaxKind.IsKeyword)
                .WithLeadingTrivia(
                    Space)
                .WithTrailingTrivia(
                    Space);

        return IsPatternExpression(
            expressionSyntax
                .WithoutTrivia(),
            syntaxToken,
            patternSyntax)
            .WithLeadingTrivia(
                binaryExpression
                .GetLeadingTrivia())
            .WithTrailingTrivia(
                binaryExpression
                .GetTrailingTrivia());
    }

    private static bool IsNullLiteral(
        ExpressionSyntax expression)
        => expression
            .IsKind(
                SyntaxKind.NullLiteralExpression);

    private static PatternSyntax BuildPattern(
        bool negated)
    {
        var constantPatternSyntax = ConstantPattern(
            LiteralExpression(
                SyntaxKind.NullLiteralExpression));

        if (!negated)
        {
            return constantPatternSyntax;
        }

        return UnaryPattern(
            Token(
                SyntaxKind.NotKeyword)
                .WithTrailingTrivia(
                    Space),
            constantPatternSyntax);
    }

    private static bool HasNullOperand(
        BinaryExpressionSyntax binaryExpression)
        => IsNullLiteral(binaryExpression.Left) || IsNullLiteral(binaryExpression.Right);

    private bool IsConvertedToExpressionTree(
        LambdaExpressionSyntax lambda)
    {
        var iTypeSymbol
            = _model
                .GetTypeInfo(
                    lambda)
                .ConvertedType;

        // Conservative: when csf's compilation can't resolve the lambda's
        // converted type (missing source-generator output, missing transitive
        // ref, etc.), assume it MIGHT be an Expression tree and skip the
        // rewrite. The cost is an unfired pattern conversion in some safe
        // delegate position; the alternative is shipping CS8122 in the
        // formatted output.
        if (iTypeSymbol is null
            || iTypeSymbol.TypeKind == TypeKind.Error)
        {
            return true;
        }

        for (
            ITypeSymbol? typeSymbol = iTypeSymbol;
            typeSymbol is not null;
            typeSymbol = typeSymbol.BaseType)
        {
            if (typeSymbol is INamedTypeSymbol
                {
                    Name: "Expression",
                    ContainingNamespace:
                    {
                        Name: "Expressions",
                        ContainingNamespace.Name: "Linq"
                    }
                })
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsEqualityComparison(
        BinaryExpressionSyntax binaryExpression)
        => binaryExpression.IsKind(SyntaxKind.EqualsExpression) || binaryExpression.IsKind(SyntaxKind.NotEqualsExpression);

    // An expression inside a lambda converted to Expression&lt;TDelegate&gt; cannot
    // contain `is` pattern-matching (CS8122). Rewriting `x != null` to
    // `x is not null` would compile in a regular delegate but break inside an
    // Expression tree — so the rewriter must skip such positions.
    private bool IsInsideExpressionTree(
        SyntaxNode node)
    {
        for (
            SyntaxNode? syntaxNode = node;
            syntaxNode is not null;
            syntaxNode = syntaxNode.Parent)
        {
            if (syntaxNode is LambdaExpressionSyntax lambdaExpressionSyntax
                && IsConvertedToExpressionTree(lambdaExpressionSyntax))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsRewritableNullComparison(
        BinaryExpressionSyntax binaryExpression)
    {
        if (!IsEqualityComparison(
            binaryExpression))
        {
            return false;
        }

        if (!HasNullOperand(
            binaryExpression))
        {
            return false;
        }

        if (IsInsideExpressionTree(binaryExpression))
        {
            return false;
        }

        return ResolvesToBuiltinOperator(
            binaryExpression);
    }

    private bool ResolvesToBuiltinOperator(
        BinaryExpressionSyntax binaryExpression)
    {
        var iSymbol
            = _model
                .GetSymbolInfo(
                    binaryExpression)
                .Symbol;

        // No symbol: reference-equality on a type with no user-defined operator —
        // the built-in comparison, which `is null` matches exactly.
        if (iSymbol is null)
        {
            return true;
        }

        return iSymbol is IMethodSymbol
        {
            MethodKind: MethodKind.BuiltinOperator
        };
    }

    public override SyntaxNode? VisitBinaryExpression(
        BinaryExpressionSyntax node)
    {
        var binaryExpressionSyntax = (BinaryExpressionSyntax)base
            .VisitBinaryExpression(
                node)!;

        if (!IsRewritableNullComparison(
            node))
        {
            return binaryExpressionSyntax;
        }

        return BuildNullPattern(
            binaryExpressionSyntax);
    }
}
