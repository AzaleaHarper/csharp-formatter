using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Removes a cast that performs no conversion — <c>(T)x</c> where <c>x</c> is already
/// exactly <c>T</c> (an identity conversion), e.g. <c>(int)anInt</c> (spec § 4.12).
/// </summary>
/// <remarks>
/// <para>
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
/// </para>
/// <para>
/// MULTI-TFM SAFETY (spec § 6). Cast-identity includes nullable annotation, and a
/// referenced BCL annotation can differ across a multi-targeting project's TFMs — a cast
/// that is identity under <c>net9.0</c> (where the operand and the cast type carry the
/// same annotation) can be narrowing or a nullability change under <c>netstandard2.0</c>
/// (where the facade annotates differently). Removing it there is a net-new build break.
/// The rewriter therefore folds the identity check over EVERY one of the file's per-TFM
/// models (<see cref="_models"/>, element 0 the primary bound model): a cast is removed
/// only when it is an identity cast under ALL of them. A single-TFM project, the
/// no-workspace single-file path, or any single-model caller passes a 1-element list, so
/// the fold is byte-identical to the prior single-model behaviour. An earlier semantic pass
/// may re-parent <c>node</c> into a new tree, and only element 0 is rebound by the pipeline,
/// so each extra model is first rebound onto <c>node</c>'s CURRENT tree (see
/// <see cref="SemanticModelRebind"/>) before it is queried — mirroring the per-query rebind
/// <see cref="RedundantNullForgivingRewriter"/> already performs.
/// </para>
/// <para>
/// HOST-FALLBACK FLOOR (spec § 6), scoped to the REFERENCE-type path only. When the
/// project has any TFM csf compiled against APPROXIMATE host-fallback references (net11's
/// annotated TPA standing in for a <c>netstandard*</c>/<c>net4x</c> facade —
/// <see cref="_isReferencesAreApproximate"/>), the per-TFM models carry net11's nullable
/// annotations rather than the unmodelable TFM's real ones. Because reference-type
/// cast-identity hinges on that annotation (<c>(string)s</c> vs <c>(string?)s</c>), csf
/// cannot PROVE a reference-type cast is identity under the unmodelable TFM, so it KEEPS
/// every reference-type cast under the floor (a kept-but-redundant cast is a safe
/// false-negative; a wrongly-stripped narrowing/nullability cast is a net-new build break).
/// The floor is NULLABLE-SENSITIVE: a VALUE-type identity cast (<c>(int)anInt</c>) carries
/// no reference nullability, so it still folds under the floor — exactly the scoping
/// <see cref="RedundantNullForgivingRewriter"/> applies to its value→value fast path. A
/// single-TFM <c>net{N}</c> project / single-file mode passes <c>false</c> here → no floor.
/// </para>
/// </remarks>
public sealed class RedundantCastRewriter
    : CSharpSyntaxRewriter
{
    // The conservative host-fallback FLOOR (spec § 6), scoped to REFERENCE-type casts. True when
    // the file's project has ANY TFM csf compiled against APPROXIMATE host-fallback references
    // (net11's annotated TPA standing in for a netstandard*/net4x facade —
    // ProjectCompilation.ReferencesAreApproximate). The per-TFM models then carry net11's nullable
    // annotations — a lie — so csf CANNOT prove a REFERENCE-type cast is an identity conversion
    // under the unmodelable TFM (reference-type identity includes the nullable annotation). The
    // rewriter therefore keeps every reference-type cast under the floor (POSITIVE-PROOF floor: a
    // kept-but-redundant cast is a safe false-negative; a wrongly-stripped narrowing/nullability
    // cast is a net-new build break). A VALUE-type identity cast is nullable-insensitive and still
    // folds — the gate lives on the reference-type path only (IsRemovableIdentityCast), not at the
    // visit head. False for an all-net{N} project / single-file mode → byte-identical fold.
    private readonly bool _isReferencesAreApproximate;

    private readonly SemanticModel _model;

    // Element 0 is the primary (bound) model — the same model every single-model path uses; the
    // remaining elements are the file's model in the project's OTHER TFM compilations (multi-TFM
    // safety, spec § 6). A cast is removable only if it is an identity cast under EVERY model in
    // this list; a single-TFM project (or the no-workspace / BCL-fallback path) has exactly one
    // element, so the fold is byte-identical to today.
    private readonly IReadOnlyList<SemanticModel> _models;

    /// <summary>
    /// Single-model construction — the file is compiled under exactly one TFM (or csf runs in
    /// single-file / BCL-fallback mode). Equivalent to the multi-model ctor with a 1-element list
    /// and accurate (non-approximate) references.
    /// </summary>
    public RedundantCastRewriter(
        SemanticModel model)
        : this(
            [
                model
            ]) { }

    /// <summary>
    /// Multi-TFM construction (spec § 6): <paramref name="models"/> element 0 is the primary bound
    /// model; the remaining elements are this file's model in the project's other TFM compilations.
    /// A cast is removed only when it is an identity cast under <em>every</em> model — so a cast
    /// identity under the newest TFM but narrowing / nullability-changing under an older one (a
    /// referenced BCL annotation differs per TFM) is KEPT. <paramref name="referencesAreApproximate"/>
    /// is the conservative FLOOR: when the project has any host-fallback TFM (csf cannot accurately
    /// model its nullable annotations), the rewriter keeps every <em>reference-type</em> cast (a
    /// value-type identity cast is nullable-insensitive and still folds). Defaults to <c>false</c>
    /// (accurate references) so every existing caller and the single-model path stay byte-identical.
    /// </summary>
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

        // IsRemovableIdentityCast reads `node` (the ORIGINAL), because each SemanticModel is bound
        // to the pre-pass tree; the rewritten copy is detached. The unwrap returns the
        // (possibly inner-stripped) visited expression, carrying the cast's outer trivia.
        if (!IsRemovableIdentityCast(
            node))
        {
            return castExpressionSyntax;
        }

        return castExpressionSyntax
            .Expression
            .WithLeadingTrivia(
                castExpressionSyntax.GetLeadingTrivia())
            .WithTrailingTrivia(
                castExpressionSyntax.GetTrailingTrivia());
    }

    // Removable iff the cast is an identity conversion under EVERY TFM model (so one TFM where the
    // cast narrows or changes nullability vetoes it — the multi-TFM safety fold, spec § 6) AND it
    // survives the host-fallback FLOOR: a reference-type cast cannot be proven identity under an
    // approximate-references TFM, so it is KEPT there. A value-type identity cast is
    // nullable-insensitive and folds even under the floor.
    private bool IsRemovableIdentityCast(
        CastExpressionSyntax node)
    {
        if (!_models
            .All(model => IsIdentityCastUnder(model, node)))
        {
            return false;
        }

        // Host-fallback FLOOR (spec § 6), scoped to the REFERENCE-type path ONLY: the project has a
        // TFM csf modelled against APPROXIMATE references (net11's annotated TPA, not the TFM's real
        // facade), so a reference-type identity cannot be PROVEN under the unmodelable TFM — keep
        // the cast. A value-type identity cast never trips this (it carries no reference
        // nullability), so it still folds under the floor.
        if (_isReferencesAreApproximate
            && IsReferenceTypeCast(node))
        {
            return false;
        }

        return true;
    }

    // Whether the cast is an identity conversion under ONE TFM model: the cast type equals the
    // operand type INCLUDING the nullable annotation, with no target-typed / null / error /
    // dynamic / pointer operand. For element 0 this is exactly the prior single-model
    // IsIdentityCast.
    //
    // MULTI-TFM REBIND (spec § 6). `node` belongs to the CURRENT tree, which an earlier semantic
    // pass (concat_to_interpolation, invert_if, …) may have re-parented away from the tree this
    // model was bound to at parse time. Only element 0 is rebound by the pipeline; the extra TFM
    // models still point at the ORIGINAL tree, so querying them on `node` directly throws
    // ArgumentException "Syntax node is not within syntax tree" (→ the file silently Errors). Rebind
    // the model onto the node's tree first (a no-op for element 0). See SemanticModelRebind.
    //
    // A TFM whose compilation reads at another C# version binds the file's text parsed again at
    // that version, and is asked about the cast's counterpart there: from C# 14 `(int)field` in an
    // accessor casts the backing field, while a C# 13 build casts the class's member named field.
    // With no counterpart nothing is proven under that TFM, and the cast stays.
    private static bool IsIdentityCastUnder(
        SemanticModel model,
        CastExpressionSyntax node)
    {
        if (IsTargetTypedOperand(node.Expression))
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
                    castExpression.Expression)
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
    // reports its `.Type` as null, so the null-operand guard in IsIdentityCastUnder already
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
        => type
            .TypeKind is TypeKind.Error
                or TypeKind.Dynamic
                or TypeKind.Pointer;

    // The cast's type under the PRIMARY (bound) model is a reference type. Cast-identity for a
    // reference type hinges on the nullable annotation — which the host-fallback floor cannot
    // model under the unmodelable TFM — so a reference-type cast is gated by the floor, while a
    // VALUE-type identity cast carries no reference nullability and folds regardless. Reached only
    // after IsIdentityCastUnder(element 0) has proven a real type for the cast, so a null/error
    // type does not arrive here.
    private bool IsReferenceTypeCast(
        CastExpressionSyntax node)
        => _model.GetTypeInfo(node).Type is { IsReferenceType: true };
}
