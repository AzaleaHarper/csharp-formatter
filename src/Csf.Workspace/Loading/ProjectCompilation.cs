using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Workspace.Loading;

/// <summary>
/// One target framework's compilation of one project. Each (project, TFM) pair gets its
/// own compilation, as MSBuild builds it, so a <c>global using</c> alias in one project
/// cannot shadow type lookups in another project at the same TFM.
/// </summary>
public sealed record ProjectCompilation(
    CSharpCompilation Compilation,
    ProjectFile Project,
    TargetFramework TargetFramework)
{
    // Built on first lookup and published atomically, because parallel reorder passes
    // call SyntaxTreeFor once per (file, project, TFM) and a scan each time would cost
    // O(universe × compilations).
    private Dictionary<string, SyntaxTree>? _treesByPath;

    /// <summary>
    /// Whether this TFM's reference assemblies are the host runtime's, used as a stand-in
    /// because the TFM's own reference pack is not installed (or is a <c>netstandard*</c> /
    /// <c>net4x</c> moniker). Such a compilation carries the host's nullable annotations,
    /// so a nullable-sensitive removal rule must not strip on a redundancy it cannot prove
    /// under the real facade: a kept suppression is harmless, a wrongly stripped one is a
    /// build break. Nullable-independent rules (unused usings, unused private members)
    /// need not gate on this.
    /// </summary>
    public bool ReferencesAreApproximate { get; init; }

    public SyntaxTree? SyntaxTreeFor(
        string filePath)
    {
        var treesByPath
            = LazyInitializer
                .EnsureInitialized(
                    ref _treesByPath,
                    () => BuildTreesByPath(
                        Compilation));

        return treesByPath
            .TryGetValue(
                filePath,
                out var syntaxTree)
            ? syntaxTree
            : null;
    }

    private static Dictionary<string, SyntaxTree> BuildTreesByPath(
        CSharpCompilation compilation)
    {
        Dictionary<string, SyntaxTree> treesByPath
            = new(
                StringComparer.Ordinal);

        foreach (SyntaxTree syntaxTree in compilation
            .SyntaxTrees)
        {
            treesByPath
                .TryAdd(
                    syntaxTree
                        .FilePath,
                    syntaxTree);
        }

        return treesByPath;
    }
}
