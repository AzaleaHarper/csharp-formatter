using System.Threading;

namespace Csf.Workspace.Loading;

/// <summary>
/// The loaded workspace the reorder consumes: one <see cref="ProjectCompilation"/>
/// per (project, target framework) pair, the formatting scope (the user's path
/// arguments), and the file universe (every <c>.cs</c> file in the enclosing
/// solution).
/// </summary>
public sealed record WorkspaceModel(
    IReadOnlyList<ProjectCompilation> Compilations,
    IReadOnlyList<string> FormattingScope,
    IReadOnlyList<string> Universe)
{
    private static readonly IReadOnlyList<ProjectCompilation> Empty = Array.Empty<ProjectCompilation>();

    // file path -> every ProjectCompilation that parses that file, in Compilations order.
    // Built lazily on first lookup; the compilation list is immutable so the index
    // never invalidates. LazyInitializer.EnsureInitialized publishes the built
    // dictionary atomically so parallel reorder passes can call this concurrently.
    private Dictionary<string, IReadOnlyList<ProjectCompilation>>? _byFilePath;

    /// <summary>
    /// Every <see cref="ProjectCompilation"/> whose compilation has a syntax tree for
    /// <paramref name="filePath"/> — the set of (project, TFM) pairs under which the
    /// file is parsed. The reorder unions a file's edits across this set.
    /// </summary>
    /// <remarks>
    /// Replaces a per-file scan over every compilation's syntax trees: the edit
    /// extractor calls this once per universe file, which is O(universe ×
    /// compilations × trees-per-compilation) without an index.
    /// </remarks>
    public IReadOnlyList<ProjectCompilation> ProjectCompilationsContaining(
        string filePath)
    {
        var byFilePath = LazyInitializer.EnsureInitialized(
            ref _byFilePath,
            () => BuildByFilePath(Compilations));

        return byFilePath
            .TryGetValue(
                filePath,
                out var projectCompilations)
            ? projectCompilations
            : Empty;
    }

    private static Dictionary<string, IReadOnlyList<ProjectCompilation>> BuildByFilePath(
        IReadOnlyList<ProjectCompilation> compilations)
    {
        var lists = new Dictionary<string, List<ProjectCompilation>>(
            StringComparer.Ordinal);

        // Iterate compilations in order so each file's list preserves Compilations
        // iteration order.
        foreach (ProjectCompilation projectCompilation in compilations)
        {
            foreach (var syntaxTree in projectCompilation.Compilation.SyntaxTrees)
            {
                if (!lists
                    .TryGetValue(
                        syntaxTree
                        .FilePath,
                        out var list))
                {
                    list = new List<ProjectCompilation>();

                    lists[syntaxTree.FilePath] = list;
                }

                list
                    .Add(
                        projectCompilation);
            }
        }

        var byFilePath = new Dictionary<string, IReadOnlyList<ProjectCompilation>>(
            StringComparer.Ordinal);

        foreach (var(filePath, list) in lists)
        {
            byFilePath[filePath] = list;
        }

        return byFilePath;
    }
}

/// <summary>
/// The outcome of <see cref="ProjectLoader.Load"/>. When <see cref="DisabledReason"/>
/// is non-null the loader could not produce a sound reference set, and the reorder must
/// be skipped for the whole run; <see cref="Model"/> is then <c>null</c>.
/// </summary>
public sealed record LoadResult(
    string? DisabledReason,
    WorkspaceModel? Model)
{
    /// <summary>True when a sound <see cref="Model"/> was produced.</summary>
    public bool ReorderEnabled
        => DisabledReason is null;

    public static LoadResult Disabled(
        string reason)
        => new(
            reason,
            Model: null);

    public static LoadResult Loaded(
        WorkspaceModel model)
        => new(
            DisabledReason: null,
            model);
}
