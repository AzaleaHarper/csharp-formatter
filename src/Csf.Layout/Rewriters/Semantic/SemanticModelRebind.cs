using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Rebinds an extra multi-TFM <see cref="SemanticModel"/> onto the syntax tree a node
/// currently belongs to, so the model can be queried about that node.
/// </summary>
/// <remarks>
/// The pipeline rebinds only the primary model after each rule; the extra TFM models stay
/// bound to the file's parse-time tree. An earlier semantic pass re-parents nodes into a new
/// tree, so querying an extra model about such a node throws
/// <c>ArgumentException: Syntax node is not within syntax tree</c>. Swapping the model's own
/// tree for the node's cannot throw (<see cref="SemanticModel.SyntaxTree"/> is always present in
/// <see cref="SemanticModel.Compilation"/>); when the compilation reads at a different C#
/// version the swapped-in tree is the text parsed again at that version
/// (<see cref="CompilationVersion"/>), and the node to query is its counterpart there.
/// </remarks>
internal static class SemanticModelRebind
{
    // Keyed on the base compilation so the derivative and its warm caches live exactly as long
    // as the workspace's compilation.
    private static readonly ConditionalWeakTable<Compilation, CSharpCompilation>
        NullableDisabledDerivatives
            = new();

    /// <summary>
    /// Rebinds <paramref name="model"/> onto <paramref name="node"/>'s tree under a
    /// nullable-disabled derivative of its compilation, for a caller that reads only diagnostics
    /// nullable analysis does not feed (<see cref="UnusedUsingRewriter"/>'s error veto and
    /// <c>CS8019</c> spans).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Under <see cref="NullableContextOptions.Enable"/> a full-tree diagnostic bind spends most
    /// of its time in nullable flow analysis of every method body. Disabling it leaves the
    /// verdict unchanged: <c>CS8019</c> is symbolic (which usings a file binds against does not
    /// depend on nullable context), nullable context changes only warnings (<c>CS86xx</c> under
    /// Enable, <c>CS8632</c> under Disable) and csf's compilations carry no
    /// <c>WarningsAsErrors</c> or <c>SpecificDiagnosticOptions</c>, so the error set is the
    /// same; an in-source <c>#nullable enable</c> re-enables analysis for its span, which
    /// shrinks the saving but not the verdict.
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
                node
                    .SyntaxTree);
        }

        // One derivative per base compilation: a fresh WithOptions clone per call would discard
        // the derivative's lazily built symbol and binder caches between files, which costs more
        // than the skipped nullable analysis saves.
        var cSharpCompilation
            = NullableDisabledDerivatives
                .GetValue(
                    model
                        .Compilation,
                    static compilation => ((CSharpCompilation)compilation)
                        .WithOptions(
                            ((CSharpCompilationOptions)compilation
                                .Options)
                                .WithNullableContextOptions(
                                    NullableContextOptions.Disable)));

        return CompilationVersion
            .ModelFor(
                cSharpCompilation,
                model
                    .SyntaxTree,
                node
                    .SyntaxTree);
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
                node
                    .SyntaxTree);

        boundNode
            = CompilationVersion
                .NodeIn(
                    node,
                    boundModel
                        .SyntaxTree);

        return boundNode is not null;
    }

    private static SemanticModel OntoTree(
        SemanticModel model,
        SyntaxTree tree)
    {
        var syntaxTree
            = CompilationVersion
                .TreeFor(
                    model
                        .Compilation,
                    tree);

        return ReferenceEquals(
            model
                .SyntaxTree,
            syntaxTree)
            ? model
            : CompilationVersion
                .ModelFor(
                    model
                        .Compilation,
                    model
                        .SyntaxTree,
                    syntaxTree);
    }
}
