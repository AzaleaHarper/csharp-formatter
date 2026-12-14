using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Rebinds a multi-TFM extra <see cref="SemanticModel"/> onto the syntax tree a node
/// CURRENTLY belongs to, so the model can be queried about that node.
/// </summary>
/// <remarks>
/// <para>
/// The multi-TFM removal-safety rules (spec § 6 — <see cref="RedundantCastRewriter"/>,
/// <see cref="UnusedUsingRewriter"/>) fold over <c>[reboundPrimary, ...extraTfmModels]</c>.
/// The primary (element 0) is rebound onto the current tree by the pipeline's per-rule
/// <c>Rebind</c>, but the extra TFM models are bound to the file's ORIGINAL (parse-time)
/// tree — they are NOT rebound. An earlier semantic pass (e.g.
/// <c>concat_to_interpolation</c>, <c>invert_if</c>) re-parents nodes into a NEW tree, so
/// by the time a later rule queries an extra model about a node, that node is no longer in
/// the extra model's tree. <see cref="SemanticModel.GetTypeInfo(Microsoft.CodeAnalysis.SyntaxNode,System.Threading.CancellationToken)"/>
/// and friends then throw <c>ArgumentException: Syntax node is not within syntax tree</c>.
/// </para>
/// <para>
/// <see cref="TryOntoNodeTree{TNode}"/> swaps the model's own tree for the node's CURRENT tree
/// (keeping every other tree + reference the TFM compilation carries) and returns a model
/// bound to it — mirroring what <see cref="RedundantNullForgivingRewriter"/>'s strip-diff
/// already does per query. When the model is already bound to the node's tree (element 0,
/// or a no-op earlier pipeline) the call short-circuits to the same model. The swap cannot
/// throw: <see cref="SemanticModel.SyntaxTree"/> is guaranteed present in
/// <see cref="SemanticModel.Compilation"/>, and the tree swapped in is read at the
/// compilation's C# version (<see cref="CompilationVersion"/>): under a framework whose version
/// differs from the node's tree's, it is the tree's text parsed again at that version, and the
/// node to query is the node's counterpart there.
/// </para>
/// </remarks>
internal static class SemanticModelRebind
{
    // Keyed on the BASE compilation so the derivative (and its warm caches) outlives no
    // longer than the workspace's compilation itself.
    private static readonly ConditionalWeakTable<Compilation, CSharpCompilation>
        NullableDisabledDerivatives
            = new();

