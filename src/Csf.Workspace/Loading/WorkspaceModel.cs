using System.Threading;

namespace Csf.Workspace.Loading;

/// <summary>
/// The loaded workspace the reorder consumes: one <see cref="ProjectCompilation"/>
/// per (project, target framework) pair, the formatting scope (the user's path
/// arguments), and the file universe (every <c>.cs</c> file in the enclosing
/// solution).
/// </summary>
/// <param name="HasGeneratedTrees">
/// <c>true</c> when at least one loaded project contributed SDK-pre-emitted generated
/// trees (#150) — i.e. <see cref="ProjectLoader.GeneratedSourceFiles"/> was non-empty for
/// some (project, TFM). The generated files are already folded into each compilation's
/// syntax trees (so <see cref="AllFileEntries"/> hashes them into the
/// <see cref="Csf.Workspace.WorkspaceFingerprint"/>); this flag tells
/// <see cref="Csf.Cli.FormatRunner"/> to actually fold that fingerprint into the per-file
/// cache key even with no cross-file rule enabled, so a regenerated generated file busts
/// the cache. <c>false</c> (the default) → the cache key is byte-identical to today.
/// </param>
public sealed record WorkspaceModel(
    IReadOnlyList<ProjectCompilation> Compilations,
    IReadOnlyList<string> FormattingScope,
    IReadOnlyList<string> Universe,
    IReadOnlyList<ProjectFile>? DeclaredProjects = null,
    bool HasGeneratedTrees = false,
    IReadOnlyList<ProjectLoadOutcome>? LoadOutcomes = null)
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
    /// True iff at least one project loaded AND every loaded project's
    /// <see cref="ProjectLoadOutcome.Soundness"/> is <see cref="ProjectSoundness.Sound"/>.
    /// Drives the cache-key fingerprint policy: a workspace with any Degraded/Failed
    /// project publishes a null fingerprint so a future CrossFile rule's cache is
    /// invalidated rather than serving stale results when the missing project later
    /// loads. Mirrors the loader's reorder gate (NO-OP on fully-Sound only).
    /// </summary>
    public bool IsFullySound
        => Outcomes.Count > 0
            && Outcomes
                .All(outcome => outcome.Soundness == ProjectSoundness.Sound);

    /// <summary>Every attempted project's load outcome; empty when not supplied (test fixtures).</summary>
    public IReadOnlyList<ProjectLoadOutcome> Outcomes
        => LoadOutcomes ?? Array.Empty<ProjectLoadOutcome>();

    /// <summary>
    /// Every loaded file as a (path, source) pair, deduplicated across multi-TFM
    /// compilations (a file shared by two projects appears once). Used by
    /// <see cref="Csf.Workspace.WorkspaceFingerprint"/> to hash the active workspace
    /// for cross-file cache-key invalidation.
    /// </summary>
    /// <remarks>
    /// Iterates each compilation's <see cref="CSharpCompilation.SyntaxTrees"/>, so the
    /// SDK-pre-emitted generated trees the loader folds into the compilation (#150) are
    /// hashed here automatically — keyed by their real <c>obj/.../generated/**</c> path,
    /// deduplicated like any other tree. A regenerated generated file therefore changes
    /// the fingerprint with no extra work at this call site.
    /// </remarks>
    internal IReadOnlyList<WorkspaceFingerprint.FileEntry> AllFileEntries()
    {
        HashSet<string> seenPaths
            = new(
                System
                    .StringComparer
                    .Ordinal);

        List<WorkspaceFingerprint.FileEntry> entries
            = new();

        foreach (var projectCompilation in Compilations)
        {
            foreach (var syntaxTree in projectCompilation.Compilation.SyntaxTrees)
            {
                if (seenPaths.Add(syntaxTree.FilePath))
                {
                    entries
                        .Add(
                            new WorkspaceFingerprint.FileEntry(
                                Path: syntaxTree
                                    .FilePath,
                                Source: syntaxTree
                                    .GetText()
                                    .ToString()));
                }
            }
        }

        return entries;
    }

    /// <summary>
    /// Whether EVERY (project, TFM) compilation that parses <paramref name="filePath"/>
    /// permits <paramref name="feature"/> — i.e. its effective C# version is high enough.
    /// A file shared by a newer-C# project and an older one (a multi-targeting library
    /// that also targets <c>netstandard2.0</c>/<c>net4xx</c>) must keep the conservative
    /// form, so the formatter upgrades only when ALL owners agree. Returns <c>true</c>
    /// when the file is not in the workspace (no constraint to honour).
    /// </summary>
    public bool Allows(
        LanguageFeature feature,
        string filePath)
        => EveryOwnerAllows(filePath, project => project.EffectiveCSharpVersion.Allows(feature));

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
        Dictionary<string, List<ProjectCompilation>> lists
            = new(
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

        Dictionary<string, IReadOnlyList<ProjectCompilation>> byFilePath
            = new(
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
        Dictionary<string, List<ProjectFile>> byFile
            = new(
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
/// The outcome of <see cref="ProjectLoader.Load"/>. <see cref="Model"/> is non-null whenever
/// at least one project loaded; it is null ONLY in true file-only mode (no project found for
/// the formatted files). Reorder eligibility is no longer a global flag — it is decided
/// per-family from <see cref="WorkspaceModel.Outcomes"/> (see <see cref="ReorderEligibility"/>).
/// </summary>
public sealed record LoadResult(
    WorkspaceModel? Model)
{
    public static readonly LoadResult FileOnly
        = new(
            Model: null);
}
