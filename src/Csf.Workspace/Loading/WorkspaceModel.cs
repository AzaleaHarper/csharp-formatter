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
    IReadOnlyList<string> Universe,
    IReadOnlyList<ProjectFile>? DeclaredProjects = null)
{
    private static readonly IReadOnlyList<ProjectCompilation> Empty
        = Array.Empty<ProjectCompilation>();

    // file path -> every ProjectCompilation that parses that file, in Compilations order.
    // Built lazily on first lookup; the compilation list is immutable so the index
    // never invalidates. LazyInitializer.EnsureInitialized publishes the built
    // dictionary atomically so parallel reorder passes can call this concurrently.
    private Dictionary<string, IReadOnlyList<ProjectCompilation>>? _byFilePath;

    // file path -> the DECLARED projects whose compile items include that file. Built from
    // every parsed .csproj, INCLUDING projects whose compilation could not be built (a
    // multi-target whose netstandard/net4xx TFMs lack ref packs). Version gates need a
    // file's declared C# version even when no compilation exists, or they default permissive
    // and emit syntax that breaks the project's lowest target (CS8370/CS8400).
    private Dictionary<string, IReadOnlyList<ProjectFile>>? _ownersByFile;

    /// <summary>
    /// Whether EVERY (project, TFM) compilation that parses <paramref name="filePath"/>
    /// allows file-scoped namespaces (effective C# language version ≥ 10). A file
    /// shared by a C# 10+ project and a C# 7.3 project (a multi-targeting library
    /// that also targets <c>netstandard2.0</c>/<c>net4xx</c>) must keep block
    /// namespaces, so the formatter only upgrades when ALL owners agree. Returns
    /// <c>true</c> when the file is not in the workspace (no constraint to honour).
    /// </summary>
    public bool AllowsFileScopedNamespaces(
        string filePath)
        => EveryOwnerAllows(filePath, project => project.AllowsFileScopedNamespaces);

    /// <summary>
    /// Whether EVERY (project, TFM) compilation that parses <paramref name="filePath"/>
    /// allows newlines inside non-verbatim interpolation holes (effective C# language
    /// version ≥ 11). Same minimum-wins rule and not-in-workspace default as
    /// <see cref="AllowsFileScopedNamespaces"/>.
    /// </summary>
    public bool AllowsNewlinesInInterpolations(
        string filePath)
        => EveryOwnerAllows(filePath, project => project.AllowsNewlinesInInterpolations);

    /// <summary>
    /// Whether EVERY project that declares <paramref name="filePath"/> allows the negated
    /// constant pattern <c>is not null</c> (effective C# language version ≥ 9). Same
    /// minimum-wins rule and not-in-workspace default as
    /// <see cref="AllowsFileScopedNamespaces"/>.
    /// </summary>
    public bool AllowsNotPattern(
        string filePath)
        => EveryOwnerAllows(filePath, project => project.AllowsNotPattern);

    /// <summary>
    /// Whether EVERY (project, TFM) compilation that parses <paramref name="filePath"/>
    /// allows raw string literals (effective C# language version ≥ 11). Same
    /// minimum-wins rule and not-in-workspace default as
    /// <see cref="AllowsFileScopedNamespaces"/>.
    /// </summary>
    public bool AllowsRawStringLiterals(
        string filePath)
        => EveryOwnerAllows(filePath, project => project.AllowsRawStringLiterals);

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
        var byFilePath
            = LazyInitializer.EnsureInitialized(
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
        var lists
            = new Dictionary<string, List<ProjectCompilation>>(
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
                    list
                        = new List<ProjectCompilation>();

                    lists[syntaxTree.FilePath]
                        = list;
                }

                list
                    .Add(
                        projectCompilation);
            }
        }

        var byFilePath
            = new Dictionary<string, IReadOnlyList<ProjectCompilation>>(
                StringComparer.Ordinal);

        foreach (var(filePath, list) in lists)
        {
            byFilePath[filePath]
                = list;
        }

        return byFilePath;
    }

    private static Dictionary<string, IReadOnlyList<ProjectFile>> BuildOwnersByFile(
        IReadOnlyList<ProjectFile> declaredProjects)
    {
        var byFile
            = new Dictionary<string, List<ProjectFile>>(
                StringComparer.Ordinal);

        foreach (var projectFile in declaredProjects)
        {
            foreach (var compileFile in projectFile.CompileFiles)
            {
                var key
                    = Normalize(
                        compileFile);

                if (!byFile
                    .TryGetValue(
                        key,
                        out var list))
                {
                    list
                        = new List<ProjectFile>();

                    byFile[key]
                        = list;
                }

                list
                    .Add(
                        projectFile);
            }
        }

        return byFile
            .ToDictionary(
                pair => pair.Key,
                pair => (IReadOnlyList<ProjectFile>)pair.Value,
                StringComparer.Ordinal);
    }

    private bool EveryOwnerAllows(
        string filePath,
        Func<ProjectFile, bool> ownerAllows)
    {
        var owners
            = OwningProjects(
                filePath);

        // Fail safe on an unowned file. Every gate routed here permits a NEWER-C#
        // construct (file-scoped namespaces, raw strings, not-patterns, newlines in
        // interpolations), so a file we cannot tie to a project must NOT receive the
        // upgrade — emitting it could break the build under the project's real
        // language version. Require at least one owner, and unanimity among them.
        return owners.Count > 0
            && owners
                .All(
                    ownerAllows);
    }

    // The declared projects that compile <paramref name="filePath"/>. Prefers the
    // DeclaredProjects index (covers projects with no built compilation, e.g. a multi-target
    // whose netstandard/net4xx TFMs csf cannot resolve ref packs for); falls back to the
    // built compilations' projects when DeclaredProjects was not supplied (unit-test
    // fixtures that construct a WorkspaceModel directly). An empty result means no declared
    // project claims the file (a loose file) — version gates then stay permissive.
    private IReadOnlyList<ProjectFile> OwningProjects(
        string filePath)
    {
        if (DeclaredProjects is
            {
                Count: > 0
            })
        {
            var ownersByFile
                = LazyInitializer.EnsureInitialized(
                    ref _ownersByFile,
                    () => BuildOwnersByFile(DeclaredProjects));

            return ownersByFile
                .TryGetValue(
                    Normalize(
                        filePath),
                    out var owners)
                ? owners
                : Array.Empty<ProjectFile>();
        }

        return ProjectCompilationsContaining(
            filePath)
            .Select(projectCompilation => projectCompilation.Project)
            .Distinct()
            .ToList();
    }

    private static string Normalize(
        string path)
        => Path.GetFullPath(path);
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
