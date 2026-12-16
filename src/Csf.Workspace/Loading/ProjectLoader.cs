using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using CompilationCache = System.Collections.Concurrent.ConcurrentDictionary<(string ProjectFilePath, string Moniker), Microsoft.CodeAnalysis.CSharp.CSharpCompilation>;

namespace Csf.Workspace.Loading;

/// <summary>
/// Orchestrates project loading: locates the file universe, parses each project,
/// restores when stale, parses restore output, and builds one
/// <see cref="ProjectCompilation"/> per (project, target framework) pair —
/// matching MSBuild's compilation model so global usings, namespace imports, and
/// conditional defines do not cross project boundaries.
/// <para>
/// The loader degrades PER PROJECT, never all-or-nothing. It loads every project it
/// can and classifies each one's <see cref="ProjectSoundness"/>: a project that
/// parses, restores, and resolves every reference is <see cref="ProjectSoundness.Sound"/>;
/// one that builds a compilation but leaves a reference unresolved is
/// <see cref="ProjectSoundness.Degraded"/>; one that cannot be parsed or has no restore
/// output is <see cref="ProjectSoundness.Failed"/>. A <see cref="WorkspaceModel"/> is
/// always produced from whatever loaded, with every attempted project recorded in
/// <see cref="WorkspaceModel.LoadOutcomes"/>. Only a TOTAL absence of loadable projects
/// (no project encloses the formatted files) returns <see cref="LoadResult.FileOnly"/>
/// with a null <see cref="LoadResult.Model"/>. Per-file rules get rich per-project
/// models wherever a project loaded (and self-protect via their own vetoes on a
/// degraded model's errors); whole-set reorder self-limits to the sound set. This
/// class never throws.
/// </para>
/// </summary>
public static class ProjectLoader
{
    // CSF_DEBUG_REFS=1 prints each reference that fails to resolve (the specific package DLL or
    // project reference behind a project's "did not resolve" degradation) to stderr — for debugging
    // workspace soundness. Off by default (no output).
    private static readonly bool DebugReferences
        = string
            .Equals(
                Environment
                    .GetEnvironmentVariable(
                        "CSF_DEBUG_REFS"),
                "1",
                StringComparison.Ordinal);

    // Microsoft.NET.Sdk's base implicit `global using` set — the fallback used by
    // ImplicitGlobalUsingsTree when the project's actual generated file is absent.
    private static readonly string[] SdkImplicitUsings =
    [
        "System",
        "System.Collections.Generic",
        "System.IO",
        "System.Linq",
        "System.Net.Http",
        "System.Threading",
        "System.Threading.Tasks",
    ];

    /// <summary>
    /// Returns <paramref name="dllPaths"/> deduplicated by simple assembly name
    /// (the filename stem, case-insensitive). The first occurrence of each name
    /// wins; later occurrences are dropped. Callers compose the input list so
    /// the preferred copy comes first — ref-pack BCL before package facades.
    /// </summary>
    /// <remarks>
    /// A NuGet package may ship a netstandard1.x or netstandard2.0 facade DLL
    /// with the same simple name as a .NET 9 ref-pack DLL (e.g.
    /// <c>System.Runtime.dll</c>). Passing both to <see cref="Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create"/>
    /// produces CS0518 / CS0433 type-ambiguity errors and corrupts the symbol model.
    /// </remarks>
    public static List<string> DeduplicateBySimpleAssemblyName(
        IReadOnlyList<string> dllPaths)
    {
        HashSet<string> seenSimpleNames
            = new(
                StringComparer.OrdinalIgnoreCase);

        List<string> deduped
            = new();

        foreach (string dllPath in dllPaths)
        {
            if (seenSimpleNames.Add(Path.GetFileNameWithoutExtension(dllPath)))
            {
                deduped
                    .Add(
                        dllPath);
            }
        }

        return deduped;
    }

    /// <summary>
    /// The compiled assembly of an external (out-of-set) project, found in its
    /// <c>bin/</c> build output for <paramref name="targetFramework"/> — or
    /// <c>null</c> when the project has no matching build output.
    /// </summary>
    /// <remarks>
    /// Without MSBuild evaluation the assembly name is unknown; the SDK default is
    /// the project file name. The DLL is sought at
    /// <c>bin/**/{tfm}/{projectName}.dll</c>; a <c>Debug</c> path is preferred over
    /// <c>Release</c> when both exist.
    /// </remarks>
    public static string? ExternalProjectReferenceAssembly(
        string projectPath,
        TargetFramework targetFramework)
    {
        var binDirectory
            = Path
                .Combine(
                    Path
                        .GetDirectoryName(
                            Path
                                .GetFullPath(
                                    projectPath))!,
                    "bin");

        if (!Directory
            .Exists(
                binDirectory))
        {
            return null;
        }

        var assemblyFileName
            = Path.GetFileNameWithoutExtension(projectPath) + ".dll";

        return Directory
            .EnumerateFiles(
                binDirectory,
                assemblyFileName,
                SearchOption.AllDirectories)
            .Where(dll => TfmDirectoryMatches(dll, targetFramework))
            .OrderByDescending(
                dll =>
                    dll
                        .Contains(
                            $"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}",
                            StringComparison.Ordinal))
            .Select(
                Path.GetFullPath)
            .FirstOrDefault();
    }

