using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Workspace;

/// <summary>
/// Supplies a <see cref="SemanticModel"/> for a syntax tree, used by the semantic
/// rewriters (spec § 4.12, mega-pass 1) when the formatter runs in workspace mode.
/// </summary>
public static class SemanticModelProvider
{
    /// <summary>
    /// One long-lived compilation carrying the (already decoded) platform references.
    /// Each request swaps its single syntax tree in rather than building a fresh
    /// compilation, so Roslyn decodes the BCL reference-assembly symbols once per
    /// process instead of once per request — the dominant per-file cost.
    /// </summary>
    /// <remarks>
    /// The formatter processes files sequentially (single-threaded — see the corpus
    /// runner and the rewriter pipeline), so mutating this shared instance without a
    /// lock is safe. If concurrent formatting is ever introduced, this swap must be
    /// guarded or made per-thread.
    /// </remarks>
    private static readonly Lazy<CSharpCompilation> SharedCompilation =
        new(FileSetCompilation.CreateEmpty);

    /// <summary>
    /// Builds a <see cref="SemanticModel"/> for a single tree, backed by a shared
    /// compilation that contains only that tree plus the BCL.
    /// </summary>
    /// <remarks>
    /// This is the file-only-mode model: it sees the BCL and the file's own symbols but
    /// no project-specific references or defines. Plan 6's project loader will supply a
    /// richer model built from the full <c>.csproj</c> graph.
    /// <para>
    /// Each call removes any previously swapped-in tree first, so the returned model is
    /// bound to exactly the passed tree (plus the BCL) — no cross-file symbol leakage.
    /// </para>
    /// </remarks>
    public static SemanticModel ForSingleTree(SyntaxTree tree)
    {
        var compilation = SharedCompilation.Value
            .RemoveAllSyntaxTrees()
            .AddSyntaxTrees(tree);
        return compilation.GetSemanticModel(tree);
    }
}
