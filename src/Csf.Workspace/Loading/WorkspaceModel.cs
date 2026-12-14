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
    // The synthetic-path prefix under which AllFileEntries emits one project-SHAPE entry per
    // (project, TFM) compilation. It cannot collide with a real source path (those are .cs files)
    // because of the `::` segment, so the shape entries never alias or dedupe against a file entry.
    private const string ShapeEntryPathPrefix
        = "::csf-project-shape::";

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
        => LoadOutcomes
            ?? Array.Empty<ProjectLoadOutcome>();

    /// <summary>
    /// Every loaded file as a (path, source) pair, deduplicated across multi-TFM
    /// compilations (a file shared by two projects appears once), PLUS one synthetic
    /// project-SHAPE entry per (project, TFM) compilation. Used by
    /// <see cref="Csf.Workspace.WorkspaceFingerprint"/> to hash the active workspace
    /// for cache-key invalidation.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Iterates each compilation's <see cref="CSharpCompilation.SyntaxTrees"/>, so the
    /// SDK-pre-emitted generated trees the loader folds into the compilation (#150) are
    /// hashed here automatically — keyed by their real <c>obj/.../generated/**</c> path,
    /// deduplicated like any other tree. A regenerated generated file therefore changes
    /// the fingerprint with no extra work at this call site.
    /// </para>
    /// <para>
    /// The file entries alone do NOT distinguish a single-TFM <c>net9.0</c> environment from a
    /// multi-TFM environment whose sibling TFM resolved to APPROXIMATE host-fallback references:
    /// both parse the same file bytes (the deduped <c>(path, source)</c> pairs are identical), yet
    /// the nullable-sensitive removal rules produce DIFFERENT output across them (the floor keeps a
    /// <c>!</c> the accurate environment strips — spec § 6). The per-(project, TFM) shape entry
    /// folds the project's TFM set + each TFM's reference fidelity
    /// (<see cref="ProjectCompilation.ReferencesAreApproximate"/>) into the fingerprint, so the two
    /// environments hash to DIFFERENT values and the on-disk cache cannot serve one's output for
    /// the other (Finding 1). A single-TFM accurate project's shape is a stable function of its TFM
    /// moniker, so its fingerprint is byte-stable across runs.
    /// </para>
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
            AppendProjectShapeEntry(
                entries,
                projectCompilation);

            foreach (var syntaxTree in projectCompilation
                    .Compilation
                    .SyntaxTrees)
            {
                if (seenPaths.Add(syntaxTree.FilePath))
                {
                    entries
                        .Add(
                            new WorkspaceFingerprint.FileEntry(
                                Path: syntaxTree.FilePath,
                                Source: syntaxTree
                                    .GetText()
                                    .ToString()));
                }
            }
        }

        return entries;
    }

    // Appends the project-SHAPE entry for one (project, TFM) compilation: a synthetic FileEntry
    // whose path keys the (project file, TFM moniker) pair and whose source encodes the TFM's
    // reference fidelity. Folding these in makes the fingerprint capture the project's TFM SET and
    // per-TFM accuracy — so a single-TFM-net9 environment and a multi-TFM-with-host-fallback
    // environment over the same file bytes hash differently (Finding 1). The path uses the
    // ShapeEntryPathPrefix sentinel so it can never collide with a real .cs file path.
    private static void AppendProjectShapeEntry(
        List<WorkspaceFingerprint.FileEntry> entries,
        ProjectCompilation projectCompilation)
        => entries
            .Add(
                new WorkspaceFingerprint.FileEntry(
                    Path: $"{ShapeEntryPathPrefix}{projectCompilation
                        .Project
                        .ProjectFilePath}::{projectCompilation
                        .TargetFramework
                        .Moniker}",
                    Source: projectCompilation
                        .ReferencesAreApproximate
                        ? "approximate"
                        : "accurate"));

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
        => EveryOwnerAllows(
            filePath,
            project =>
                project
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
                        projectCompilation =>
                            string
                                .Equals(
                                    projectCompilation
                                        .Project
                                        .ProjectFilePath,
                                    owner.ProjectFilePath,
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
                = LazyInitializer
                    .EnsureInitialized(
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
                pair => pair.Key,
                pair => (IReadOnlyList<ProjectFile>)pair.Value,
                StringComparer.Ordinal);
    }

    private static string Normalize(
        string path)
        => Path
            .GetFullPath(
                path);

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
            = LazyInitializer
                .EnsureInitialized(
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
            foreach (var syntaxTree in projectCompilation
                    .Compilation
                    .SyntaxTrees)
            {
                if (!lists
                    .TryGetValue(
                        syntaxTree.FilePath,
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
    /// A copy of this workspace whose compilations carry <paramref name="rewrittenTextByPath"/>'s
    /// files with their NEW text — every other tree, reference, and per-TFM parse option is kept
    /// (each rewritten tree is re-parsed via <see cref="SyntaxTree.WithChangedText"/>, so it
    /// inherits its own compilation's options and path). Returns <c>this</c> when there is
    /// nothing to fold.
    /// </summary>
    /// <remarks>
    /// <para>
    /// #283: the whole-set parameter reorder rewrites declarations in one file and their call
    /// sites in others, but the per-file semantic bind
    /// (<see cref="Csf.Workspace.SemanticModelProvider.ForSingleTree(SyntaxTree)"/>) swaps ONLY
    /// the file under format into the published compilation. Publishing the PRE-reorder model
    /// therefore bound post-reorder call sites against stale sibling declarations — the call
    /// failed to bind, nullable analysis never mapped the arguments, and the
    /// <c>redundant_null_forgiving</c> strip-diff stripped load-bearing <c>!</c>s against that
    /// broken compilation (the corpus <c>_state.Email!</c> regression). The pre-pass folds its
    /// rewrites through this method before the model is published, so every per-file model
    /// binds against a consistently POST-reorder workspace.
    /// </para>
    /// <para>
    /// #288: replacing trees within each compilation is NOT enough across projects. An in-set
    /// project reference is a <see cref="CompilationReference"/> snapshotted at load time
    /// (<c>ProjectLoader.AddProjectReference</c> calls <c>ToMetadataReference()</c> on the
    /// peer's compilation OBJECT), so a referrer of a rewritten peer kept binding against the
    /// peer's PRE-reorder declarations while its own call sites were already POST-reorder —
    /// exactly those call sites errored, the semantic rules took their conservative paths, and
    /// a second run (with no reorder to fold) produced different output. The fold therefore
    /// rebuilds the rewritten files' REVERSE CONE over the in-set project-reference graph,
    /// re-pointing every rebuilt project's in-set references at the rebuilt peers.
    /// </para>
    /// </remarks>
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

        // A NEW model (not a record `with` copy): the lazy per-path indexes must be rebuilt
        // from the folded compilations, not cloned pointing at the replaced trees.
        return new WorkspaceModel(
            Compilations: Compilations
                .Select(
                    reverseConeFold.Final)
                .ToList(),
            DeclaredProjects: DeclaredProjects,
            FormattingScope: FormattingScope,
            HasGeneratedTrees: HasGeneratedTrees,
            LoadOutcomes: LoadOutcomes,
            Universe: Universe);
    }

    // One (project, TFM) compilation with every rewritten file's tree swapped for a re-parse
    // of its new text. Files the compilation does not parse are skipped; an untouched
    // compilation is returned as the SAME instance so callers can detect no-ops by reference.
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

            // SourceText.From's default (null) encoding is fine here: these compilations are
            // only ever BOUND for diagnostics, never emitted, so no encoding is required.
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

    // Rebuilds the rewritten files' reverse cone over the in-set project-reference graph,
    // bottom-up with memoisation (project references are acyclic): a project is rebuilt iff
    // it parses a rewritten file OR any in-set compilation it references was rebuilt. Every
    // other project keeps its ORIGINAL ProjectCompilation object — the pre-pass fold is on
    // the hot path, and a rebuilt compilation forfeits its warm Roslyn caches. An in-set
    // reference is recognised by REFERENCE identity of CompilationReference.Compilation
    // against the pre-fold compilation objects; each (project, TFM) compilation is a distinct
    // object, so multi-TFM peers pair up automatically.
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
            if (_finalByOriginal.TryGetValue(projectCompilation, out var final))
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
                projectCompilation.Compilation))
            {
                return projectCompilation;
            }

            // A NEW ProjectCompilation (not a record `with` copy) so its lazy path->tree
            // index is rebuilt from the folded compilation.
            return new ProjectCompilation(
                cSharpCompilation,
                projectCompilation.Project,
                projectCompilation.TargetFramework)
            {
                ReferencesAreApproximate
                    = projectCompilation.ReferencesAreApproximate,
            };
        }

        private CSharpCompilation WithRepointedInSetReferences(
            CSharpCompilation cSharpCompilation,
            ProjectCompilation projectCompilation)
        {
            // Enumerate the ORIGINAL reference objects: tree folding never changes them, and
            // the in-set map is keyed by the pre-fold peer compilation objects they snapshot.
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
                    compilationReference.Compilation,
                    out var peer))
            {
                return cSharpCompilation;
            }

            var finalPeer
                = Final(
                    peer);

            if (ReferenceEquals(finalPeer, peer))
            {
                return cSharpCompilation;
            }

            // Carry the old snapshot's reference properties over (the loader creates these
            // with ToMetadataReference() defaults, but aliases / interop flags must survive
            // if a future loader ever sets them).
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