    // The generated `.cs` files on disk for one (project, TFM), from a SINGLE config.
    // A dual-config build leaves the SAME generated hint under both obj/Debug/<tfm>/
    // generated/** and obj/Release/<tfm>/generated/**; parsing both would add the same
    // generated type twice → CS0101/CS0111. So we pick ONE config — Debug if any Debug
    // generated file exists, else the other config present — mirroring the Debug-then-
    // pick-one idiom of GeneratedGlobalUsingsFile / ExternalProjectReferenceAssembly.
    // Sorted by path (Ordinal) for a deterministic load order, since EnumerateFiles'
    // order is unspecified. Internal so Task 2's cache fingerprint and the loader tests
    // reuse the exact same file set.
    internal static IReadOnlyList<string> GeneratedSourceFiles(
        LoadedProject loadedProject,
        TargetFramework targetFramework,
        IReadOnlySet<string>? liveGenerators = null)
    {
        var objDirectory
            = Path
                .Combine(
                    Path
                        .GetDirectoryName(
                            loadedProject
                                .Project
                                .ProjectFilePath)!,
                    "obj");

        if (!Directory
            .Exists(
                objDirectory))
        {
            return [];
        }

        var generatedFiles
            = Directory
                .EnumerateFiles(
                    objDirectory,
                    "*.cs",
                    SearchOption.AllDirectories)
                .Where(
                    IsUnderGeneratedDirectory)
                .Where(
                    file =>
                        GeneratedSourceFileMatchesTfm(
                            file,
                            targetFramework))
                .ToList();

        var debugGeneratedFiles
            = generatedFiles
                .Where(
                    IsDebugConfigPath)
                .ToList();

        var chosenFiles
            = debugGeneratedFiles.Count > 0
                ? debugGeneratedFiles
                : generatedFiles;

        if (liveGenerators is not null)
        {
            chosenFiles
                = FromLiveGenerators(
                    chosenFiles,
                    liveGenerators,
                    loadedProject);
        }

        return chosenFiles
            .OrderBy(
                file => file,
                StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsUnderGeneratedDirectory(
        string file)
        => file
            .Contains(
                $"{Path.DirectorySeparatorChar}generated{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal);

    // A generated file lives at obj/<config>/<tfm>/generated/<gen-asm>/<gen>/<hint>.cs —
    // the <tfm> directory is the GRANDPARENT (or higher) of the file, not its immediate
    // parent, so the parent-only TfmDirectoryMatches (which fits GlobalUsings.g.cs and
    // build-output DLLs that sit directly under <tfm>/) does not apply. Match the TFM as
    // a path SEGMENT instead, accepting the moniker or its RID-stripped base. The caller
    // (GeneratedSourceFiles) anchors on `/generated/` via IsUnderGeneratedDirectory before
    // this runs, which keeps a stray <tfm> segment elsewhere in obj/ from matching here.
    private static bool GeneratedSourceFileMatchesTfm(
        string file,
        TargetFramework targetFramework)
    {
        var segments
            = file
                .Split(
                    Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar);

        return segments
            .Contains(
                targetFramework.Moniker)
            || segments
                .Contains(
                    targetFramework.BaseMoniker);
    }

    // True when `file` sits under a `Debug` config directory (obj/.../Debug/...),
    // matching the `{sep}Debug{sep}` segment the SDK writes. Mirrors the
    // Debug-preference idiom of GeneratedGlobalUsingsFile / ExternalProjectReferenceAssembly.
    private static bool IsDebugConfigPath(
        string file)
        => file
            .Contains(
                $"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal);

    // Only the files of generators that run when the project builds. A folder under
    // generated/ from any other generator is what a package the project no longer
    // references left behind: declarations the build no longer has, which bound names for
    // csf and let it remove a using the build needs (audit GEN, 2026-12-13). What is left
    // out is said once per run and project.
    private static List<string> FromLiveGenerators(
        List<string> generatedFiles,
        IReadOnlySet<string> liveGenerators,
        LoadedProject loadedProject)
    {
        List<string> kept
            = new();

        SortedSet<string> leftOut
            = new(
                StringComparer.Ordinal);

        foreach (var file in generatedFiles)
        {
            var generator
                = GeneratorOf(
                    file);

            if (liveGenerators.Contains(generator))
            {
                kept
                    .Add(
                        file);
            }
            else
            {
                leftOut
                    .Add(
                        generator);
            }
        }

        if (leftOut.Count > 0)
        {
            var projectFileName
                = Path
                    .GetFileName(
                        loadedProject
                            .Project
                            .ProjectFilePath);

            var generators
                = string
                    .Join(
                        ", ",
                        leftOut);

            SayOnce(
                $"generators:{loadedProject.Project.ProjectFilePath}:{generators}",
                $"csf: the generated files of {projectFileName} from {generators} are left out: the project no longer references {(leftOut.Count == 1 ? "this generator" : "these generators")}");
        }

        return kept;
    }

    // The generator assembly's name: the path segment after `generated` (the SDK writes
    // obj/<config>/<tfm>/generated/<generator assembly>/<generator type>/<hint>.cs).
    private static string GeneratorOf(
        string file)
    {
        var segments
            = file
                .Split(
                    Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar);

        var index
            = Array
                .IndexOf(
                    segments,
                    "generated");

        return index >= 0
            && index + 2 < segments.Length
            ? segments[index + 1]
            : "";
    }

    // One stderr line per run for a key, so a multi-targeting project says a thing once.
    private static void SayOnce(
        string key,
        string message)
    {
        if (RunScope.Active is { } runScope
            && !runScope
                .Said
                .TryAdd(
                    key,
                    0))
        {
            return;
        }

        Console
            .Error
            .WriteLine(
                message);
    }

    // Whether <paramref name="exception"/> is one a load, or locating its solution, fails with
    // when the disk or a file is not as expected; the run then formats without type information.
    internal static bool IsLoadFailure(
        Exception exception)
        => exception is IOException
            or NotSupportedException
            or System.Xml.XmlException
            or System.Text.Json.JsonException
            or UnauthorizedAccessException;

    /// <summary>
    /// Loads the workspace for <paramref name="formattingScope"/> and returns a
    /// <see cref="LoadResult"/>. Never throws.
    /// </summary>
    public static LoadResult Load(
        IReadOnlyList<string> formattingScope)
        => Guarded(
            () =>
                LoadCore(
                    formattingScope,
                    SolutionLocator
                        .Locate(
                            formattingScope)));

    /// <summary>
    /// Loads the workspace for <paramref name="formattingScope"/> whose solution the caller
    /// has located already (<see cref="SolutionLocator.Locate"/>), so that locating it, and
    /// what it says, happens once. Never throws.
    /// </summary>
    public static LoadResult Load(
        IReadOnlyList<string> formattingScope,
        SolutionScope solutionScope)
        => Guarded(() => LoadCore(formattingScope, solutionScope));

    private static LoadResult Guarded(
        Func<LoadResult> load)
    {
        try
        {
            return load();
        }
        catch (Exception exception)
        when (IsLoadFailure(exception))
        {
            // The last net under the whole load; it used to close in silence (audit RST).
            Console
                .Error
                .WriteLine(
                    $"csf: the workspace could not be loaded ({exception.Message}); files are formatted without type information");

            return LoadResult.FileOnly;
        }
    }

    private static LoadResult LoadCore(
        IReadOnlyList<string> formattingScope,
        SolutionScope solutionScope)
    {
        // The ONLY genuine file-only case: no project encloses the formatted files.
        // Every other problem (missing restore, an unresolved reference, a dangling
        // project reference) degrades a single project, not the whole run.
        if (solutionScope.ProjectPaths.Count == 0)
        {
            return LoadResult.FileOnly;
        }

        // Restore is best-effort: a failure surfaces as a project with no assets,
        // which LoadOneProject classifies Failed. We do not abort the whole run on
        // it — the rest of the workspace still loads and gets rich models.
        RestoreOnceIfAnyStale(
            solutionScope);

        // One `dotnet msbuild` process per global.json group evaluates every project it can
        // (MSBuildEvaluator.EvaluateAll); a project it leaves out is evaluated on its own below,
        // as before. On the reference corpus this is the loader's cost: 89 processes before.
        var batchEvaluation
            = MSBuildEvaluator
                .EvaluateAll(
                    solutionScope.ProjectPaths);

        // Load each project IN PARALLEL: every project's load is independent and dominated by a
        // `dotnet msbuild` subprocess evaluation (MSBuildEvaluator), so a sequential loop pays that
        // subprocess cost once per project, serially — the dominant cost on a large solution (the private
        // codebase: ~84 projects, ~110s of subprocess evals alone). Each project loads into its own
        // local lists (LoadOneProject only appends), and the per-index results are reassembled in the
        // ORIGINAL solution order below — preserving determinism (a file present in two projects must
        // resolve to the same compilation as before; WorkspaceModel keys on Compilations order).
        var perProjectResults
            = new (List<LoadedProject> Loaded, List<ProjectLoadOutcome> Failures)[solutionScope.ProjectPaths.Count];

        Parallel
            .For(
                0,
                solutionScope
                    .ProjectPaths
                    .Count,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = Environment.ProcessorCount
                },
                index =>
                    {
                        List<LoadedProject> localLoaded
                            = new();

                        List<ProjectLoadOutcome> localFailures
                            = new();

                        LoadOneProject(
                            batchEvaluation.Evaluations,
                            localFailures,
                            localLoaded,
                            solutionScope
                                .ProjectPaths[index]);

                        perProjectResults[index]
                            = (
                                localLoaded,
                                localFailures);
                    });

        List<LoadedProject> loadedProjects
            = new();

        List<ProjectLoadOutcome> failures
            = new();

        foreach (var (localLoaded, localFailures) in perProjectResults)
        {
            loadedProjects
                .AddRange(
                    localLoaded);

            failures
                .AddRange(
                    localFailures);
        }

        // Nothing loaded at all — fall back to file-only (BCL models, no reorder),
        // exactly as the no-project case above.
        if (loadedProjects.Count == 0)
        {
            return LoadResult.FileOnly;
        }

        return new LoadResult(
            BuildModel(
                failures,
                formattingScope,
                loadedProjects));
    }

    // Runs `dotnet restore` once for the whole solution, IF any project's assets
    // file is missing or older than its governing inputs — falling back to
    // per-project restores when the solution-level restore fails. Restore is
    // BEST-EFFORT: a failed/never-run restore surfaces as a project with no assets,
    // which LoadOneProject classifies Failed (the rest of the workspace still loads).
    // A no-op restore — already up to date — does not bump the assets file's
    // mtime, so a per-project IsAssetsStale loop would re-fire the restore for
    // every already-fresh project. The up-front decision avoids that quadratic.
    private static void RestoreOnceIfAnyStale(
        SolutionScope solutionScope)
    {
        if (!AnyAssetsStale(
            solutionScope.ProjectPaths))
        {
            return;
        }

        var restoreTarget
            = solutionScope
                .SolutionPath
                ?? solutionScope
                    .ProjectPaths[0];

        var restoreResult
            = RestoreInvoker
                .Restore(
                    restoreTarget);

        if (restoreResult.Succeeded)
        {
            // The target's restore reaches its own graph only: the projects a solution lists,
            // or the first project and its references. A second root with no solution above
            // (audit NST, 2026-12-13: a nested repository's project sorted first and the outer
            // project was never restored, so it formatted without type information and the
            // reorder was limited), or a consumer the repository scan found elsewhere, gets its
            // own restore if it still needs one.
            RestoreStaleProjectsIndividually(
                solutionScope.ProjectPaths);

            return;
        }

        // The solution-level restore can fail for a reason no individual project
        // shares: the resolved SDK may not understand the solution FILE itself —
        // e.g. `.slnx` under a global.json pinning an SDK older than 9.0.200 fails
        // with MSB4068 before looking at any project — which would otherwise leave
        // EVERY project assets-less (all Failed) and silently degrade the whole
        // workspace to file-only. Only a solution target warrants the fallback;
        // when the target was already a lone project, retrying it would just fail
        // the same way.
        if (solutionScope
                .SolutionPath is null)
        {
            SayRestoreFailed(
                restoreTarget,
                restoreResult);

            return;
        }

        RestoreStaleProjectsIndividually(
            solutionScope.ProjectPaths);
    }

    private static bool AnyAssetsStale(
        IReadOnlyList<string> projectPaths)
    {
        foreach (string projectPath in projectPaths)
        {
            if (RestoreInvoker.IsAssetsStale(projectPath))
            {
                return true;
            }
        }

        return false;
    }

    // Restores each still-stale project individually, in parallel: what the target's
    // restore did not reach, and every project when a solution-level restore failed.
    // Per-project `dotnet restore <csproj>` works on any SDK (no solution-format parsing
    // involved) and restores transitive ProjectReferences; NuGet handles concurrent
    // restores safely. Still BEST-EFFORT: an individual failure surfaces as that project
    // classifying Failed, exactly as above. Each assets file's time is read afresh: the
    // run's cache saw it before the target's restore, which may just have written it.
    private static void RestoreStaleProjectsIndividually(
        IReadOnlyList<string> projectPaths)
    {
        var staleProjectPaths
            = projectPaths
                .Where(
                    RestoreInvoker.IsAssetsStaleNow)
                .ToList();

        ConcurrentDictionary<string, RestoreResult> failedRestores
            = new(
                StringComparer.Ordinal);

        Parallel
            .ForEach(
                staleProjectPaths,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = Environment.ProcessorCount
                },
                projectPath =>
                    {
                        var restoreResult
                            = RestoreInvoker
                                .Restore(
                                    projectPath);

                        if (!restoreResult
                            .Succeeded)
                        {
                            failedRestores[projectPath]
                                = restoreResult;
                        }
                    });

        foreach (var projectPath in failedRestores
                .Keys
                .Order(
                    StringComparer.Ordinal))
        {
            SayRestoreFailed(
                projectPath,
                failedRestores[projectPath]);
        }
    }

    // One line on stderr per failed restore, beside the evaluation and reference messages.
    // Before this a failed restore was silent: the project it left without restore output
    // formatted without type information, one it left restored with errors went without
    // the parameter reorder, and nothing said why (audit RST, 2026-12-13).
    private static void SayRestoreFailed(
        string targetPath,
        RestoreResult restoreResult)
        => Console
            .Error
            .WriteLine(
                $"csf: dotnet restore of {Path
                    .GetFileName(
                        targetPath)} failed (exit {restoreResult.ExitCode}): {restoreResult.FirstError ?? "no output"}");

    // Attempts to load one project's (parsed .csproj + restored assets) pair. Never
    // fatal: a project that cannot be loaded is classified Failed and appended to
    // `failures` rather than aborting the whole run, so the rest of the workspace
    // still loads. A Failed project carries no compilation, but DOES appear in the
    // outcomes (and so in DeclaredProjects) so version gates can still read its
    // declared C# version.
    //
    // Failure modes:
    //  - .csproj does not parse (malformed XML / unreadable): no ProjectFile can be
    //    built, so the project contributes nothing — neither a LoadedProject nor an
    //    outcome (there is no ProjectFile to attach).
    //  - restore produced no assets (restore failed or never ran), or the assets
    //    file does not parse: the .csproj parsed, so a Failed outcome is recorded
    //    with the parsed ProjectFile.
    private static void LoadOneProject(
        IReadOnlyDictionary<string, ProjectEvaluation> batchEvaluations,
        List<ProjectLoadOutcome> failures,
        List<LoadedProject> loadedProjects,
        string projectPath)
    {
        ProjectFile shallowProjectFile;

        try
        {
            shallowProjectFile
                = ProjectFile
                    .Parse(
                        projectPath);
        }
        catch (Exception exception)
        when (exception is IOException
            or System.Xml.XmlException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            // No ProjectFile to attach to an outcome — the project drops out of the
            // workspace entirely (the most graceful degradation possible without a
            // parsed project to describe), and says so: before this a malformed project
            // vanished without a word (audit RST, 2026-12-13).
            Console
                .Error
                .WriteLine(
                    $"csf: {Path
                        .GetFileName(
                            projectPath)} could not be read ({exception.Message}); its files are formatted without type information");

            return;
        }

        // PREFER full MSBuild evaluation (the §2 primary path): build the project model from
        // the SDK's own evaluation — conditions, imports and $() expansions all resolved — so
        // csf's view of the TFMs, per-TFM DefineConstants, Compile set, and ProjectReferences
        // matches the real build (#237/#240/#245/#246). On evaluation failure (no SDK, a bad
        // global.json, a timeout) fall back to the shallow parse — exactly today's behavior
        // (§3). The shallow parse above is always done: it is the fallback AND the source of
        // the <InternalsVisibleTo> grants evaluation does not request.
        var projectFile
            = EvaluatedOrShallowProjectFile(
                batchEvaluations,
                projectPath,
                shallowProjectFile);

        var assetsPath
            = RestoreInvoker
                .AssetsPathFor(
                    projectPath);

        AssetsFile assetsFile;

        try
        {
            if (!File
                .Exists(
                    assetsPath))
            {
                failures
                    .Add(
                        FailedOutcome(
                            $"no restore output for {Path
                                .GetFileName(
                                    projectPath)}",
                            projectFile));

                return;
            }

            var timestamp
                = WorkspacePhaseTimers.Now();

            assetsFile
                = AssetsFile
                    .Parse(
                        assetsPath);

            WorkspacePhaseTimers
                .Add(
                    WorkspacePhase.AssetsParse,
                    timestamp);
        }
        catch (Exception exception)
        when (exception is IOException
            or System.Text.Json.JsonException
            or UnauthorizedAccessException)
        {
            failures
                .Add(
                    FailedOutcome(
                        $"could not read restore output for {Path
                            .GetFileName(
                                projectPath)}",
                        projectFile));

            return;
        }

        loadedProjects
            .Add(
                new LoadedProject(
                    assetsFile,
                    projectFile));
    }

