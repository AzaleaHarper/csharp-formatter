using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Workspace.Loading;

/// <summary>One target framework's compilation across the whole universe.</summary>
public sealed record TfmCompilation(
    CSharpCompilation Compilation,
    TargetFramework TargetFramework)
{
    // file path -> the syntax tree of that file in this compilation. Built lazily on
    // first lookup; the compilation is immutable so the index never invalidates.
    // LazyInitializer.EnsureInitialized publishes the built dictionary atomically so
    // parallel reorder passes can call SyntaxTreeFor concurrently.
    private Dictionary<string, SyntaxTree>? _treesByPath;

    /// <summary>
    /// The syntax tree in this compilation whose <see cref="SyntaxTree.FilePath"/> is
    /// <paramref name="filePath"/>, or <c>null</c> when no such tree exists.
    /// </summary>
    /// <remarks>
    /// Replaces a linear scan over <see cref="Microsoft.CodeAnalysis.Compilation.SyntaxTrees"/>:
    /// the per-file rewrite pass invokes this once per (file, TFM) pair, which is
    /// O(universe × TFMs) without an index.
    /// </remarks>
    public SyntaxTree? SyntaxTreeFor(
        string filePath)
    {
        var treesByPath = LazyInitializer.EnsureInitialized(
            ref _treesByPath,
            () => BuildTreesByPath(Compilation));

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
        var treesByPath = new Dictionary<string, SyntaxTree>(
            StringComparer.Ordinal);

        // First-match-wins matches the previous `.First(...)` semantics — within a
        // single compilation each file is added once during loader parsing.
        foreach (SyntaxTree syntaxTree in compilation.SyntaxTrees)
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

/// <summary>
/// The loaded workspace the reorder consumes: one compilation per distinct target
/// framework, the formatting scope (the user's path arguments), and the file universe
/// (every <c>.cs</c> file in the enclosing solution).
/// </summary>
public sealed record WorkspaceModel(
    IReadOnlyList<TfmCompilation> Compilations,
    IReadOnlyList<string> FormattingScope,
    IReadOnlyList<string> Universe)
{
    private static readonly IReadOnlyList<TfmCompilation> Empty = Array.Empty<TfmCompilation>();

    // file path -> every TfmCompilation that parses that file, in Compilations order.
    // Built lazily on first lookup; the compilation list is immutable so the index
    // never invalidates. LazyInitializer.EnsureInitialized publishes the built
    // dictionary atomically so parallel reorder passes can call this concurrently.
    private Dictionary<string, IReadOnlyList<TfmCompilation>>? _byFilePath;

    /// <summary>
    /// Every <see cref="TfmCompilation"/> whose compilation has a syntax tree for
    /// <paramref name="filePath"/> — the set of target frameworks under which the
    /// file is parsed. The reorder unions a file's edits across this set.
    /// </summary>
    /// <remarks>
    /// Replaces a per-file scan over every compilation's syntax trees: the edit
    /// extractor calls this once per universe file, which is O(universe × TFMs ×
    /// trees-per-TFM) without an index.
    /// </remarks>
    public IReadOnlyList<TfmCompilation> TfmCompilationsContaining(
        string filePath)
    {
        var byFilePath = LazyInitializer.EnsureInitialized(
            ref _byFilePath,
            () => BuildByFilePath(Compilations));

        return byFilePath
            .TryGetValue(
                filePath,
                out var tfmCompilations)
            ? tfmCompilations
            : Empty;
    }

    private static Dictionary<string, IReadOnlyList<TfmCompilation>> BuildByFilePath(
        IReadOnlyList<TfmCompilation> compilations)
    {
        var lists = new Dictionary<string, List<TfmCompilation>>(
            StringComparer.Ordinal);

        // Iterate compilations in order so each file's list preserves Compilations
        // iteration order — the previous `.Where(...).ToList()` semantics.
        foreach (TfmCompilation tfmCompilation in compilations)
        {
            foreach (SyntaxTree syntaxTree in tfmCompilation.Compilation.SyntaxTrees)
            {
                if (!lists
                    .TryGetValue(
                        syntaxTree
                        .FilePath,
                        out var list))
                {
                    list = new List<TfmCompilation>();

                    lists[syntaxTree.FilePath] = list;
                }

                list
                    .Add(
                        tfmCompilation);
            }
        }

        var byFilePath = new Dictionary<string, IReadOnlyList<TfmCompilation>>(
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
