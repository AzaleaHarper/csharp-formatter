using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Removes a cast that performs no conversion: <c>(T)x</c> where <c>x</c> is already exactly
/// <c>T</c>, nullable annotation included (spec § 12).
/// </summary>
/// <remarks>
/// <para>
/// Only an identity cast is removed, because a cast that converts (numeric widening, boxing, a
/// reference up- or down-cast, a nullable-annotation change, anything <c>dynamic</c>) is
/// load-bearing. A null, error, dynamic or pointer type keeps its cast, as does a target-typed
/// operand whose type comes only from the cast.
/// </para>
/// <para>
/// A referenced BCL annotation can differ between a multi-targeting project's frameworks, so a
/// cast that is identity under one can narrow or change nullability under another; the identity
/// check is therefore folded over every per-framework model of the file and the cast goes only
/// when all agree. When any framework was compiled against approximate host-fallback references
/// (<see cref="_isReferencesAreApproximate"/>) the models carry the host's nullable annotations
/// rather than that framework's real ones, so a reference-type identity cannot be proven and every
/// reference-type cast is kept; a value-type identity cast carries no reference nullability and
/// still folds.
/// </para>
/// </remarks>
public sealed class RedundantCastRewriter
    : CSharpSyntaxRewriter
{
    private readonly bool _isReferencesAreApproximate;

    private readonly SemanticModel _model;

    // Element 0 is the primary bound model; the rest are the file's models in the project's other
    // framework compilations.
    private readonly IReadOnlyList<SemanticModel> _models;

    public RedundantCastRewriter(
        SemanticModel model)
        : this(
            [
                model
            ]) { }

    /// <param name="models">
    /// Element 0 is the primary bound model; the rest are this file's models in the project's
    /// other framework compilations.
    /// </param>
    /// <param name="referencesAreApproximate">
    /// True when any framework was compiled against host-fallback references, so no reference-type
    /// cast can be proven an identity.
    /// </param>
    public RedundantCastRewriter(
        IReadOnlyList<SemanticModel> models,
        bool referencesAreApproximate = false)
    {
        ArgumentNullException
            .ThrowIfNull(
                models);

        if (models.Count == 0)
        {
            throw new ArgumentException(
                """At least one semantic model is required (element 0 is the primary bound model).""",
                nameof(models));
        }

        _models
            = models;

        _model
            = models[0];

        _isReferencesAreApproximate
            = referencesAreApproximate;
    }

    public override SyntaxNode? VisitCastExpression(
        CastExpressionSyntax node)
    {
        var castExpressionSyntax
            = (CastExpressionSyntax)base
                .VisitCastExpression(
                    node)!;

        // Binding reads the original node: each model is bound to the pre-pass tree.
        if (!IsRemovableIdentityCast(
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

    private bool IsRemovableIdentityCast(
        CastExpressionSyntax node)
    {
        if (!_models
            .All(
                model => IsIdentityCastUnder(
                    model,
                    node)))
        {
            return false;
        }

        if (_isReferencesAreApproximate
            && IsReferenceTypeCast(
                node))
        {
            return false;
        }

        return true;
    }

    // Only element 0 is rebound by the pipeline; the other models still point at the tree an
    // earlier pass may have re-parented `node` away from, and querying them on it throws, so each
    // is rebound onto the node's current tree first. A framework that reads at another C# version
    // is asked about the cast's counterpart in its own parse (from C# 14 `(int)field` in an
    // accessor casts the backing field); with no counterpart nothing is proven and the cast stays.
    private static bool IsIdentityCastUnder(
        SemanticModel model,
        CastExpressionSyntax node)
    {
        if (IsTargetTypedOperand(
            node
                .Expression))
        {
            return false;
        }

        if (!SemanticModelRebind
            .TryOntoNodeTree(
                out var semanticModel,
                out var castExpression,
                model,
                node))
        {
            return false;
        }

        var castType
            = semanticModel
                .GetTypeInfo(
                    castExpression)
                .Type;

        var operandType
            = semanticModel
                .GetTypeInfo(
                    castExpression
                        .Expression)
                .Type;

        if (castType is null
            || operandType is null)
        {
            return false;
        }

        if (IsUnprovable(
            castType)
            || IsUnprovable(
                operandType))
        {
            return false;
        }

        return SymbolEqualityComparer
            .IncludeNullability
            .Equals(
                operandType,
                castType);
    }

    // Roslyn reports the type of a `default` literal or implicit `new()` as the cast type itself,
    // so an identity comparison would call `(T)default` a no-op and removing the cast would strand
    // the operand (CS8716, CS8754). A null literal, lambda or collection expression is target-typed
    // too, but its type comes back null and the null guard already keeps it.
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

    // An error type is unresolved, a cast to dynamic pins static typing and a pointer cast has
    // unsafe-context semantics: none can be shown a no-op by comparing types.
    private static bool IsUnprovable(
        ITypeSymbol type)
        => type
            .TypeKind is TypeKind.Error
                or TypeKind.Dynamic
                or TypeKind.Pointer;

    private bool IsReferenceTypeCast(
        CastExpressionSyntax node)
        => _model
            .GetTypeInfo(
                node)
            .Type is
        {
            IsReferenceType: true
        };
}