    // The project model from full MSBuild evaluation when it succeeds, else the shallow parse
    // (§3 fallback). Evaluation is the §2 primary path; <paramref name="shallowProjectFile"/>
    // both backs the fallback and supplies the <InternalsVisibleTo> grants evaluation does not
    // request (carried onto the evaluated model so IVT synthesis keeps working). The decision
    // is deterministic per environment (same SDK/global.json for daemon and CLI) ONLY when the
    // evaluation subprocess itself behaves deterministically — a TRANSIENT failure (a timeout
    // under load, a spawn error) silently swaps this project's model for the shallow parse in
    // that one run, whose TFM/DefineConstants/Compile picture can differ and flow into every
    // downstream decision (reorder gate verdicts, version gates). The fallback therefore
    // announces itself on stderr: an environment where it fires PERSISTENTLY (no SDK) sees a
    // stable per-run set of lines, while a line that appears in one run and not the next is
    // exactly the run-to-run divergence signature (#300) made visible.
    private static ProjectFile EvaluatedOrShallowProjectFile(
        IReadOnlyDictionary<string, ProjectEvaluation> batchEvaluations,
        string projectPath,
        ProjectFile shallowProjectFile)
    {
        if (batchEvaluations
            .TryGetValue(
                Path
                    .GetFullPath(
                        projectPath),
                out var batchedEvaluation))
        {
            return ProjectFile
                .FromEvaluation(
                    shallowProjectFile.InternalsVisibleToAssemblies,
                    batchedEvaluation);
        }

        var evaluationResult
            = MSBuildEvaluator
                .Evaluate(
                    projectPath);

        if (evaluationResult
                .Evaluation is not { } projectEvaluation)
        {
            Console
                .Error
                .WriteLine(
                    $"csf: msbuild evaluation of {Path
                        .GetFileName(
                            projectPath)} failed ({evaluationResult
                        .FailureReason}); using the shallow project parse for this run");

            return shallowProjectFile;
        }

        return ProjectFile
            .FromEvaluation(
                shallowProjectFile.InternalsVisibleToAssemblies,
                projectEvaluation);
    }

    private static ProjectLoadOutcome FailedOutcome(
        string detail,
        ProjectFile projectFile)
        => new(
            projectFile,
            ProjectSoundness.Failed,
            detail);

    private static WorkspaceModel BuildModel(
        List<ProjectLoadOutcome> failures,
        IReadOnlyList<string> formattingScope,
        List<LoadedProject> loadedProjects)
    {
        var (
            buildLevels,
            cyclicProjectPaths)
            = BuildLevels(
                loadedProjects);

        var allProjects
            = buildLevels
                .SelectMany(level => level)
                .ToList();

        var universe
            = allProjects
                .SelectMany(
                    loadedProject =>
                        loadedProject
                            .Project
                            .CompileFiles)
                .Distinct(
                    StringComparer.Ordinal)
                .OrderBy(
                    file => file,
                    StringComparer.Ordinal)
                .ToList();

        var inSetByPath
            = allProjects
                .ToDictionary(
                    loadedProject =>
                        loadedProject
                            .Project
                            .ProjectFilePath,
                    StringComparer.Ordinal);

        // Build per-(project, TFM) compilations level-by-level. Within a
        // level, every project depends only on EARLIER levels, so they're
        // independent and built in parallel. The shared `alreadyBuilt` cache
        // is a CompilationCache (a ConcurrentDictionary); CompilationReference creation is
        // thread-safe; MetadataReferenceCache.Get is already documented
        // thread-safe. Cross-level dependencies are honoured by the outer
        // sequential loop.
        CompilationCache alreadyBuilt
            = new();

        ConcurrentBag<ProjectCompilation> projectCompilations
            = new();

        ConcurrentBag<ProjectLoadOutcome> builtOutcomes
            = new();

        foreach (var level in buildLevels)
        {
            Parallel
                .ForEach(
                    level,
                    loadedProject =>
                        BuildLevelEntry(
                            alreadyBuilt,
                            inSetByPath,
                            loadedProject,
                            builtOutcomes,
                            projectCompilations));
        }

        // Sort the output grouped by project path, and within a project NEWEST
        // RESOLVABLE TFM first, so the Compilations list is deterministic regardless
        // of which level a project landed in or which thread inside a level built it
        // first — and so SemanticModelProvider, which binds every file against the
        // FIRST compilation that contains it, picks the best-resolved TFM (#240).
        return new WorkspaceModel(
            projectCompilations
                .OrderBy(
                    projectCompilation =>
                        projectCompilation
                            .Project
                            .ProjectFilePath,
                    StringComparer.Ordinal)
                .ThenBy(
                    NotResolvableTfmRank)
                .ThenByDescending(
                    NetVersionOrZero)
                .ThenBy(
                    projectCompilation =>
                        projectCompilation
                            .TargetFramework
                            .Moniker,
                    StringComparer.Ordinal)
                .ToList(),
            formattingScope,
            universe,
            // Every parsed project — INCLUDING ones whose compilation could not be built
            // (multi-target with unresolvable netstandard/net4xx ref packs) — so version
            // gates can read a file's declared C# version even with no compilation.
            DeclaredProjects: allProjects
                .Select(loadedProject => loadedProject.Project)
                .ToList(),
            // Every attempted project's soundness: the Sound/Degraded outcomes from the
            // projects that built (builtOutcomes) plus the Failed outcomes that never
            // reached compilation (failures). A project in a non-trivial SCC (a genuine
            // reference cycle) is forced Degraded regardless of how its references happened
            // to resolve — a cycle member must never be Sound, or the reorder gate would
            // trust an unverifiable family. Sorted by project path for determinism.
            LoadOutcomes: AllOutcomes(
                builtOutcomes,
                cyclicProjectPaths,
                failures));
    }

