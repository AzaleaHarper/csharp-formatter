using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Drops the trailing null-forgiving <c>!</c> from a
/// <see cref="PostfixUnaryExpressionSyntax"/> of kind
/// <see cref="SyntaxKind.SuppressNullableWarningExpression"/> (<c>x!</c>) when the <c>!</c> is
/// <em>provably</em> doing nothing — the operand is already non-null in the context it is
/// used, so the <c>!</c> suppresses a nullable warning that can never fire. The <c>!</c> token
/// only parses under C# 8+, so no explicit language-version gate is needed (see SELF-GATING).
/// </summary>
/// <remarks>
/// <para>
/// WORST CASE IS A WARNING, NEVER AN ERROR. Removing a <c>!</c> can at most re-introduce the
/// nullable warning the <c>!</c> was suppressing (<c>CS8600</c>/<c>CS8602</c>/<c>CS8604</c>/…);
/// it can never change the program's meaning or break compilation. The fold is therefore
/// corpus-gated on net-new <em>warnings</em> (see <c>scripts/corpus-build-check.sh</c>), in
/// addition to the net-new-errors gate every rule shares.
/// </para>
/// <para>
/// PROVABLY NON-NULL — the two cases the fold accepts:
/// <list type="bullet">
///   <item>a non-nullable VALUE type (<c>int</c>, <c>DateTime</c>, an enum, any
///     non-<see cref="Nullable{T}"/> struct) whose value is CONVERTED to a value type at the
///     use site: such a value can never be null and a value→value conversion carries no
///     reference nullability, so the <c>!</c> is meaningless there regardless of the nullable
///     context — this case folds with no further analysis. A value type that converts to a
///     REFERENCE type at the use site (e.g. <c>StringValues</c>→<c>string?</c> feeding a
///     non-null <c>string</c> parameter) is NOT folded here: its <c>!</c> can be load-bearing
///     on that conversion, so it is decided by the strip-diff like any reference type;</item>
///   <item>a reference type for which REMOVING the <c>!</c> introduces no new nullable warning
///     anywhere — proven by stripping that one <c>!</c>, re-binding a model, and diffing the
///     nullable diagnostics against the original tree's baseline (see
///     <see cref="RemovingSuppressionAddsNoNullableWarning"/>). This is the ONLY reliable
///     reference-type signal: <see cref="SemanticModel.GetTypeInfo"/> on the operand of a
///     <c>!</c> always reports it as <see cref="NullableFlowState.NotNull"/> — Roslyn flows
///     the suppression into the operand's reported type — so neither flow state nor the
///     converted nullability can distinguish a redundant <c>!</c> from a load-bearing one.</item>
/// </list>
/// On ANY doubt the <c>!</c> is KEPT: a null type symbol, an <see cref="TypeKind.Error"/> or
/// <see cref="TypeKind.Dynamic"/> operand (positive proof of non-nullness is impossible there),
/// or a strip that DOES produce a net-new nullable warning. This is POSITIVE proof only —
/// csf's per-file compilation can be incomplete, so absence of evidence is never treated as
/// proof; only a clean strip-diff folds a reference-type <c>!</c>.
/// </para>
/// <para>
/// SELF-GATING — no nullable-enabled gate is wired in
/// <see cref="SemanticRewriterPipeline.Build"/>; the per-operand check is its own gate. Under
/// a nullable-DISABLED compilation the compiler emits no nullable warnings at all, so the
/// strip-diff alone would find nothing to fold against and would remove every reference-type
/// <c>!</c> — and worse, a sibling nullable-ENABLED target of the same multi-targeted file
/// could then warn. The reference-type branch therefore additionally requires the operand's
/// reported <see cref="NullableAnnotation"/> to be non-oblivious (not
/// <see cref="NullableAnnotation.None"/>): a nullable-disabled compilation reports reference
/// types as <see cref="NullableAnnotation.None"/>, so the branch never fires there and only
/// the always-safe value→value case folds. Under a nullable-aware compilation the annotation is
/// <see cref="NullableAnnotation.NotAnnotated"/>/<see cref="NullableAnnotation.Annotated"/> and
/// the strip-diff decides. Either way the output is sound, so the rewriter is constructed
/// unconditionally.
/// </para>
/// <para>
/// ORIGINAL-vs-VISITED — the model is queried on the ORIGINAL <c>node</c> / <c>node.Operand</c>
/// (the visited copy is detached from the <see cref="SemanticModel"/>), but the SURVIVING node
/// returned is <c>visited.Operand</c> so any inner rewrite of the operand by an earlier pass
/// survives. A postfix expression has exactly one operand, so <c>visited.Operand</c>
/// corresponds 1:1 to <c>node.Operand</c>. The original <c>x!</c> node's outer trivia is
/// carried onto the surviving operand via <c>WithTriviaFrom</c>.
/// </para>
/// </remarks>
public sealed class RedundantNullForgivingRewriter
    : CSharpSyntaxRewriter
{
    // The original file's strip-diff BASELINE per model: its nullable (CS86xx) warning
    // fingerprints PLUS whether the file binds with any error-severity diagnostic (the #283
    // ERROR VETO — see StripAddsNoNullableWarningUnder). Both come from the SAME
    // GetDiagnostics call, so the veto costs no extra bind. The baseline is identical for
    // every `!` in the file under a given model (same unstripped tree, same model), so bind it
    // ONCE per model and reuse it across all `!`s instead of re-binding the whole file per `!`
    // (the strip-diff was O(reference-type-`!` count) full-file binds; this makes the baseline
    // O(1)). The rewriter is constructed per file and visited on one thread, so a plain
    // dictionary needs no synchronisation. Byte-identical for an error-free file: the cached
    // warning set is the same value the per-`!` path computed.
    private readonly Dictionary<SemanticModel, FileBaseline> _baselineByModel
        = new();

    // The conservative host-fallback FLOOR (spec § 6). True when the file's project has ANY TFM csf
    // compiled against APPROXIMATE host-fallback references (net9's annotated TPA standing in for a
    // netstandard*/net4x facade — ProjectCompilation.ReferencesAreApproximate). The per-TFM models
    // then carry net9's nullable annotations — a lie — so csf CANNOT prove a REFERENCE-type `!` is
    // redundant under the unmodelable TFM. The rewriter therefore keeps every reference-type `!`
    // (POSITIVE-PROOF floor: a kept-but-redundant `!` is a safe false-negative; a wrongly-stripped
    // load-bearing `!` is a net-new build break — the MoreLINQ CS8604 under netstandard2.0). The
    // floor is NULLABLE-SENSITIVE: a value→value `!` carries no reference nullability (CS86xx tracks
    // reference nullability only), so it still strips under the floor — the gate lives inside the
    // reference-type strip-diff (RemovingSuppressionAddsNoNullableWarning), not at the visit head.
    // False for an all-net{N} project / single-file mode → byte-identical to the accurate-refs fold.
    private readonly bool _isReferencesAreApproximate;

    private readonly SemanticModel _model;

    // Element 0 is the primary (bound) model — the same model every single-model path uses;
    // the remaining elements are the file's model in the project's OTHER TFM compilations
    // (multi-TFM safety, spec § 6). A `!` is removable only if its strip introduces no net-new
    // nullable warning under EVERY model in this list; a single-TFM project (or the no-workspace
    // / BCL-fallback path) has exactly one element, so the fold is byte-identical to today.
    private readonly IReadOnlyList<SemanticModel> _models;

    /// <summary>
    /// Single-model construction — the file is compiled under exactly one TFM (or csf runs in
    /// single-file / BCL-fallback mode). Equivalent to the multi-model ctor with a 1-element list
    /// and accurate (non-approximate) references.
    /// </summary>
    public RedundantNullForgivingRewriter(
        SemanticModel model)
        : this(
            [
                model
            ]) { }

    /// <summary>
    /// Multi-TFM construction (spec § 6): <paramref name="models"/> element 0 is the primary
    /// bound model (every existing self-gate is decided against it); the remaining elements are
    /// this file's model in the project's other TFM compilations. A reference-type <c>!</c> is
    /// stripped only when doing so adds no net-new CS86xx nullable warning under <em>every</em>
    /// model — so a <c>!</c> redundant under the newest TFM but load-bearing under an older one
    /// (the MoreLINQ case: a BCL annotation differs across TFMs) is KEPT.
    /// <paramref name="referencesAreApproximate"/> is the conservative FLOOR: when the project has
    /// any host-fallback TFM (csf cannot accurately model its nullable annotations), the rewriter
    /// keeps every <em>reference-type</em> <c>!</c> (a value→value <c>!</c> is nullable-insensitive
    /// and still strips). Defaults to <c>false</c> (accurate references) so every existing caller
    /// and the single-model path stay byte-identical.
    /// </summary>
    public RedundantNullForgivingRewriter(
        IReadOnlyList<SemanticModel> models,
        bool referencesAreApproximate = false)
    {
        ArgumentNullException.ThrowIfNull(
            models);

        if (models.Count == 0)
        {
            throw new ArgumentException(
                """At least one semantic model is required (element 0 is the primary bound model).""",
                nameof(
                    models));
        }

        _models
            = models;

        _model
            = models[0];

        _isReferencesAreApproximate
            = referencesAreApproximate;
    }

    // The original (unstripped) file's baseline under one model — nullable-warning fingerprints
    // plus the error-veto flag — bound once and reused for every `!` the strip-diff evaluates in
    // this file (see <see cref="_baselineByModel"/>).
    private FileBaseline BaselineOf(
        SyntaxTree boundTree,
        SemanticModel model)
    {
        if (_baselineByModel.TryGetValue(model, out var cached))
        {
            return cached;
        }

        var diagnostics
            = BindingOf(
                model,
                boundTree)
                .GetDiagnostics();

        FileBaseline fileBaseline
            = new(
                HasErrors: diagnostics
                    .Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error),
                NullableWarnings: diagnostics
                    .Where(
                        IsNullableWarning)
                    .Select(
                        NullableWarningFingerprint)
                    .ToHashSet());

        _baselineByModel[model]
            = fileBaseline;

        return fileBaseline;
    }

    // A model for <paramref name="tree"/> in <paramref name="model"/>'s compilation, with the
    // model's own syntax tree for the file swapped out for it (keeping every other tree +
    // reference the TFM compilation carries).
    private static SemanticModel BindingOf(
        SemanticModel model,
        SyntaxTree tree)
        => ((CSharpCompilation)model
            .Compilation)
            .ReplaceSyntaxTree(
                model
                    .SyntaxTree,
                tree)
            .GetSemanticModel(
                tree);

    private static bool IsNullableValueType(
        ITypeSymbol type)
        => type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T };

    private static bool IsNullableWarning(
        Diagnostic diagnostic)
        => diagnostic.Severity == DiagnosticSeverity.Warning
            && diagnostic
                .Id
                .StartsWith(
                    "CS86",
                    StringComparison.Ordinal);

    // The operand's nullable context is oblivious — Roslyn reports reference types under a
    // nullable-DISABLED compilation as NullableAnnotation.None. The strip-diff is meaningless
    // there (a disabled compilation emits no nullable warnings), so the reference-type branch
    // must not trust it; this is the self-gate that confines reference-type folds to a
    // nullable-aware compilation. See the SELF-GATING note in the class remarks.
    private static bool IsObliviousNullableContext(
        TypeInfo typeInfo)
        => typeInfo.Nullability.Annotation == NullableAnnotation.None;

    private static bool IsSuppressNullableWarning(
        PostfixUnaryExpressionSyntax node)
        => node
            .IsKind(
                SyntaxKind.SuppressNullableWarningExpression);

    private static string NullableWarningFingerprint(
        Diagnostic diagnostic)
        => $"{diagnostic.Id}@{diagnostic.Location.SourceSpan}";

    // The CS86xx warning fingerprints obtained by binding <paramref name="tree"/> in
    // <paramref name="model"/>'s compilation (see <see cref="BindingOf"/>).
    private static IEnumerable<string> NullableWarningsBinding(
        SemanticModel model,
        SyntaxTree tree)
        => BindingOf(
            model,
            tree)
            .GetDiagnostics()
            .Where(
                IsNullableWarning)
            .Select(
                NullableWarningFingerprint);

    // The `x!` expression's value is converted to a value type at its use site (its CONVERTED
    // type, not the operand's own type, is a value type). Removing the `!` then cannot introduce
    // a nullable-reference warning, since CS86xx warnings track REFERENCE nullability only. A
    // value type that converts to a REFERENCE type at the use site (e.g. StringValues→string?
    // feeding a non-null string parameter) is deliberately NOT matched here: its `!` can be
    // load-bearing on that conversion, so it is routed through the strip-diff instead.
    private bool OperandConvertsToValueType(
        PostfixUnaryExpressionSyntax node)
        => _model.GetTypeInfo(node).ConvertedType is { IsValueType: true };

    // Provably non-null, so the `!` suppresses a warning that cannot occur. A non-nullable
    // value type is always safe (any nullable context); a reference type is folded only under
    // a nullable-aware compilation AND when stripping its `!` introduces no net-new nullable
    // warning. Any doubt — a null type, an error/dynamic operand, an oblivious nullable
    // context, or a strip that adds a warning — KEEPS the `!`.
    private bool OperandIsProvablyNonNull(
        PostfixUnaryExpressionSyntax node)
    {
        var typeInfo
            = _model
                .GetTypeInfo(
                    node
                        .Operand);

        var iTypeSymbol
            = typeInfo
                .Type;

        if (iTypeSymbol is null
            || iTypeSymbol.TypeKind is TypeKind.Error or TypeKind.Dynamic)
        {
            return false;
        }

        if (iTypeSymbol.IsValueType)
        {
            if (IsNullableValueType(iTypeSymbol))
            {
                return false;
            }

            if (OperandConvertsToValueType(node))
            {
                return true;
            }
        }

        if (IsObliviousNullableContext(typeInfo))
        {
            return false;
        }

        return RemovingSuppressionAddsNoNullableWarning(
            node);
    }

    // Strips this one `!` (holding every other node), then — for EVERY TFM model — checks the
    // strip adds no net-new CS86xx warning under that model's references/options. The strip is
    // redundant only when this holds for ALL models; one TFM where the `!` is load-bearing vetoes
    // it. The only reliable redundancy signal for a reference-type operand — see the class remarks.
    private bool RemovingSuppressionAddsNoNullableWarning(
        PostfixUnaryExpressionSyntax node)
    {
        // Host-fallback FLOOR (spec § 6), scoped to the reference-type strip-diff ONLY: the project
        // has a TFM csf modelled against APPROXIMATE references (net9's annotated TPA, not the TFM's
        // real facade), so a reference-type redundancy cannot be PROVEN under the unmodelable TFM —
        // report "not safe to strip" so the `!` is kept. The nullable-INSENSITIVE value→value case
        // never reaches here (OperandIsProvablyNonNull folds it before the strip-diff), so a value
        // type still strips under the floor — CS86xx tracks reference nullability only.
        if (_isReferencesAreApproximate)
        {
            return false;
        }

        var boundTree
            = node
                .SyntaxTree;

        var strippedTree
            = boundTree
                .GetRoot()
                .ReplaceNode(
                    node,
                    node
                        .Operand
                        .WithTriviaFrom(
                            node))
                .SyntaxTree;

        return _models
            .All(model => StripAddsNoNullableWarningUnder(boundTree, model, strippedTree));
    }

    // Whether stripping this `!` adds no net-new CS86xx warning under one TFM model's compilation.
    // BOTH baseline (the unstripped boundTree) and candidate (the strippedTree) are bound in THIS
    // model's compilation via ReplaceSyntaxTree of the model's own tree for the file — so the only
    // variable is the strip itself, under this TFM's references/options/nullable context. Using the
    // boundTree (not the model's own differently-parsed tree) for both cancels any tree-swap / #if
    // noise (it appears identically in baseline and candidate) and isolates the strip's effect under
    // this TFM's references — the MoreLINQ case, where a referenced BCL annotation differs per TFM.
    // For element 0 the model's tree IS the boundTree, so the baseline swap is identity and this is
    // byte-identical to the prior single-model strip-diff. The baseline is memoised per model (it is
    // invariant across the file's `!`s); only the candidate (strippedTree) binds per `!`.
    //
    // ERROR VETO (#283): when the baseline bind carries ANY error-severity diagnostic, the
    // strip-diff is meaningless — the compiler suppresses nullable analysis around unbound code
    // (an argument that never maps to a parameter gets no CS8604), so the warning the `!` guards
    // can be absent from BOTH baseline and candidate while being real in a clean build. Seen live
    // when the whole-set parameter reorder rewrote this file's call sites but a sibling file's
    // declaration was stale in the bound compilation (the id `_state.Email!` regression). Absence
    // of a warning is only evidence over a compilation that binds cleanly — POSITIVE proof only —
    // so any baseline error KEEPS the `!` (and skips the candidate bind entirely).
    private bool StripAddsNoNullableWarningUnder(
        SyntaxTree boundTree,
        SemanticModel model,
        SyntaxTree strippedTree)
    {
        var fileBaseline
            = BaselineOf(
                boundTree,
                model);

        if (fileBaseline.HasErrors)
        {
            return false;
        }

        return NullableWarningsBinding(
            model,
            strippedTree)
            .All(
                fileBaseline
                    .NullableWarnings
                    .Contains);
    }

    public override SyntaxNode? VisitPostfixUnaryExpression(
        PostfixUnaryExpressionSyntax node)
    {
        var postfixUnaryExpressionSyntax
            = (PostfixUnaryExpressionSyntax)base
                .VisitPostfixUnaryExpression(
                    node)!;

        if (!IsSuppressNullableWarning(
            node))
        {
            return postfixUnaryExpressionSyntax;
        }

        // Query the model on the ORIGINAL node; return the VISITED operand so any inner
        // rewrite survives. The original `x!` node's outer trivia is carried onto it.
        // The host-fallback FLOOR (spec § 6) is enforced INSIDE the reference-type strip-diff
        // (RemovingSuppressionAddsNoNullableWarning), not here: the floor is nullable-sensitive,
        // so a value→value `!` (proven non-null without the strip-diff) still folds under it.
        if (!OperandIsProvablyNonNull(
            node))
        {
            return postfixUnaryExpressionSyntax;
        }

        return postfixUnaryExpressionSyntax
            .Operand
            .WithTriviaFrom(
                postfixUnaryExpressionSyntax);
    }

    // The memoised per-model strip-diff baseline: the unstripped file's CS86xx warning
    // fingerprints, plus whether its bind carried any error-severity diagnostic (the #283
    // error veto — see StripAddsNoNullableWarningUnder).
    private sealed record FileBaseline(
        bool HasErrors,
        HashSet<string> NullableWarnings);
}
