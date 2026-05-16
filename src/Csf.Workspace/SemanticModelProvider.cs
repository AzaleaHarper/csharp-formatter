using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// Supplies a <see cref="SemanticModel"/> for a syntax tree, used by the semantic
/// rewriters (spec § 4.12, mega-pass 1) when the formatter runs in workspace mode.
/// </summary>
public static class SemanticModelProvider
{
    /// <summary>
    /// Builds a <see cref="SemanticModel"/> for a single tree, backed by a
    /// <see cref="FileSetCompilation"/> that contains only that tree plus the BCL.
    /// </summary>
    /// <remarks>
    /// This is the file-only-mode model: it sees the BCL and the file's own symbols but
    /// no project-specific references or defines. Plan 6's project loader will supply a
    /// richer model built from the full <c>.csproj</c> graph.
    /// </remarks>
    public static SemanticModel ForSingleTree(SyntaxTree tree)
    {
        var compilation = FileSetCompilation.CreateForSingleTree(tree);
        return compilation.GetSemanticModel(tree);
    }
}