    // The SCC-aware build levels for `loadedProjects`, plus the set of project paths that
    // belong to a NON-TRIVIAL strongly-connected component (a genuine reference cycle).
    //
    // The in-set dependency graph is collapsed into its strongly-connected components, and
    // the resulting condensation (the DAG of SCCs) is levelled by Kahn's algorithm: each
    // level depends only on EARLIER levels, so a project's in-set dependencies are always
    // built before it — EXCEPT the back-edge inside a non-trivial SCC, which links peers
    // in the SAME level. That one unavoidable case is exactly what marks a cycle member
    // Degraded (its not-yet-built peer's CompilationReference is absent, AddProjectReference
    // returns false), while every ACYCLIC project still builds in correct dependency order
    // and stays Sound. A cyclic project graph therefore no longer collapses the whole run
    // into one flat level (the old interim), and never feeds the reorder gate a family it
    // cannot verify (the whole SCC + its cone is non-Sound).
    private static (List<List<LoadedProject>> Levels, HashSet<string> CyclicProjectPaths) BuildLevels(
        List<LoadedProject> loadedProjects)
    {
        var byPath
            = loadedProjects
                .ToDictionary(
                    loadedProject =>
                        loadedProject
                            .Project
                            .ProjectFilePath,
                    StringComparer.Ordinal);

        var dependencyEdges
            = InSetDependencyEdges(
                byPath,
                loadedProjects);

        // Tarjan yields components in REVERSE topological order of the condensation, but
        // CondensationLevels re-derives a stable level order from the SCC edges, so the
        // emission order here does not affect the build order.
        var components
            = StronglyConnectedComponents(
                ProjectPathsOf(
                    loadedProjects),
                dependencyEdges);

        return (
            CondensationLevels(
                byPath,
                components,
                dependencyEdges),
            NonTrivialSccProjectPaths(
                components,
                dependencyEdges));
    }

    // The in-set "depends-on" adjacency: each project path mapped to the loaded projects it
    // directly references (out-of-set references are dropped — they resolve as metadata
    // references, not in-set edges, so they cannot form an in-set cycle). Every node gets an
    // entry (possibly empty) so downstream lookups never miss.
    private static Dictionary<string, List<string>> InSetDependencyEdges(
        Dictionary<string, LoadedProject> byPath,
        List<LoadedProject> loadedProjects)
    {
        Dictionary<string, List<string>> edges
            = new(
                StringComparer.Ordinal);

        foreach (var loadedProject in loadedProjects)
        {
            edges[loadedProject.Project.ProjectFilePath]
                = loadedProject
                    .Project
                    .ProjectReferencePaths
                    .Where(
                        byPath.ContainsKey)
                    .Distinct(
                        StringComparer.Ordinal)
                    .ToList();
        }

        return edges;
    }

    private static List<string> ProjectPathsOf(
        List<LoadedProject> loadedProjects)
        => loadedProjects
            .Select(
                loadedProject =>
                    loadedProject
                        .Project
                        .ProjectFilePath)
            .ToList();

    // The build levels of the condensation DAG, expanded back to LoadedProjects. Kahn's
    // algorithm runs over SCC nodes (not individual projects): an SCC's level is one past
    // the deepest SCC it depends on, and every member of an SCC shares that level. Each
    // returned level is the union of its SCCs' members, so projects in one level depend only
    // on earlier levels (modulo the intra-SCC back-edge, which is the cycle case). The DAG
    // is acyclic by construction — SCC collapsing removes every cycle — so Kahn always
    // drains completely.
    private static List<List<LoadedProject>> CondensationLevels(
        Dictionary<string, LoadedProject> byPath,
        List<List<string>> components,
        Dictionary<string, List<string>> dependencyEdges)
    {
        // Map every project path to the index of its component, so a project-level edge can
        // be lifted to a component-level edge.
        Dictionary<string, int> componentIndexByPath
            = new(
                StringComparer.Ordinal);

        for (
            var componentIndex = 0;
            componentIndex < components.Count;
            componentIndex++)
        {
            foreach (var path in components[componentIndex])
            {
                componentIndexByPath[path]
                    = componentIndex;
            }
        }

        var componentIndegree
            = new int[components.Count];

        var componentDependents
            = ComponentDependents(
                componentIndegree,
                componentIndexByPath,
                components,
                dependencyEdges);

        var currentComponents
            = Enumerable
                .Range(
                    0,
                    components.Count)
                .Where(
                    componentIndex =>
                        componentIndegree[componentIndex] == 0)
                .ToList();

        List<List<LoadedProject>> levels
            = new();

        while (currentComponents.Count > 0)
        {
            levels
                .Add(
                    currentComponents
                        .SelectMany(
                            componentIndex => components[componentIndex])
                        .Select(path => byPath[path])
                        .ToList());

            List<int> nextComponents
                = new();

            foreach (var componentIndex in currentComponents)
            {
                foreach (var dependentComponentIndex in componentDependents[componentIndex])
                {
                    if (--componentIndegree[dependentComponentIndex] == 0)
                    {
                        nextComponents
                            .Add(
                                dependentComponentIndex);
                    }
                }
            }

            currentComponents
                = nextComponents;
        }

        return levels;
    }

    // The condensation DAG's edges as a dependents-list per component, filling
    // <paramref name="componentIndegree"/> as a side effect. An edge Q -> P (Q depends on P)
    // between projects in DIFFERENT components becomes a condensation edge P's-component ->
    // Q's-component (so P's component is built first). Edges inside one component are the
    // cycle's own and are skipped. Duplicate cross-component edges are collapsed so a
    // component's indegree counts each predecessor once.
    private static List<List<int>> ComponentDependents(
        int[] componentIndegree,
        Dictionary<string, int> componentIndexByPath,
        List<List<string>> components,
        Dictionary<string, List<string>> dependencyEdges)
    {
        var dependents
            = Enumerable
                .Range(
                    0,
                    components.Count)
                .Select(_ => new List<int>())
                .ToList();

        HashSet<(int From, int To)> seenEdges
            = new();

        foreach (var (dependentPath, referencedPaths) in dependencyEdges)
        {
            foreach (var referencedPath in referencedPaths)
            {
                AddCondensationEdge(
                    componentIndegree,
                    componentIndexByPath[dependentPath],
                    dependents,
                    componentIndexByPath[referencedPath],
                    seenEdges);
            }
        }

        return dependents;
    }

    // Records a single condensation edge: the referenced component must build before the
    // dependent component, so the referenced component lists the dependent as a successor
    // and the dependent's indegree rises by one. Self-edges (both endpoints in the same
    // component — an intra-cycle reference) and duplicates are ignored.
    private static void AddCondensationEdge(
        int[] componentIndegree,
        int dependentComponentIndex,
        List<List<int>> dependents,
        int referencedComponentIndex,
        HashSet<(int From, int To)> seenEdges)
    {
        if (dependentComponentIndex == referencedComponentIndex)
        {
            return;
        }

        if (!seenEdges
            .Add(
                (
                    referencedComponentIndex,
                    dependentComponentIndex)))
        {
            return;
        }

        dependents[referencedComponentIndex]
            .Add(
                dependentComponentIndex);

        componentIndegree[dependentComponentIndex]++;
    }

    // The project paths belonging to a NON-TRIVIAL SCC — a genuine reference cycle. A
    // component of size > 1 is always a cycle. A singleton is a cycle only when the project
    // references ITSELF (a self-loop, e.g. a malformed ProjectReference to its own .csproj);
    // an ordinary singleton is an acyclic project and is excluded.
    private static HashSet<string> NonTrivialSccProjectPaths(
        List<List<string>> components,
        Dictionary<string, List<string>> dependencyEdges)
    {
        HashSet<string> cyclicProjectPaths
            = new(
                StringComparer.Ordinal);

        foreach (var component in components)
        {
            if (IsNonTrivialComponent(component, dependencyEdges))
            {
                cyclicProjectPaths
                    .UnionWith(
                        component);
            }
        }

        return cyclicProjectPaths;
    }

    private static bool IsNonTrivialComponent(
        List<string> component,
        Dictionary<string, List<string>> dependencyEdges)
        => component.Count > 1
            || ComponentHasSelfLoop(
                component,
                dependencyEdges);

    private static bool ComponentHasSelfLoop(
        List<string> component,
        Dictionary<string, List<string>> dependencyEdges)
    {
        var onlyPath
            = component[0];

        return dependencyEdges[onlyPath]
            .Contains(
                onlyPath);
    }

    // Builds every (project, TFM) compilation for one project and records its
    // per-project soundness outcome. The project is Degraded when ANY of its TFM
    // compilations had an unresolved reference (soundness is per-project, the
    // conservative choice for the reorder gate), else Sound.
    private static void BuildLevelEntry(
        CompilationCache alreadyBuilt,
        Dictionary<string, LoadedProject> inSetByPath,
        LoadedProject loadedProject,
        ConcurrentBag<ProjectLoadOutcome> outcomes,
        ConcurrentBag<ProjectCompilation> projectCompilations)
    {
        var everyTfmResolved
            = true;

        foreach (var targetFramework in OrderedTargetFrameworks(
                loadedProject.Project))
        {
            var (
                allResolved,
                cSharpCompilation,
                referencesAreApproximate)
                = BuildCompilation(
                    alreadyBuilt,
                    inSetByPath,
                    loadedProject,
                    targetFramework);

            everyTfmResolved
                &= allResolved;

            alreadyBuilt[(loadedProject.Project.ProjectFilePath, targetFramework.Moniker)]
                = cSharpCompilation;

            projectCompilations
                .Add(
                    new ProjectCompilation(
                        cSharpCompilation,
                        loadedProject.Project,
                        targetFramework)
                    {
                        ReferencesAreApproximate = referencesAreApproximate,
                    });
        }

        outcomes
            .Add(
                LoadedProjectOutcome(
                    everyTfmResolved,
                    loadedProject));
    }

    private static IEnumerable<TargetFramework> OrderedTargetFrameworks(
        ProjectFile projectFile)
        => projectFile
            .TargetFrameworks
            .OrderBy(
                targetFramework => targetFramework.Moniker,
                StringComparer.Ordinal);

