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
    /// Safe to use from multiple threads without a lock: <see cref="CSharpCompilation"/>
    /// is immutable, so <see cref="ForSingleTree"/>'s
    /// <c>RemoveAllSyntaxTrees().AddSyntaxTrees(tree)</c> returns a fresh derived
    /// compilation snapshot per call rather than mutating this shared instance. The
    /// <see cref="Lazy{T}"/> itself is initialised once and never reassigned, so
    /// concurrent callers (e.g. the CLI's parallel formatting loop) share the base
    /// compilation with no data race.
    /// </remarks>
    private static readonly Lazy<CSharpCompilation> SharedCompilation = new(
        FileSetCompilation.CreateEmpty);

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
    public static SemanticModel ForSingleTree(
        SyntaxTree tree)
    {
        var compilation
            = SharedCompilation
                .Value
                .RemoveAllSyntaxTrees()
                .AddSyntaxTrees(
                    tree);

        return compilation
            .GetSemanticModel(
                tree);
    }
}
