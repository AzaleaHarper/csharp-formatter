using System;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Removes a cast that performs no conversion — <c>(T)x</c> where <c>x</c> is already
/// exactly <c>T</c> (an identity conversion), e.g. <c>(int)anInt</c> (spec § 4.12).
/// </summary>
/// <remarks>
/// CORRECTNESS GUARD: a cast that actually converts is load-bearing and KEPT — numeric
/// widening (<c>(long)anInt</c>), boxing (<c>(object)aStruct</c>), a reference up/down
/// cast, a nullable-annotation change (<c>(string)aNullableString</c> suppresses null),
/// or anything involving <c>dynamic</c>. Only an <em>identity</em> cast — the operand's
/// type equals the cast type <em>including its nullable annotation</em> — is removed;
/// such a cast cannot change overload resolution, boxing, or value, because the
/// expression's type is unchanged. The rewriter is conservative: a null / error /
/// dynamic / pointer type keeps its cast. So does a <em>target-typed</em> operand whose
/// type comes only from the cast — a lambda or collection expression (intrinsic
/// <see cref="ITypeSymbol"/> <c>null</c>, caught by the null-operand guard), or a
/// <c>default</c> literal / implicit <c>new()</c> (whose <c>.Type</c> Roslyn reports AS
/// the cast type, caught by <see cref="IsTargetTypedOperand"/>). The round-trip check
/// and corpus build gate guard the rest.
/// </remarks>
public sealed class RedundantCastRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public RedundantCastRewriter(
        SemanticModel model)
    {
        ArgumentNullException.ThrowIfNull(
            model);

        _model
            = model;
    }

    private bool IsIdentityCast(
        CastExpressionSyntax node)
    {
        if (IsTargetTypedOperand(node.Expression))
        {
            return false;
        }

        var castType
            = _model
                .GetTypeInfo(
                    node)
                .Type;

        var operandType
            = _model
                .GetTypeInfo(
                    node
                        .Expression)
                .Type;

        if (castType is null
            || operandType is null)
        {
            return false;
        }

        if (IsUnprovable(castType)
            || IsUnprovable(operandType))
        {
            return false;
        }

        return SymbolEqualityComparer
            .IncludeNullability
            .Equals(
                operandType,
                castType);
    }

    // A target-typed operand has no type of its own — the cast supplies it, and for a
    // `default` literal or an implicit `new()` Roslyn reports GetTypeInfo(...).Type AS
    // that cast type. An identity comparison would therefore wrongly classify
    // `(T)default` / `(T)new()` as a no-op cast; removing the cast strands the operand
    // with no target type (CS8716 / CS8754). Such a cast is load-bearing — keep it.
    // (A null literal, lambda, or collection expression is also target-typed, but Roslyn
    // reports its `.Type` as null, so the null-operand guard in IsIdentityCast already
    // keeps those casts.)
    private static bool IsTargetTypedOperand(
        ExpressionSyntax expression)
    {
        var expressionSyntax
            = expression;

        while (expressionSyntax is ParenthesizedExpressionSyntax parenthesizedExpression)
        {
            expressionSyntax
                = parenthesizedExpression
                    .Expression;
        }

        return expressionSyntax
            .IsKind(
                SyntaxKind.DefaultLiteralExpression)
            || expressionSyntax is ImplicitObjectCreationExpressionSyntax;
    }

    // Types where an identity comparison can't establish a no-op cast: an error type
    // (unresolved — the incomplete-model trap), dynamic (the cast pins static typing),
    // or a pointer (unsafe-context semantics).
    private static bool IsUnprovable(
        ITypeSymbol type)
        => type.TypeKind is TypeKind.Error or TypeKind.Dynamic or TypeKind.Pointer;

    public override SyntaxNode? VisitCastExpression(
        CastExpressionSyntax node)
    {
        var castExpressionSyntax
            = (CastExpressionSyntax)base
                .VisitCastExpression(
                    node)!;

        // IsIdentityCast reads `node` (the ORIGINAL), because the SemanticModel is bound
        // to the pre-pass tree; the rewritten copy is detached. The unwrap returns the
        // (possibly inner-stripped) visited expression, carrying the cast's outer trivia.
        if (!IsIdentityCast(
            node))
        {
            return castExpressionSyntax;
        }

        return castExpressionSyntax
            .Expression
            .WithLeadingTrivia(
                castExpressionSyntax
                    .GetLeadingTrivia())
            .WithTrailingTrivia(
                castExpressionSyntax
                    .GetTrailingTrivia());
    }
}