    // Builds one (project, TFM) compilation and reports whether every expected
    // reference resolved (propagated from ReferencesFor). AllResolved == false ⇒
    // the project is Degraded for this TFM (any-TFM shortfall degrades the whole
    // project — soundness is per-project, see BuildLevelEntry).
    private static BuiltCompilation BuildCompilation(
        CompilationCache alreadyBuilt,
        Dictionary<string, LoadedProject> inSetByPath,
        LoadedProject loadedProject,
        TargetFramework targetFramework)
    {
        // The framework's own language version: Roslyn's default is its newest, under which a
        // project on an older version reads differently (C# 14 makes `field` in an accessor the
        // backing field), and every tree of one compilation must share the version.
        var cSharpParseOptions
            = new CSharpParseOptions(
                languageVersion: loadedProject
                    .Project
                    .LanguageVersionFor(
                        targetFramework))
                .WithPreprocessorSymbols(
                    PreprocessorSymbols
                        .For(
                            loadedProject
                                .Project
                                .DefineConstantsFor(
                                    targetFramework),
                            targetFramework));

        var treeParseTimestamp
            = WorkspacePhaseTimers.Now();

        var syntaxTrees
            = loadedProject
                .Project
                .CompileFiles
                .Where(
                    File.Exists)
                .Select(
                    file =>
                        CSharpSyntaxTree
                            .ParseText(
                                File
                                    .ReadAllText(
                                        file),
                                cSharpParseOptions,
                                file))
                .ToList();

        // <ImplicitUsings>enable</ImplicitUsings> makes the SDK emit a generated
        // GlobalUsings.g.cs (under obj/, which csf does not compile) whose `global
        // using`s every source file silently depends on. Reproduce it so a file
        // with no explicit using still binds — otherwise e.g. an unresolved
        // System.Linq chain gives its `var` receiver an error type, and the
        // reorder safety gate cannot see the call it should keep in sync (CS1503).
        if (loadedProject.Project.ImplicitUsingsEnabled)
        {
            syntaxTrees
                .Add(
                    ImplicitGlobalUsingsTree(
                        cSharpParseOptions,
                        loadedProject,
                        targetFramework));
        }

        // `<InternalsVisibleTo Include="X" />` items become
        // `[assembly: InternalsVisibleTo("X")]` attributes the SDK writes to a
        // generated obj/ AssemblyAttributes file at BUILD time — which csf never
        // compiles (same root cause as <ImplicitUsings> above: a generated obj/ file
        // outside our source view). Without the attribute, a CompilationReference to
        // this granting project grants internals to nobody, so a consuming test
        // project gets CS0122 on a legitimately-IVT-visible internal type and the
        // semantic rules misfire. Synthesize the attribute back, mirroring the
        // ImplicitGlobalUsingsTree synthesis directly above.
        if (GrantsInternalsVisibility(loadedProject))
        {
            syntaxTrees
                .Add(
                    InternalsVisibleToTree(
                        cSharpParseOptions,
                        loadedProject));
        }

        WorkspacePhaseTimers
            .Add(
                WorkspacePhase.TreeParse,
                treeParseTimestamp);

        var referenceResolveTimestamp
            = WorkspacePhaseTimers.Now();

        var (
            allResolved,
            references,
            referencesAreApproximate)
            = ReferencesFor(
                alreadyBuilt,
                inSetByPath,
                loadedProject,
                targetFramework);

        WorkspacePhaseTimers
            .Add(
                WorkspacePhase.ReferenceResolve,
                referenceResolveTimestamp);

        // Source-generated files the SDK already emitted (read-only semantic context;
        // never formatted), from the generators that still run for this project. After the
        // references: the reference pack's own generators are read from beside them.
        var generatedTreeTimestamp
            = WorkspacePhaseTimers.Now();

        syntaxTrees
            .AddRange(
                GeneratedSourceTrees(
                    cSharpParseOptions,
                    LiveGeneratorNames(
                        loadedProject,
                        references),
                    loadedProject,
                    targetFramework));

        WorkspacePhaseTimers
            .Add(
                WorkspacePhase.TreeParse,
                generatedTreeTimestamp);

        // The compilation is named as the build names the assembly, so an
        // [InternalsVisibleTo("X")] grant in a referenced project matches: the project's own
        // AssemblyName first (the evaluation's, or a literal element in the shallow parse),
        // then the assets file's project.restore.projectName, which is the PackageId when
        // the project sets one and named the compilation after the package (audit PKG,
        // 2026-12-13), then the file name, the SDK's default.
        var compilationCreateTimestamp
            = WorkspacePhaseTimers.Now();

        var cSharpCompilation
            = CSharpCompilation
                .Create(
                    assemblyName: loadedProject
                        .Project
                        .AssemblyName
                        ?? loadedProject
                            .Assets
                            .AssemblyName
                        ?? Path
                            .GetFileNameWithoutExtension(
                                loadedProject
                                    .Project
                                    .ProjectFilePath),
                    options: new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary,
                        nullableContextOptions: loadedProject
                            .Project
                            .NullableContextOptions),
                    references: references,
                    syntaxTrees: syntaxTrees);

        WorkspacePhaseTimers
            .Add(
                WorkspacePhase.CompilationCreate,
                compilationCreateTimestamp);