    /// <summary>
    /// <see cref="TryOntoNodeTree{TNode}"/>'s model, but bound under a NULLABLE-DISABLED derivative of the
    /// model's compilation — for a caller that only reads diagnostics no nullable analysis
    /// feeds (<see cref="UnusedUsingRewriter"/>'s error veto + <c>CS8019</c> spans), so
    /// <see cref="SemanticModel.GetDiagnostics(Microsoft.CodeAnalysis.Text.TextSpan?,System.Threading.CancellationToken)"/>
    /// skips Roslyn's nullable flow analysis of every method body — the dominant cost of a
    /// full-tree diagnostic bind under <see cref="NullableContextOptions.Enable"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// WHY THE VERDICT IS BYTE-IDENTICAL (verified empirically: CS8019 span sets and
    /// error-severity sets are equal under Enable vs Disable across annotated,
    /// directive-carrying, and erroring files). (1) <c>CS8019</c>'s using-usage computation is
    /// symbolic, not nullable-flow-dependent: which usings a file binds against is unchanged
    /// by nullable context — a using needed only by an annotated type reference
    /// (<c>List&lt;string?&gt;?</c>) still binds its symbol under Disable. (2) Nullable
    /// context affects only WARNINGS — <c>CS86xx</c> flow warnings appear under Enable,
    /// <c>CS8632</c> ("annotation in a '#nullable' context that is disabled") appears under
    /// Disable — never error-severity diagnostics, so the error veto sees the same error set.
    /// csf's compilations are built with bare <c>CSharpCompilationOptions</c> (no
    /// <c>WarningsAsErrors</c>, no <c>SpecificDiagnosticOptions</c> — see
    /// <c>ProjectLoader</c> / <c>FileSetCompilation</c>), so no warning can masquerade as an
    /// error in either context. (3) An in-source <c>#nullable enable</c> directive re-enables
    /// annotations + warnings for its span regardless of the Disable option — that only
    /// shrinks the perf win for such files, never the verdict.
    /// </para>
    /// <para>
    /// A compilation that is ALREADY nullable-disabled (the no-workspace / BCL-fallback path,
    /// a &lt;Nullable&gt;disable&lt;/Nullable&gt; project) keeps the same-model short-circuit
    /// (and Roslyn's cached bound state) exactly as before. Otherwise the options swap ALWAYS
    /// needs a derived compilation — only the tree replacement is conditional.
    /// </para>
    /// <para>
    /// The model is bound to the node's tree, or, under a compilation that reads at another C#
    /// version, to that tree's text parsed again at it (<see cref="CompilationVersion"/>): ask it
    /// by span, not by node.
    /// </para>
    /// </remarks>
    public static SemanticModel OntoNodeTreeWithNullableDisabled(
        SemanticModel model,
        SyntaxNode node)
    {
        var cSharpCompilationOptions
            = (CSharpCompilationOptions)model
                .Compilation
                .Options;

        if (cSharpCompilationOptions
            .NullableContextOptions
            == NullableContextOptions.Disable)
        {
            return OntoTree(
                model,
                node.SyntaxTree);
        }

        // ONE nullable-disabled derivative per base compilation, shared by every file bound
        // through it. A fresh WithOptions clone per call would discard the derivative's
        // lazily-built symbol and binder caches between files — measured on the private corpus,
        // that per-file cold rebuild costs MORE than the skipped nullable analysis saves
        // (unused_using 496→528 CPU-s); with the shared derivative the same-tree case stays
        // warm across all of a project's files, exactly like the pre-change shared project
        // compilation.
        var cSharpCompilation
            = NullableDisabledDerivatives
                .GetValue(
                    model.Compilation,
                    static compilation =>
                        ((CSharpCompilation)compilation)
                            .WithOptions(
                                ((CSharpCompilationOptions)compilation
                                    .Options)
                                    .WithNullableContextOptions(
                                        NullableContextOptions.Disable)));

        return CompilationVersion
            .ModelFor(
                cSharpCompilation,
                model.SyntaxTree,
                node.SyntaxTree);
    }

    /// <summary>
    /// <paramref name="model"/> rebound onto <paramref name="node"/>'s tree as the model's
    /// compilation reads it, and the node to ask it about: <paramref name="node"/>, or its
    /// counterpart in the tree parsed at the compilation's version. False when that parse has no
    /// counterpart: the two versions read the text there differently.
    /// </summary>
    public static bool TryOntoNodeTree<TNode>(
        [NotNullWhen(true)] out SemanticModel? boundModel,
        [NotNullWhen(true)] out TNode? boundNode,
        SemanticModel model,
        TNode node)
        where TNode : SyntaxNode
    {
        boundModel
            = OntoTree(
                model,
                node.SyntaxTree);

        boundNode
            = CompilationVersion
                .NodeIn(
                    node,
                    boundModel.SyntaxTree);

        return boundNode is not null;
    }

    // The model for <paramref name="tree"/> in <paramref name="model"/>'s compilation, read at
    // the compilation's version: <paramref name="model"/> itself when it is already bound to that.
    private static SemanticModel OntoTree(
        SemanticModel model,
        SyntaxTree tree)
    {
        var syntaxTree
            = CompilationVersion
                .TreeFor(
                    model.Compilation,
                    tree);

        return ReferenceEquals(
            model.SyntaxTree,
            syntaxTree)
            ? model
            : CompilationVersion
                .ModelFor(
                    model.Compilation,
                    model.SyntaxTree,
                    syntaxTree);
    }
}
