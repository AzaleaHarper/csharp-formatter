using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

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
    IReadOnlyList<ProjectFile>? DeclaredProjects = null,
    IReadOnlyList<ProjectLoadOutcome>? LoadOutcomes = null)
{
    private static readonly IReadOnlyList<ProjectCompilation> Empty
        = Array.Empty<ProjectCompilation>();

    // Built on first lookup and published atomically: the reorder asks once per universe
    // file from parallel passes, and a scan each time would cost O(universe × trees).
    private Dictionary<string, IReadOnlyList<ProjectCompilation>>? _byFilePath;

    // From every parsed project, those whose compilation could not be built included: a
    // version gate needs a file's declared C# version even with no compilation, or it
    // emits syntax that breaks the project's lowest target.
    private Dictionary<string, IReadOnlyList<ProjectFile>>? _ownersByFile;

    /// <summary>Whether at least one project loaded and every one is <see cref="ProjectSoundness.Sound"/>.</summary>
    public bool IsFullySound
        => Outcomes.Count > 0
            && Outcomes
                .All(
                    outcome => outcome.Soundness == ProjectSoundness.Sound);

    public IReadOnlyList<ProjectLoadOutcome> Outcomes
        => LoadOutcomes
            ?? Array.Empty<ProjectLoadOutcome>();

    /// <summary>
    /// Whether every project that compiles <paramref name="filePath"/> has a C# version
    /// that allows <paramref name="feature"/>: a file shared with an older project must
    /// keep the older form. False for a file no project claims.
    /// </summary>
    public bool Allows(
        LanguageFeature feature,
        string filePath)
        => EveryOwnerAllows(
            filePath,
            project => project
                .EffectiveCSharpVersion
                .Allows(
                    feature));

    private bool EveryOwnerAllows(
        string filePath,
        Func<ProjectFile, bool> ownerAllows)
    {
        var owners
            = OwningProjects(
                filePath);

        // Every gate routed here permits a newer construct, so a file no project claims
        // must not get it: the project's real language version is unknown.
        return owners.Count > 0
            && owners
                .All(
                    ownerAllows);
    }

    /// <summary>
    /// Every (project, TFM) compilation that parses <paramref name="filePath"/>, or
    /// <see langword="null"/> when no project compiles the file or one of the frameworks a
    /// project that compiles it targets has no compilation (csf could not resolve its
    /// references). A fact the file must hold under every framework it is built for can be
    /// proven only from the whole set.
    /// </summary>
    public IReadOnlyList<ProjectCompilation>? EveryCompilationOf(
        string filePath)
    {
        var owners
            = OwningProjects(
                filePath);

        var compilations
            = ProjectCompilationsContaining(
                filePath);

        if (owners.Count == 0)
        {
            return null;
        }

        foreach (var owner in owners)
        {
            foreach (var targetFramework in owner
                .TargetFrameworks)
            {
                if (!compilations
                    .Any(
                        projectCompilation => string
                            .Equals(
                                projectCompilation
                                    .Project
                                    .ProjectFilePath,
                                owner
                                    .ProjectFilePath,
                                StringComparison.Ordinal)
                            && projectCompilation
                                .TargetFramework
                                == targetFramework))
                {
                    return null;
                }
            }
        }

        return compilations;
    }

    // The built compilations' projects stand in when no declared projects were supplied.
    private IReadOnlyList<ProjectFile> OwningProjects(
        string filePath)
    {
        if (DeclaredProjects is
            {
                Count: > 0
            })
        {
            var ownersByFile
                = LazyInitializer
                    .EnsureInitialized(
                        ref _ownersByFile,
                        () => BuildOwnersByFile(
                            DeclaredProjects));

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
            .Select(
                projectCompilation => projectCompilation
                    .Project)
            .Distinct()
            .ToList();
    }

    private static Dictionary<string, IReadOnlyList<ProjectFile>> BuildOwnersByFile(
        IReadOnlyList<ProjectFile> declaredProjects)
    {
        Dictionary<string, List<ProjectFile>> byFile
            = new(
                StringComparer.Ordinal);

        foreach (var projectFile in declaredProjects)
        {
            foreach (var compileFile in projectFile
                .CompileFiles)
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
                pair => pair
                    .Key,
                pair => (IReadOnlyList<ProjectFile>)pair
                    .Value,
                StringComparer.Ordinal);
    }

    private static string Normalize(
        string path)
        => Path
            .GetFullPath(
                path);

    /// <summary>
    /// Every compilation with a tree for <paramref name="filePath"/>, in
    /// <see cref="Compilations"/> order.
    /// </summary>
    public IReadOnlyList<ProjectCompilation> ProjectCompilationsContaining(
        string filePath)
    {
        var byFilePath
            = LazyInitializer
                .EnsureInitialized(
                    ref _byFilePath,
                    () => BuildByFilePath(
                        Compilations));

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

        foreach (ProjectCompilation projectCompilation in compilations)
        {
            foreach (var syntaxTree in projectCompilation
                .Compilation
                .SyntaxTrees)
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

        foreach (var (filePath, list) in lists)
        {
            byFilePath[filePath]
                = list;
        }

        return byFilePath;
    }

    /// <summary>
    /// This workspace with the files of <paramref name="rewrittenTextByPath"/> re-parsed at
    /// their new text, or <c>this</c> when there is nothing to fold. The per-file bind
    /// (<see cref="Csf.Workspace.SemanticModelProvider.ForSingleTree(SyntaxTree)"/>) swaps
    /// only the file under format into the published compilation, so the reorder's rewrites
    /// are folded in first: against pre-reorder siblings a rewritten call would not bind, and
    /// a nullable-sensitive rule would strip against a broken compilation. An in-set project
    /// reference is a snapshot of the peer's compilation, so the rewritten files' reverse
    /// cone is rebuilt and re-pointed, or a referrer would still bind the pre-reorder peer.
    /// </summary>
    public WorkspaceModel WithRewrittenFiles(
        IReadOnlyDictionary<string, string> rewrittenTextByPath)
    {
        ArgumentNullException
            .ThrowIfNull(
                rewrittenTextByPath);

        if (rewrittenTextByPath.Count == 0)
        {
            return this;
        }

        ReverseConeFold reverseConeFold
            = new(
                Compilations,
                rewrittenTextByPath);

        // Not a `with` copy: the lazy indexes must be rebuilt from the folded compilations.
        return new WorkspaceModel(
            Compilations: Compilations
                .Select(
                    reverseConeFold
                        .Final)
                .ToList(),
            DeclaredProjects: DeclaredProjects,
            FormattingScope: FormattingScope,
            LoadOutcomes: LoadOutcomes,
            Universe: Universe);
    }

    // The same instance when nothing changed, so callers detect a no-op by reference.
    private static CSharpCompilation WithRewrittenTrees(
        ProjectCompilation projectCompilation,
        IReadOnlyDictionary<string, string> rewrittenTextByPath)
    {
        var cSharpCompilation
            = projectCompilation
                .Compilation;

        foreach (var (path, text) in rewrittenTextByPath)
        {
            var syntaxTree
                = projectCompilation
                    .SyntaxTreeFor(
                        path);

            if (syntaxTree is null)
            {
                continue;
            }

            // No encoding: these compilations are bound, never emitted.
            cSharpCompilation
                = cSharpCompilation
                    .ReplaceSyntaxTree(
                        syntaxTree,
                        syntaxTree
                            .WithChangedText(
                                SourceText
                                    .From(
                                        text)));
        }

        return cSharpCompilation;
    }

    // A project is rebuilt when it parses a rewritten file or references a rebuilt one;
    // every other keeps its original instance, since a rebuilt compilation forfeits its
    // warm Roslyn caches. In-set references are recognised by the identity of the
    // compilation they snapshot, which pairs multi-TFM peers by itself.
    private sealed class ReverseConeFold
    {
        private readonly Dictionary<ProjectCompilation, ProjectCompilation>
            _finalByOriginal;

        private readonly Dictionary<Compilation, ProjectCompilation>
            _inSetByCompilation;

        private readonly IReadOnlyDictionary<string, string>
            _rewrittenTextByPath;

        public ReverseConeFold(
            IReadOnlyList<ProjectCompilation> compilations,
            IReadOnlyDictionary<string, string> rewrittenTextByPath)
        {
            _finalByOriginal
                = new(
                    ReferenceEqualityComparer.Instance);

            _inSetByCompilation
                = new(
                    ReferenceEqualityComparer.Instance);

            _rewrittenTextByPath
                = rewrittenTextByPath;

            foreach (var projectCompilation in compilations)
            {
                _inSetByCompilation[projectCompilation.Compilation]
                    = projectCompilation;
            }
        }

        public ProjectCompilation Final(
            ProjectCompilation projectCompilation)
        {
            if (_finalByOriginal
                .TryGetValue(
                    projectCompilation,
                    out var final))
            {
                return final;
            }

            final
                = Rebuilt(
                    projectCompilation);

            _finalByOriginal[projectCompilation]
                = final;

            return final;
        }

        private ProjectCompilation Rebuilt(
            ProjectCompilation projectCompilation)
        {
            var cSharpCompilation
                = WithRepointedInSetReferences(
                    WithRewrittenTrees(
                        projectCompilation,
                        _rewrittenTextByPath),
                    projectCompilation);

            if (ReferenceEquals(
                cSharpCompilation,
                projectCompilation
                    .Compilation))
            {
                return projectCompilation;
            }

            // Not a `with` copy: the lazy tree index must be rebuilt from the folded compilation.
            return new ProjectCompilation(
                cSharpCompilation,
                projectCompilation
                    .Project,
                projectCompilation
                    .TargetFramework)
            {
                ReferencesAreApproximate = projectCompilation.ReferencesAreApproximate,
            };
        }

        private CSharpCompilation WithRepointedInSetReferences(
            CSharpCompilation cSharpCompilation,
            ProjectCompilation projectCompilation)
        {
            // The original compilation's references: folding never changes them, and the map
            // is keyed by the peer compilations they snapshot.
            foreach (var metadataReference in projectCompilation
                .Compilation
                .References)
            {
                cSharpCompilation
                    = WithRepointedInSetReference(
                        cSharpCompilation,
                        metadataReference);
            }

            return cSharpCompilation;
        }

        private CSharpCompilation WithRepointedInSetReference(
            CSharpCompilation cSharpCompilation,
            MetadataReference metadataReference)
        {
            if (metadataReference is not CompilationReference compilationReference)
            {
                return cSharpCompilation;
            }

            if (!_inSetByCompilation
                .TryGetValue(
                    compilationReference
                        .Compilation,
                    out var peer))
            {
                return cSharpCompilation;
            }

            var finalPeer
                = Final(
                    peer);

            if (ReferenceEquals(
                finalPeer,
                peer))
            {
                return cSharpCompilation;
            }

            return cSharpCompilation
                .ReplaceReference(
                    compilationReference,
                    finalPeer
                        .Compilation
                        .ToMetadataReference(
                            compilationReference
                                .Properties
                                .Aliases,
                            compilationReference
                                .Properties
                                .EmbedInteropTypes));
        }
    }
}

/// <summary>
/// The outcome of <see cref="ProjectLoader.Load"/>: a model whenever at least one project
/// loaded, null when no project was found for the formatted files.
/// </summary>
public sealed record LoadResult(
    WorkspaceModel? Model)
{
    public static readonly LoadResult FileOnly
        = new(
            Model: null);
}