        return new BuiltCompilation(
            allResolved,
            cSharpCompilation,
            referencesAreApproximate);
    }

    // The SDK writes <ImplicitUsings>'s global usings to
    // obj/<config>/<tfm>/<AssemblyName>.GlobalUsings.g.cs at BUILD time (not
    // restore). When that file is on disk we parse it verbatim — faithful to the
    // project's real SDK type (Web/Worker add more) and any <Using> items. When it
    // is absent (a restored-but-unbuilt project) we synthesize the base-SDK set,
    // which covers the common library case.
    private static SyntaxTree ImplicitGlobalUsingsTree(
        CSharpParseOptions cSharpParseOptions,
        LoadedProject loadedProject,
        TargetFramework targetFramework)
    {
        var generatedFile
            = GeneratedGlobalUsingsFile(
                loadedProject,
                targetFramework);

        var source
            = generatedFile is not null
                ? File
                    .ReadAllText(
                        generatedFile)
                : string
                    .Concat(
                        SdkImplicitUsings
                            .Select(
                                @namespace =>
                                    $"global using global::{@namespace};\n"));

        return CSharpSyntaxTree
            .ParseText(
                source,
                cSharpParseOptions,
                path: generatedFile ?? "(csf implicit global usings).g.cs");
    }

    private static string? GeneratedGlobalUsingsFile(
        LoadedProject loadedProject,
        TargetFramework targetFramework)
    {
        var objDirectory
            = Path
                .Combine(
                    Path
                        .GetDirectoryName(
                            loadedProject
                                .Project
                                .ProjectFilePath)!,
                    "obj");

        if (!Directory
            .Exists(
                objDirectory))
        {
            return null;
        }

        return Directory
            .EnumerateFiles(
                objDirectory,
                "*.GlobalUsings.g.cs",
                SearchOption.AllDirectories)
            .Where(file => TfmDirectoryMatches(file, targetFramework))
            .OrderByDescending(
                file =>
                    file
                        .Contains(
                            $"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}",
                            StringComparison.Ordinal))
            .FirstOrDefault();
    }

    // True when the DLL's immediate parent directory is the TFM (or base TFM)
    // moniker — the SDK output layout bin/<Config>/<TFM>/.
    private static bool TfmDirectoryMatches(
        string dllPath,
        TargetFramework targetFramework)
    {
        var parentName
            = Path
                .GetFileName(
                    Path
                        .GetDirectoryName(
                            dllPath));

        return parentName == targetFramework.Moniker
            || parentName == targetFramework.BaseMoniker;
    }

    private static bool GrantsInternalsVisibility(
        LoadedProject loadedProject)
        => loadedProject.Project.InternalsVisibleToAssemblies.Count > 0;

    // Synthesizes the `[assembly: InternalsVisibleTo("X")]` attributes the SDK turns
    // each `<InternalsVisibleTo Include="X" />` item into. The SDK writes them to a
    // generated obj/<config>/<tfm>/<AssemblyName>.AssemblyAttributes.cs at BUILD time,
    // which csf does not compile (it builds from SOURCE and excludes obj/) — so this
    // synthesized tree is the only place the grant exists in csf's compilation. The
    // attribute is fully qualified so no `using System.Runtime.CompilerServices;` is
    // required, and one attribute is emitted per grant. This parallels
    // ImplicitGlobalUsingsTree: both reproduce a generated obj/ file csf can't see.
    private static SyntaxTree InternalsVisibleToTree(
        CSharpParseOptions cSharpParseOptions,
        LoadedProject loadedProject)
    {
        var source
            = string
                .Concat(
                    loadedProject
                        .Project
                        .InternalsVisibleToAssemblies
                        .Select(
                            assemblyName =>
                                $"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"{assemblyName}\")]\n"));

        return CSharpSyntaxTree
            .ParseText(
                source,
                cSharpParseOptions,
                path: "(csf internals visible to).g.cs");
    }

    // The reference set for one (project, TFM) compilation, plus whether EVERY
    // reference csf expected actually resolved. A shortfall — a package/ref-pack
    // DLL candidate absent from disk, or a ProjectReference that resolves to
    // nothing — leaves AllResolved false, which the caller turns into a Degraded
    // classification (positive proof of completeness only; absence ⇒ not Sound).
    private static ResolvedReferences ReferencesFor(
        CompilationCache alreadyBuilt,
        Dictionary<string, LoadedProject> inSetByPath,
        LoadedProject loadedProject,
        TargetFramework targetFramework)
    {
        List<string> dllCandidates
            = new();

        // The restored NETStandard.Library package folder, when this project's assets
        // include it (every netstandard2.0 project transitively depends on it). Handing it
        // to RefAssemblies lets a netstandard2.0 project resolve its REAL (unannotated)
        // reference facade from <folder>/build/netstandard2.0/ref instead of the host TPA —
        // flipping referencesAreApproximate false (#250). null for every other TFM, which
        // ignores it (netstandard2.1 resolves from the SDK pack; net{N} never consults it).
        var netStandardPackageFolder
            = loadedProject
                .Assets
                .ResolvePackageFolder(
                    "NETStandard.Library");

        // Ref-pack BCL first so it wins the dedup race against any NuGet facade
        // that ships a same-name netstandard DLL. referencesAreApproximate is true when
        // the BCL came from the host-runtime TPA fallback (net11's annotated BCL standing in
        // for the TFM's real facade) — recorded on the ProjectCompilation so the nullable-
        // sensitive removal rules gate conservatively (spec § 6).
        var bclRefAssemblies
            = FrameworkReferences
                .RefAssemblies(
                    out var referencesAreApproximate,
                    targetFramework,
                    netStandardPackageFolder);

        foreach (var refAssembly in bclRefAssemblies)
        {
            dllCandidates
                .Add(
                    refAssembly);
        }

        // Additional shared-framework ref packs the SDK resolved for this
        // (project, TFM). Microsoft.NET.Sdk.Web implies Microsoft.AspNetCore.App;
        // Microsoft.NET.Sdk.Worker implies Microsoft.Extensions.Hosting; an
        // explicit <FrameworkReference> in the project adds whatever it names.
        // Without these, IServiceCollection extensions, hosting builders, and
        // similar SDK-shipped types stay unresolved — every chained call into
        // them returns null SymbolInfo and the pre-pass leaves call sites
        // unrewritten while still reordering the declarations (whose own
        // compilations also need these ref packs).
        foreach (var frameworkReferenceUse in AdditionalFrameworkReferences(
                loadedProject,
                targetFramework))
        {
            foreach (var refAssembly in FrameworkReferences
                    .RefAssembliesFor(
                        frameworkReferenceUse,
                        targetFramework))
            {
                dllCandidates
                    .Add(
                        refAssembly);
            }
        }

        // Every assembly an installed shared-framework ref-pack ships for this TFM,
        // keyed by simple name. Built once: probing the SDK packs/ tree is cheap but
        // not free, so it is hoisted out of the per-package loop below.
        var sharedFrameworkByName
            = FrameworkReferences
                .SharedFrameworkAssembliesByName(
                    targetFramework);

        foreach (var assetsReference in loadedProject
                .Assets
                .References)
        {
            var packageReferencePath
                = PackageReferencePathOrNull(
                    assetsReference,
                    targetFramework);

            if (packageReferencePath is null)
            {
                continue;
            }

            dllCandidates
                .Add(
                    RefPackOrFacade(
                        packageReferencePath,
                        sharedFrameworkByName));
        }

        var resolvableCandidates
            = DeduplicateBySimpleAssemblyName(
                dllCandidates);

        var existingCandidates
            = resolvableCandidates
                .Where(
                    File.Exists)
                .ToList();

        // A package/ref-pack DLL csf expected (after dedup) that is not on disk is
        // a resolution shortfall — the compilation will be missing those types.
        var allResolved
            = existingCandidates.Count == resolvableCandidates.Count;

        foreach (var missing in resolvableCandidates
                .Except(
                    existingCandidates))
        {
            ReportUnresolvedReference(
                loadedProject,
                $"package DLL {missing}",
                targetFramework);
        }

        var references
            = existingCandidates
                .Select(
                    MetadataReferenceCache.Get)
                .ToList();

        foreach (var referencedProjectPath in TransitiveProjectReferences(
                inSetByPath,
                loadedProject))
        {
            var projectRefResolved
                = AddProjectReference(
                    alreadyBuilt,
                    inSetByPath,
                    referencedProjectPath,
                    references,
                    targetFramework);

            if (!projectRefResolved)
            {
                ReportUnresolvedReference(
                    loadedProject,
                    $"project ref {Path
                        .GetFileName(
                            referencedProjectPath)}",
                    targetFramework);
            }

            allResolved
                &= projectRefResolved;
        }

        return new ResolvedReferences(
            allResolved,
            references,
            referencesAreApproximate);
    }

    // The reference list a single (project, TFM) compilation compiles against:
    // BCL ref pack, the project's OWN NuGet assets (filtered to this TFM), then
    // each ProjectReference resolved as either a CompilationReference (in-set,
    // already built earlier in topological order) or a build-output metadata
    // reference (out-of-set). Per-project ownership of the reference set is the
    // correctness property the lumped FileSetCompilation lacked — it let one
    // project's global usings, NuGet refs, and namespace imports leak into
    // every other project at the same TFM.
    // Every shared-framework name (e.g. Microsoft.AspNetCore.App) declared
    // for THIS project at THIS TFM — explicitly via <FrameworkReference> or
    // implicitly via the SDK type (Microsoft.NET.Sdk.Web implies the AspNetCore
    // app ref). The default Microsoft.NETCore.App is filtered out: it's
    // already loaded via FrameworkReferences.RefAssemblies above.
    private static IEnumerable<string> AdditionalFrameworkReferences(
        LoadedProject loadedProject,
        TargetFramework targetFramework)
    {
        foreach (var frameworkReferenceUse in loadedProject
                .Assets
                .FrameworkReferences)
        {
            if (frameworkReferenceUse.TargetFramework != targetFramework)
            {
                continue;
            }

            if (frameworkReferenceUse.Name == "Microsoft.NETCore.App")
            {
                continue;
            }

            yield return frameworkReferenceUse.Name;
        }
    }

    private static string? PackageReferencePathOrNull(
        AssetsReference assetsReference,
        TargetFramework targetFramework)
    {
        if (assetsReference.TargetFramework != targetFramework)
        {
            return null;
        }

        return assetsReference
            .DllPath;
    }

    // Prefers the annotated shared-framework ref-pack DLL over a NuGet
    // <paramref name="packageReferencePath"/> whose simple assembly name overlaps an
    // assembly an installed shared-framework ships. A package frequently ships an
    // OBLIVIOUS facade — a netstandard2.0 compatibility shim with NO NullableAttribute
    // — for a type that the real `dotnet build` actually binds from the ANNOTATED
    // shared framework. The classic case: a non-`.Web` Microsoft.NET.Sdk project lists
    // only Microsoft.NETCore.App under frameworkReferences, so an ASP.NET Core type
    // (e.g. ISession) arrives transitively as the package
    // Microsoft.AspNetCore.Http.Features facade and csf reads `out byte[]` where the
    // ref-pack declares `out byte[]?`. Swapping in the ref-pack DLL makes csf's
    // nullable analysis match the build. Genuine third-party packages — whose names do
    // not overlap any installed shared framework — pass through unchanged.
    private static string RefPackOrFacade(
        string packageReferencePath,
        IReadOnlyDictionary<string, string> sharedFrameworkByName)
    {
        var simpleName
            = Path
                .GetFileNameWithoutExtension(
                    packageReferencePath);

        return sharedFrameworkByName
            .TryGetValue(
                simpleName,
                out var refPackDll)
            ? refPackDll
            : packageReferencePath;
    }

    // Surfaces a reference shortfall behind a Degraded project when CSF_DEBUG_REFS=1; a no-op
    // otherwise. The default-on degradation summary names the project + category; this names the
    // SPECIFIC unresolved reference, the missing piece when diagnosing why a workspace is not sound.
    private static void ReportUnresolvedReference(
        LoadedProject loadedProject,
        string reference,
        TargetFramework targetFramework)
    {
        if (!DebugReferences)
        {
            return;
        }

        Console
            .Error
            .WriteLine(
                $"[refs] {Path
                    .GetFileName(
                        loadedProject
                            .Project
                            .ProjectFilePath)} ({targetFramework
                    .Moniker}): unresolved {reference}");
    }

    // The transitive closure of <paramref name="loadedProject"/>'s in-set
    // ProjectReferences. MSBuild propagates ProjectReferences from a referenced
    // project to its dependents by default (the referenced project's build
    // output flows as a metadata reference), so a project that uses a type
    // owned by a transitively-referenced project must see that project's types
    // in its compilation. Without this walk, csf's per-(project, TFM)
    // compilations would only see directly-referenced projects' types — a real
    // call to a transitively-referenced type would return null SymbolInfo, the
    // pre-pass planner would silently skip the call site as "unresolved", and
    // the formatted output would call the reordered declaration with the
    // pre-reorder argument order.
    //
    // Out-of-set transitive references are NOT walked: their resolution stops
    // at the in-set boundary because we cannot parse their .csproj files
    // safely (no assets, no preprocessor symbols). The
    // ExternalProjectReferenceAssembly fallback handles the direct case via
    // the build-output DLL the referrer's resolver already knows about.
    private static List<string> TransitiveProjectReferences(
        Dictionary<string, LoadedProject> inSetByPath,
        LoadedProject loadedProject)
    {
        HashSet<string> visited
            = new(
                StringComparer.Ordinal);

        List<string> ordered
            = new();

        // Seed with the DIRECT compile references only — an analyzer / build-only reference
        // (ReferenceOutputAssembly="false") contributes no compile-time types, so it is not a
        // compile reference and must not be resolved (and must not DEGRADE the referrer when it
        // cannot be — e.g. a netstandard2.0 analyzer referenced from a net{N} project).
        Queue<string> pending
            = new(
                CompileProjectReferencePaths(
                    loadedProject.Project));

        while (pending.Count > 0)
        {
            var path
                = pending
                    .Dequeue();

            if (!visited
                .Add(
                    path))
            {
                continue;
            }

            ordered
                .Add(
                    path);

            if (!inSetByPath
                .TryGetValue(
                    path,
                    out var referencedProject))
            {
                continue;
            }

            // PrivateAssets="All" on a project reference means the reference's transitive
            // closure must not propagate to consumers of THIS project (i.e. the project
            // walked here, `loadedProject`, descending through `referencedProject`). Drop
            // the private edges; non-private transitives keep flowing. The direct reference
            // itself (`path`) was already added to `ordered` above — only its onward closure
            // is gated. Closes #153.
            foreach (var entry in referencedProject
                    .Project
                    .ProjectReferences)
            {
                if (entry
                        .PrivateAssetsAll
                    || !entry
                        .ReferenceOutputAssembly)
                {
                    continue;
                }

                pending
                    .Enqueue(
                        entry.Path);
            }
        }

        return ordered;
    }

    // The DIRECT project references that are COMPILE references — i.e. excluding analyzer /
    // build-only references (ReferenceOutputAssembly="false"), whose output assembly MSBuild does
    // not reference. Those carry no compile-time types, so resolving them is both unnecessary and
    // wrong: an analyzer project is typically netstandard2.0 and would be an unresolvable cross-TFM
    // reference that degrades a net{N} referrer.
    private static IEnumerable<string> CompileProjectReferencePaths(
        ProjectFile projectFile)
        => projectFile
            .ProjectReferences
            .Where(entry => entry.ReferenceOutputAssembly)
            .Select(entry => entry.Path);

    // An in-set project reference resolves to a CompilationReference — same-TFM
    // first, then the project's nearest base TFM. An out-of-set reference falls
    // back to its build-output DLL (only resolution available without loading
    // the project's own assets). Returns true when a reference was added; false
    // when it resolved to nothing (no matching TFM, the referenced project is
    // absent / Failed, or no build-output DLL). A false return is not fatal —
    // it marks the referrer Degraded so the rewriter's safety gate leaves
    // anything unresolved alone, preferable to failing the whole load on a
    // single weakly-coupled project reference.
    private static bool AddProjectReference(
        CompilationCache alreadyBuilt,
        Dictionary<string, LoadedProject> inSetByPath,
        string referencedProjectPath,
        List<MetadataReference> references,
        TargetFramework targetFramework)
    {
        if (inSetByPath
            .TryGetValue(
                referencedProjectPath,
                out var referencedProject))
        {
            var matched
                = MatchedTargetFramework(
                    referencedProject,
                    targetFramework);

            if (matched is { } matchedTargetFramework
                && alreadyBuilt
                    .TryGetValue(
                        (
                            referencedProjectPath,
                            matchedTargetFramework
                                .Moniker),
                        out var referencedCompilation))
            {
                references
                    .Add(
                        referencedCompilation.ToMetadataReference());

                return true;
            }

            return false;
        }

        var externalAssembly
            = ExternalProjectReferenceAssembly(
                referencedProjectPath,
                targetFramework);

        if (externalAssembly is null)
        {
            return false;
        }

        references
            .Add(
                MetadataReferenceCache
                    .Get(
                        externalAssembly));

        return true;
    }

    // The referenced project's TFM that best matches `targetFramework`: exact
    // moniker first, then the base moniker (e.g. net9.0-windows → net9.0). Returns
    // null when neither resolves — the reference is then unresolvable and the
    // caller drops it (mirrors MSBuild's "compatible TargetFramework" rule).
    private static TargetFramework? MatchedTargetFramework(
        LoadedProject referencedProject,
        TargetFramework targetFramework)
    {
        foreach (var candidate in referencedProject
                .Project
                .TargetFrameworks)
        {
            if (candidate.Moniker == targetFramework.Moniker)
            {
                return candidate;
            }
        }

        foreach (var candidate in referencedProject
                .Project
                .TargetFrameworks)
        {
            if (candidate.Moniker == targetFramework.BaseMoniker)
            {
                return candidate;
            }
        }

        // A modern net{N}.{M} project (net5.0+ — the only shape NetVersion matches) implements
        // every netstandard up to 2.1, so it can reference a netstandard project even with no
        // net-family TFM in common (MSBuild's "compatible TargetFramework" rule). Match the
        // referenced project's HIGHEST netstandard TFM — its types are a subset the net{N} referrer
        // consumes. Without this a net{N} project referencing a netstandard library (a common
        // pattern — e.g. a net9.0 test project referencing its netstandard2.0 analyzer under test)
        // wrongly resolves to nothing and DEGRADES the referrer.
        if (targetFramework
                .NetVersion is not null)
        {
            return referencedProject
                .Project
                .TargetFrameworks
                .Where(candidate => candidate.NetStandardVersion is not null)
                .OrderByDescending(candidate => candidate.NetStandardVersion)
                .Cast<TargetFramework?>()
                .FirstOrDefault();
        }

        return null;
    }

    // Source-generated files the SDK emits under
    // obj/<config>/<tfm>/generated/<generator-assembly>/<generator>/<hint>.cs when a
    // project sets <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>. csf
    // reads them as READ-ONLY semantic context (never formats them — they live under
    // obj/, excluded from FileDiscovery). Absent (the default) → none, compilation
    // unchanged. The `generated/` segment excludes GlobalUsings.g.cs /
    // *.AssemblyAttributes.cs (which sit directly under obj/<config>/<tfm>/ and are
    // already handled by ImplicitGlobalUsingsTree / InternalsVisibleToTree).
    private static List<SyntaxTree> GeneratedSourceTrees(
        CSharpParseOptions cSharpParseOptions,
        IReadOnlySet<string> liveGenerators,
        LoadedProject loadedProject,
        TargetFramework targetFramework)
        => GeneratedSourceFiles(
            loadedProject,
            targetFramework,
            liveGenerators)
            .Select(
                file =>
                    CSharpSyntaxTree
                        .ParseText(
                            File
                                .ReadAllText(
                                    file),
                            cSharpParseOptions,
                            file))
            .ToList();

    // The generators that run when the project builds: its packages' analyzers (the assets
    // file lists their files), the reference pack's own beside the BCL the compilation
    // references (System.Text.Json.SourceGeneration and the rest), the projects it
    // references (an in-repo generator), and the Razor SDK's.
    private static HashSet<string> LiveGeneratorNames(
        LoadedProject loadedProject,
        IReadOnlyList<MetadataReference> references)
    {
        HashSet<string> names
            = new(
                StringComparer.OrdinalIgnoreCase)
            {
                "Microsoft.NET.Sdk.Razor.SourceGenerators",
            };

        names
            .UnionWith(
                loadedProject
                    .Assets
                    .AnalyzerAssemblyNames);

        names
            .UnionWith(
                loadedProject
                    .Project
                    .ProjectReferencePaths
                    .Select(
                        Path.GetFileNameWithoutExtension)
                    .OfType<string>());

        foreach (var analyzersDirectory in references
                .OfType<PortableExecutableReference>()
                .Select(reference => reference.FilePath)
                .OfType<string>()
                .Select(
                    RefPackAnalyzersDirectory)
                .OfType<string>()
                .Distinct(
                    StringComparer.Ordinal))
        {
            foreach (var dll in Directory
                    .EnumerateFiles(
                        analyzersDirectory,
                        "*.dll",
                        SearchOption.AllDirectories))
            {
                names
                    .Add(
                        Path
                            .GetFileNameWithoutExtension(
                                dll));
            }
        }

        return names;
    }

    // <pack>/<version>/analyzers/dotnet/cs for a reference assembly under
    // <pack>/<version>/ref/<tfm>/, else null (a package or host-runtime reference).
    private static string? RefPackAnalyzersDirectory(
        string referencePath)
    {
        var refDirectory
            = Path
                .GetDirectoryName(
                    Path
                        .GetDirectoryName(
                            referencePath));

        if (refDirectory is null
            || Path.GetFileName(refDirectory) != "ref")
        {
            return null;
        }

        var analyzersDirectory
            = Path
                .Combine(
                    Path
                        .GetDirectoryName(
                            refDirectory)!,
                    "analyzers",
                    "dotnet",
                    "cs");

        return Directory
            .Exists(
                analyzersDirectory)
            ? analyzersDirectory
            : null;
    }

    // The Sound/Degraded outcome for a project that DID build at least one
    // compilation. (Failed is decided earlier, in LoadOneProject, before any
    // compilation is attempted.) A Degraded project carries a human-readable
    // cause naming the first kind of shortfall. A restore that failed still writes
    // the assets file, so the project loads, with a hole in its package graph where
    // the error is: Degraded, with the restore's first error (audit RST, 2026-12-13).
    private static ProjectLoadOutcome LoadedProjectOutcome(
        bool everyTfmResolved,
        LoadedProject loadedProject)
    {
        var projectFileName
            = Path
                .GetFileName(
                    loadedProject
                        .Project
                        .ProjectFilePath);

        var restoreErrors
            = loadedProject
                .Assets
                .RestoreErrors;

        if (restoreErrors.Count > 0)
        {
            var more
                = restoreErrors.Count > 1
                    ? $" and {restoreErrors.Count - 1} more"
                    : "";

            return new ProjectLoadOutcome(
                loadedProject.Project,
                ProjectSoundness.Degraded,
                Detail: $"restore of {projectFileName} reported {restoreErrors[0]}{more}");
        }

        return everyTfmResolved
            ? new ProjectLoadOutcome(
                loadedProject.Project,
                ProjectSoundness.Sound,
                Detail: null)
            : new ProjectLoadOutcome(
                loadedProject.Project,
                ProjectSoundness.Degraded,
                Detail: $"one or more references did not resolve for {projectFileName}");
    }

    // 0 for a RESOLVABLE TFM (a net{N}.{M} moniker, which gets a real SDK ref pack so its
    // semantic model is fully bound), 1 for everything else (netstandard/net4xx/net2x,
    // resolved via the TPA fallback only — an under-resolved model that misfires CS0246).
    // Used as the PRIMARY ascending TFM sort key so a resolvable TFM always precedes an
    // unresolvable one, making Compilations[0] — the TFM SemanticModelProvider binds every
    // file against — the best-resolved one for the project (#240).
    private static int NotResolvableTfmRank(
        ProjectCompilation projectCompilation)
        => projectCompilation
            .TargetFramework
            .NetVersion is null
            ? 1
            : 0;

    // The compilation's net{N}.{M} version, or 0.0 for any other moniker shape
    // (netstandard2.0, net48, net20 — which carry no parseable NetVersion). Used as a
    // DESCENDING sort key so the highest .NET version among a project's resolvable TFMs
    // lands first; the legacy/standard monikers all collapse to 0.0 and are ranked after
    // every resolvable TFM by NotResolvableTfmRank, so their shared 0.0 here never
    // competes with a resolvable one.
    private static Version NetVersionOrZero(
        ProjectCompilation projectCompilation)
        => projectCompilation
            .TargetFramework
            .NetVersion
            ?? new Version(
                0,
                0);

    private static List<ProjectLoadOutcome> AllOutcomes(
        ConcurrentBag<ProjectLoadOutcome> builtOutcomes,
        HashSet<string> cyclicProjectPaths,
        List<ProjectLoadOutcome> failures)
        => builtOutcomes
            .Concat(
                failures)
            .Select(outcome => CycleAwareOutcome(cyclicProjectPaths, outcome))
            .OrderBy(
                outcome =>
                    outcome
                        .Project
                        .ProjectFilePath,
                StringComparer.Ordinal)
            .ToList();

    // Forces a project in a non-trivial SCC to Degraded, regardless of how its references
    // happened to resolve when it built. A cycle member must NEVER be Sound: even if its
    // back-edge peer's compilation happened to be present (a parallel-build timing accident),
    // the family it declares cannot be verified across an unbreakable reference cycle, so the
    // reorder gate must freeze it. A non-cyclic project keeps its built classification.
    private static ProjectLoadOutcome CycleAwareOutcome(
        HashSet<string> cyclicProjectPaths,
        ProjectLoadOutcome outcome)
        => cyclicProjectPaths
            .Contains(
                outcome
                    .Project
                    .ProjectFilePath)
            ? outcome with
            {
                Detail = "participates in a project reference cycle",
                Soundness = ProjectSoundness.Degraded,
            }
            : outcome;

    // Tarjan's strongly-connected-components algorithm over a directed graph given as
    // <paramref name="nodes"/> and an out-edge adjacency <paramref name="outEdges"/>. Each
    // returned list is one SCC: a maximal set of nodes mutually reachable from one another.
    // A node not on any cycle is its own singleton SCC. Components are emitted in REVERSE
    // topological order of the condensation DAG (a component is emitted only after all the
    // components it depends on), which is Tarjan's natural output order.
    //
    // The recursion is made EXPLICIT (a work stack of frames) rather than using the call
    // stack, so a deep dependency chain (hundreds of projects) cannot overflow. Each frame
    // records the node and how far through its out-edges the walk has progressed.
    internal static List<List<string>> StronglyConnectedComponents(
        IReadOnlyList<string> nodes,
        IReadOnlyDictionary<string, List<string>> outEdges)
    {
        // Tarjan bookkeeping. `index` is the DFS discovery number assigned in visit order;
        // `lowLink` is the smallest discovery number reachable from a node without leaving
        // its (in-progress) component. A node whose lowLink equals its own index is the root
        // of an SCC, and the SCC is exactly the nodes above it on `tarjanStack`.
        Dictionary<string, int> discoveryIndex
            = new(
                StringComparer.Ordinal);

        Dictionary<string, int> lowLink
            = new(
                StringComparer.Ordinal);

        HashSet<string> onStack
            = new(
                StringComparer.Ordinal);

        Stack<string> tarjanStack
            = new();

        List<List<string>> components
            = new();

        var nextIndex
            = 0;

        foreach (var node in nodes)
        {
            if (discoveryIndex.ContainsKey(node))
            {
                continue;
            }

            nextIndex
                = StrongConnect(
                    components,
                    discoveryIndex,
                    lowLink,
                    nextIndex,
                    onStack,
                    outEdges,
                    node,
                    tarjanStack);
        }

        return components;
    }

    // One iterative DFS tree from <paramref name="rootNode"/>, discovering every SCC whose
    // root lies under it. Returns the next free discovery index. The explicit
    // <c>workStack</c> of frames replaces Tarjan's recursion: a frame is pushed when a node
    // is first visited and popped once all its out-edges are processed, at which point the
    // node's lowLink is final and an SCC root can be closed.
    private static int StrongConnect(
        List<List<string>> components,
        Dictionary<string, int> discoveryIndex,
        Dictionary<string, int> lowLink,
        int nextIndex,
        HashSet<string> onStack,
        IReadOnlyDictionary<string, List<string>> outEdges,
        string rootNode,
        Stack<string> tarjanStack)
    {
        Stack<TarjanFrame> workStack
            = new();

        workStack
            .Push(
                new TarjanFrame(
                    rootNode));

        while (workStack.Count > 0)
        {
            var tarjanFrame
                = workStack
                    .Peek();

            if (tarjanFrame.NextEdge == 0)
            {
                // First visit to this node: assign its discovery index and seed its
                // lowLink, and place it on the Tarjan stack as part of an open component.
                discoveryIndex[tarjanFrame.Node]
                    = nextIndex;

                lowLink[tarjanFrame.Node]
                    = nextIndex;

                nextIndex++;

                tarjanStack
                    .Push(
                        tarjanFrame.Node);

                onStack
                    .Add(
                        tarjanFrame.Node);
            }

            var edges
                = outEdges[tarjanFrame.Node];

            if (tarjanFrame.NextEdge < edges.Count)
            {
                nextIndex
                    = AdvanceEdge(
                        discoveryIndex,
                        edges,
                        tarjanFrame,
                        lowLink,
                        nextIndex,
                        onStack,
                        workStack);

                continue;
            }

            // All out-edges processed: the node's lowLink is final. If it equals the node's
            // own discovery index the node is an SCC root — pop the component off the stack.
            if (lowLink[tarjanFrame.Node] == discoveryIndex[tarjanFrame.Node])
            {
                CloseComponent(
                    components,
                    onStack,
                    tarjanFrame.Node,
                    tarjanStack);
            }

            workStack
                .Pop();

            PropagateLowLinkToParent(
                tarjanFrame.Node,
                lowLink,
                workStack);
        }

        return nextIndex;
    }

    // Processes one out-edge of the frame's node, then advances the frame's cursor. An
    // unvisited target is pushed as a new frame (recursion descent). An already-visited
    // target that is still on the Tarjan stack is a back/cross edge WITHIN an open
    // component, so it tightens this node's lowLink. A target no longer on the stack already
    // belongs to a closed SCC and is ignored. Returns the (possibly unchanged) next index.
    private static int AdvanceEdge(
        Dictionary<string, int> discoveryIndex,
        List<string> edges,
        TarjanFrame frame,
        Dictionary<string, int> lowLink,
        int nextIndex,
        HashSet<string> onStack,
        Stack<TarjanFrame> workStack)
    {
        var target
            = edges[frame.NextEdge];

        frame
            .NextEdge++;

        if (!discoveryIndex
            .TryGetValue(
                target,
                out var targetDiscoveryIndex))
        {
            workStack
                .Push(
                    new TarjanFrame(
                        target));

            return nextIndex;
        }

        if (onStack.Contains(target))
        {
            lowLink[frame.Node]
                = Math
                    .Min(
                        lowLink[frame.Node],
                        targetDiscoveryIndex);
        }

        return nextIndex;
    }

    // Pops the Tarjan stack down to and including <paramref name="rootNode"/>; those nodes
    // are exactly one strongly-connected component. Each is taken off the on-stack set as it
    // leaves an open component.
    private static void CloseComponent(
        List<List<string>> components,
        HashSet<string> onStack,
        string rootNode,
        Stack<string> tarjanStack)
    {
        List<string> component
            = new();

        while (true)
        {
            var member
                = tarjanStack
                    .Pop();

            onStack
                .Remove(
                    member);

            component
                .Add(
                    member);

            if (string.Equals(member, rootNode, StringComparison.Ordinal))
            {
                break;
            }
        }

        components
            .Add(
                component);
    }

    // After a child frame finishes, fold its final lowLink into its parent's (the node now
    // on top of the work stack) — the standard Tarjan "on return from recursion" step.
    private static void PropagateLowLinkToParent(
        string childNode,
        Dictionary<string, int> lowLink,
        Stack<TarjanFrame> workStack)
    {
        if (workStack.Count == 0)
        {
            return;
        }

        var parentNode
            = workStack
                .Peek()
                .Node;

        lowLink[parentNode]
            = Math
                .Min(
                    lowLink[parentNode],
                    lowLink[childNode]);
    }

    // One (project, TFM) compilation with the two reference-fidelity signals its
    // references carried: AllResolved (every expected reference resolved, see
    // ReferencesFor) and ReferencesAreApproximate (the BCL came from the host
    // fallback, see FrameworkReferences).
    private readonly record struct BuiltCompilation(
        bool AllResolved,
        CSharpCompilation Compilation,
        bool ReferencesAreApproximate);

    /// <summary>
    /// A parsed project paired with its restored package-assets file. Pairing avoids
    /// the parallel-list bug class — every project carries the assets it actually
    /// compiles against.
    /// </summary>
    // internal (not private) so the internal GeneratedSourceFiles — which Task 2's cache
    // fingerprint and the loader tests reuse — can name it in its signature.
    internal sealed record LoadedProject(
        AssetsFile Assets,
        ProjectFile Project);

    // The reference set for one (project, TFM) compilation plus the same two
    // fidelity signals, which BuildCompilation passes through unchanged.
    private readonly record struct ResolvedReferences(
        bool AllResolved,
        List<MetadataReference> References,
        bool ReferencesAreApproximate);

    // One node's frame on the explicit DFS work stack used by StrongConnect. Holds the node
    // and a MUTABLE cursor into its out-edge list (how many edges have been processed), so
    // the iterative walk can resume a node after descending into a child — the state a
    // recursive Tarjan would keep in a local variable.
    private sealed class TarjanFrame(
        string node)
    {
        public int NextEdge { get; set; }

        public string Node { get; }
            = node;
    }
}
