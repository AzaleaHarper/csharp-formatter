using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using CompilationCache = System.Collections.Concurrent.ConcurrentDictionary<(string ProjectFilePath, string Moniker), Microsoft.CodeAnalysis.CSharp.CSharpCompilation>;

namespace Csf.Workspace.Loading;

/// <summary>
/// Loads the workspace: locates the project universe, evaluates each project, restores
/// when stale, and builds one <see cref="ProjectCompilation"/> per (project, target
/// framework), as MSBuild compiles, so that global usings and defines do not cross
/// project boundaries. Degrades per project: every project that loads is in the
/// <see cref="WorkspaceModel"/>, each with its <see cref="ProjectSoundness"/>, and only a
/// scope no project encloses is <see cref="LoadResult.FileOnly"/>. Never throws.
/// </summary>
public static class ProjectLoader
{
    // CSF_DEBUG_REFS=1 prints each reference that fails to resolve to stderr. Read when the
    // run began, so that a run the daemon serves goes by its own client's environment.
    private static readonly bool ProcessDebugReferences
        = RunScope
            .SwitchIsOn(
                "CSF_DEBUG_REFS");

    // Microsoft.NET.Sdk's implicit `global using` set, for a project whose generated file is
    // absent (ImplicitGlobalUsingsTree).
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

    private static bool DebugReferences
        => RunScope.Active is { } runScope
            ? runScope
                .DebugReferences
            : ProcessDebugReferences;

    /// <summary>
    /// <paramref name="dllPaths"/> less every later DLL of a simple name already seen
    /// (case ignored). A package may ship a netstandard facade named like a ref-pack DLL
    /// (<c>System.Runtime.dll</c>), and both in one compilation give CS0518/CS0433 and a
    /// corrupt symbol model; callers put the preferred copy first.
    /// </summary>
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
            if (seenSimpleNames
                .Add(
                    Path
                        .GetFileNameWithoutExtension(
                            dllPath)))
            {
                deduped
                    .Add(
                        dllPath);
            }
        }

        return deduped;
    }

    /// <summary>
    /// The build output of a project outside the set for <paramref name="targetFramework"/>,
    /// at <c>bin/**/{tfm}/{projectName}.dll</c> (the SDK's default assembly name), Debug
    /// preferred; null when there is none.
    /// </summary>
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
            .Where(
                dll => TfmDirectoryMatches(
                    dll,
                    targetFramework))
            .OrderByDescending(
                dll => dll
                    .Contains(
                        $"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}",
                        StringComparison.Ordinal))
            .Select(
                Path.GetFullPath)
            .FirstOrDefault();
    }

    // From one configuration only (Debug when it has any): a build of both leaves the same
    // generated file under each, and parsing both declares each generated type twice
    // (CS0101/CS0111). Sorted: EnumerateFiles' order is unspecified.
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
                    file => GeneratedSourceFileMatchesTfm(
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

    // The TFM as a path segment, not the parent as in TfmDirectoryMatches: a generated file
    // is at obj/<config>/<tfm>/generated/<generator>/<type>/<hint>.cs. The caller anchors on
    // `/generated/` first, so a stray <tfm> segment elsewhere under obj/ cannot match.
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
                targetFramework
                    .Moniker)
            || segments
                .Contains(
                    targetFramework
                        .BaseMoniker);
    }

    private static bool IsDebugConfigPath(
        string file)
        => file
            .Contains(
                $"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal);

    // Only the files of generators that run when the project builds. Another generator's
    // folder under generated/ is what a package the project no longer references left
    // behind: declarations the build no longer has, which bound names for csf and let it
    // remove a using the build needs. What is left out is said once per run and project.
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

            if (liveGenerators
                .Contains(
                    generator))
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

    // The path segment after `generated`.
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
            && index + 2
                < segments
                    .Length
            ? segments[index + 1]
            : "";
    }

    // Once per run and key, so that a multi-targeting project says a thing once.
    private static void SayOnce(
        string key,
        string message)
    {
        if (RunScope
            .NotYetSaid(
                key))
        {
            Console
                .Error
                .WriteLine(
                    message);
        }
    }

    // The exceptions a load, or locating its solution, fails with when the disk or a file is
    // not as expected; the run then formats without type information.
    internal static bool IsLoadFailure(
        Exception exception)
        => exception is IOException
            or NotSupportedException
            or System.Xml.XmlException
            or System.Text.Json.JsonException
            or UnauthorizedAccessException;

    /// <summary>Loads the workspace for <paramref name="formattingScope"/>. Never throws.</summary>
    public static LoadResult Load(
        IReadOnlyList<string> formattingScope)
        => Guarded(
            () => LoadCore(
                formattingScope,
                SolutionLocator
                    .Locate(
                        formattingScope)));

    /// <summary>
    /// Loads the workspace for <paramref name="formattingScope"/> with its solution located
    /// already (<see cref="SolutionLocator.Locate"/>), so that locating it, and what it
    /// says, happens once. Never throws.
    /// </summary>
    public static LoadResult Load(
        IReadOnlyList<string> formattingScope,
        SolutionScope solutionScope)
        => Guarded(
            () => LoadCore(
                formattingScope,
                solutionScope));

    private static LoadResult Guarded(
        Func<LoadResult> load)
    {
        try
        {
            return load();
        }
        catch (Exception exception)
        when (IsLoadFailure(
            exception))
        {
            // The last net under the whole load.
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
        // The one file-only case; every other problem degrades a single project.
        if (solutionScope.ProjectPaths.Count == 0)
        {
            return LoadResult.FileOnly;
        }

        // A failed restore is a project with no assets, which LoadOneProject marks Failed.
        RestoreOnceIfAnyStale(
            solutionScope);

        // One `dotnet msbuild` process per global.json group evaluates every project it can;
        // a project it leaves out is evaluated on its own below. The processes are the
        // loader's cost: one per project before.
        var batchEvaluation
            = MSBuildEvaluator
                .EvaluateAll(
                    solutionScope
                        .ProjectPaths);

        // In parallel, each project into its own lists, reassembled in solution order below: a
        // file in two projects must resolve to the same compilation every run, and
        // WorkspaceModel keys on Compilations order.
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
                            batchEvaluation
                                .Evaluations,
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

    // One decision up front: a restore that finds nothing to do does not touch the assets
    // file's time, so a per-project staleness loop would restore again for every project.
    private static void RestoreOnceIfAnyStale(
        SolutionScope solutionScope)
    {
        if (!AnyAssetsStale(
            solutionScope
                .ProjectPaths))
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

        if (restoreResult
            .Succeeded)
        {
            // The target's restore reaches its own graph only: the projects a solution lists,
            // or the first project and its references. A second root with no solution above
            // (a nested repository's project sorted first, and the outer project went without
            // type information), or a consumer the repository scan found elsewhere, gets its
            // own restore if it still needs one.
            RestoreStaleProjectsIndividually(
                solutionScope
                    .ProjectPaths);

            return;
        }

        // A solution restore can fail for a reason no project shares: an SDK older than
        // 9.0.200 does not read `.slnx` (MSB4068), which would leave every project Failed.
        // A lone project retried would fail the same way.
        if (solutionScope
                .SolutionPath is null)
        {
            SayRestoreFailed(
                restoreTarget,
                restoreResult);

            return;
        }

        RestoreStaleProjectsIndividually(
            solutionScope
                .ProjectPaths);
    }

    private static bool AnyAssetsStale(
        IReadOnlyList<string> projectPaths)
    {
        foreach (string projectPath in projectPaths)
        {
            if (RestoreInvoker
                .IsAssetsStale(
                    projectPath))
            {
                return true;
            }
        }

        return false;
    }

    // In parallel: NuGet serialises concurrent restores itself. Each assets file's time is
    // read afresh: the run's cache saw it before the target's restore, which may just have
    // written it.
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

    // A project a failed restore leaves without assets formats without type information,
    // and one it leaves restored with errors goes without the parameter reorder; this says
    // why.
    private static void SayRestoreFailed(
        string targetPath,
        RestoreResult restoreResult)
        => Console
            .Error
            .WriteLine(
                $"csf: dotnet restore of {Path
                    .GetFileName(
                        targetPath)} failed (exit {restoreResult.ExitCode}): {restoreResult.FirstError ?? "no output"}");

    // A project without assets is Failed, with its parsed project, so that the version gates
    // still read its declared C# version; a project that does not parse contributes nothing,
    // there being no ProjectFile to attach an outcome to.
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
            Console
                .Error
                .WriteLine(
                    $"csf: {Path
                        .GetFileName(
                            projectPath)} could not be read ({exception.Message}); its files are formatted without type information");

            return;
        }

        // The shallow parse is always done: it is the fallback when evaluation fails (no
        // SDK, a bad global.json, a timeout) and the source of the <InternalsVisibleTo>
        // grants evaluation does not request.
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

    // The evaluated model when evaluation succeeded, else the shallow parse, which also
    // supplies the <InternalsVisibleTo> grants. The fallback says so on stderr: a transient
    // failure (a timeout under load) swaps in the shallow parse's different picture of the
    // frameworks, symbols and files for one run, and a line present in one run and not the
    // next is that divergence made visible.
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
                    shallowProjectFile
                        .InternalsVisibleToAssemblies,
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
                shallowProjectFile
                    .InternalsVisibleToAssemblies,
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
                .SelectMany(
                    level => level)
                .ToList();

        var universe
            = allProjects
                .SelectMany(
                    loadedProject => loadedProject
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
                    loadedProject => loadedProject
                        .Project
                        .ProjectFilePath,
                    StringComparer.Ordinal);

        // Level by level: a project depends only on earlier levels, so a level builds in
        // parallel.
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
                    loadedProject => BuildLevelEntry(
                        alreadyBuilt,
                        inSetByPath,
                        loadedProject,
                        builtOutcomes,
                        projectCompilations));
        }

        // By project path, and within a project the newest resolvable TFM first:
        // SemanticModelProvider binds every file against the first compilation containing it.
        return new WorkspaceModel(
            projectCompilations
                .OrderBy(
                    projectCompilation => projectCompilation
                        .Project
                        .ProjectFilePath,
                    StringComparer.Ordinal)
                .ThenBy(
                    NotResolvableTfmRank)
                .ThenByDescending(
                    NetVersionOrZero)
                .ThenBy(
                    projectCompilation => projectCompilation
                        .TargetFramework
                        .Moniker,
                    StringComparer.Ordinal)
                .ToList(),
            formattingScope,
            universe,
            // Projects with no compilation included, for the version gates.
            DeclaredProjects: allProjects
                .Select(
                    loadedProject => loadedProject
                        .Project)
                .ToList(),
            LoadOutcomes: AllOutcomes(
                builtOutcomes,
                cyclicProjectPaths,
                failures));
    }

    // The dependency graph collapsed to its strongly connected components and levelled: a
    // project's dependencies are built before it, except across the back edge of a cycle,
    // whose members share a level. A cycle member is Degraded (its peer's compilation is
    // absent when it builds), while every acyclic project still builds in order and stays
    // Sound.
    private static (List<List<LoadedProject>> Levels, HashSet<string> CyclicProjectPaths) BuildLevels(
        List<LoadedProject> loadedProjects)
    {
        var byPath
            = loadedProjects
                .ToDictionary(
                    loadedProject => loadedProject
                        .Project
                        .ProjectFilePath,
                    StringComparer.Ordinal);

        var dependencyEdges
            = InSetDependencyEdges(
                byPath,
                loadedProjects);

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

    // A reference to a project outside the set is a metadata reference, not an edge. Every
    // node gets an entry, so lookups never miss.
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
                        byPath
                            .ContainsKey)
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
                loadedProject => loadedProject
                    .Project
                    .ProjectFilePath)
            .ToList();

    // Kahn's algorithm over the components: a component's level is one past the deepest it
    // depends on, and its members share it.
    private static List<List<LoadedProject>> CondensationLevels(
        Dictionary<string, LoadedProject> byPath,
        List<List<string>> components,
        Dictionary<string, List<string>> dependencyEdges)
    {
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
                    components
                        .Count)
                .Where(
                    componentIndex => componentIndegree[componentIndex] == 0)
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
                        .Select(
                            path => byPath[path])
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

    // The dependents of each component, filling componentIndegree on the way. An edge inside
    // one component is the cycle's own and skipped; duplicates collapse, so an indegree
    // counts each predecessor once.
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
                    components
                        .Count)
                .Select(
                    _ => new List<int>())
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

    // A singleton is a cycle only when the project references itself.
    private static HashSet<string> NonTrivialSccProjectPaths(
        List<List<string>> components,
        Dictionary<string, List<string>> dependencyEdges)
    {
        HashSet<string> cyclicProjectPaths
            = new(
                StringComparer.Ordinal);

        foreach (var component in components)
        {
            if (IsNonTrivialComponent(
                component,
                dependencyEdges))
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

    // Soundness is per project: one framework's unresolved reference degrades them all.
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
            loadedProject
                .Project))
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
                        loadedProject
                            .Project,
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
                targetFramework => targetFramework
                    .Moniker,
                StringComparer.Ordinal);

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
                    file => CSharpSyntaxTree
                        .ParseText(
                            File
                                .ReadAllText(
                                    file),
                            cSharpParseOptions,
                            file))
                .ToList();

        // The SDK's GlobalUsings.g.cs is under obj/, which csf does not compile; without
        // its `global using`s a LINQ chain gives its `var` receiver an error type and the
        // reorder gate cannot see the call it should keep in step.
        if (loadedProject
            .Project
            .ImplicitUsingsEnabled)
        {
            syntaxTrees
                .Add(
                    ImplicitGlobalUsingsTree(
                        cSharpParseOptions,
                        loadedProject,
                        targetFramework));
        }

        // The SDK writes `<InternalsVisibleTo>` items to a generated obj/ file too; without
        // them a referencing test project gets CS0122 on an internal type it may see.
        if (GrantsInternalsVisibility(
            loadedProject))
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

        // After the references: the reference pack's generators are read from beside them.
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

        // Named as the build names the assembly, so that an [InternalsVisibleTo] grant in a
        // referenced project matches: the project's AssemblyName, else the assets file's
        // project name (the PackageId when one is set, which once misnamed the compilation),
        // else the file name, the SDK's default.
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

    // The SDK's generated file when the project has been built, which carries the SDK
    // type's additions (Web, Worker) and the `<Using>` items; the base set otherwise.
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
                                @namespace => $"global using global::{@namespace};\n"));

        return CSharpSyntaxTree
            .ParseText(
                source,
                cSharpParseOptions,
                path: generatedFile
                    ?? "(csf implicit global usings).g.cs");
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
            .Where(
                file => TfmDirectoryMatches(
                    file,
                    targetFramework))
            .OrderByDescending(
                file => file
                    .Contains(
                        $"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}",
                        StringComparison.Ordinal))
            .FirstOrDefault();
    }

    // The SDK's output layout is bin/<Config>/<TFM>/.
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

    // Fully qualified, so that no using directive is needed.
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
                            assemblyName => $"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"{assemblyName}\")]\n"));

        return CSharpSyntaxTree
            .ParseText(
                source,
                cSharpParseOptions,
                path: "(csf internals visible to).g.cs");
    }

    // The references of one (project, TFM) compilation: the BCL ref pack, the project's
    // NuGet assets for the framework, then each project reference as a CompilationReference
    // (in the set) or its build output (outside it). AllResolved is false on any shortfall,
    // which the caller turns into Degraded.
    private static ResolvedReferences ReferencesFor(
        CompilationCache alreadyBuilt,
        Dictionary<string, LoadedProject> inSetByPath,
        LoadedProject loadedProject,
        TargetFramework targetFramework)
    {
        List<string> dllCandidates
            = new();

        // Every netstandard2.0 project depends on NETStandard.Library, which carries its
        // reference facade; other frameworks ignore the folder.
        var netStandardPackageFolder
            = loadedProject
                .Assets
                .ResolvePackageFolder(
                    "NETStandard.Library");

        // The BCL first, so that it wins the deduplication against a package's same-named
        // netstandard facade.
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

        // Without the shared frameworks the SDK type implies (Microsoft.NET.Sdk.Web implies
        // Microsoft.AspNetCore.App) their types do not bind, and a call into them is one the
        // reorder leaves unrewritten.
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

        // Once, outside the per-package loop: it probes the SDK's packs tree.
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

    // Less Microsoft.NETCore.App, which FrameworkReferences.RefAssemblies loads.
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

            yield return frameworkReferenceUse
                .Name;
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

    // The shared framework's annotated DLL over a package's facade of the same name: a
    // non-Web project pulls an ASP.NET Core type in through a package's netstandard2.0 shim
    // without nullable annotations, where the build binds the shared framework's copy, and
    // csf would read `out byte[]` for the build's `out byte[]?`.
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

    // Under CSF_DEBUG_REFS=1: the degradation summary names the project, this the reference.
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

    // MSBuild flows a referenced project's own references on to its dependents, so a call
    // to a type two references away must bind, or the reorder would leave it unrewritten.
    // The walk stops at the set's boundary: a project outside it has no assets to load.
    private static List<string> TransitiveProjectReferences(
        Dictionary<string, LoadedProject> inSetByPath,
        LoadedProject loadedProject)
    {
        HashSet<string> visited
            = new(
                StringComparer.Ordinal);

        List<string> ordered
            = new();

        Queue<string> pending
            = new(
                CompileProjectReferencePaths(
                    loadedProject
                        .Project));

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

            // PrivateAssets="All" stops the reference's own references flowing on; the
            // reference itself is already in `ordered`.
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
                        entry
                            .Path);
            }
        }

        return ordered;
    }

    // An analyzer or build-only reference (ReferenceOutputAssembly="false") contributes no
    // types, and resolving it would degrade a net{N} referrer for a netstandard2.0 analyzer.
    private static IEnumerable<string> CompileProjectReferencePaths(
        ProjectFile projectFile)
        => projectFile
            .ProjectReferences
            .Where(
                entry => entry
                    .ReferenceOutputAssembly)
            .Select(
                entry => entry
                    .Path);

    // False when the reference resolved to nothing, which degrades the referrer rather than
    // failing the load.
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
                        referencedCompilation
                            .ToMetadataReference());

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

    // MSBuild's compatible-framework rule: the exact moniker, else the base moniker
    // (net9.0 for net9.0-windows), else a netstandard the referrer implements.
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

        // A net{N}.{M} project implements every netstandard up to 2.1.
        if (targetFramework
                .NetVersion is not null)
        {
            return referencedProject
                .Project
                .TargetFrameworks
                .Where(
                    candidate => candidate
                        .NetStandardVersion is not null)
                .OrderByDescending(
                    candidate => candidate
                        .NetStandardVersion)
                .Cast<TargetFramework?>()
                .FirstOrDefault();
        }

        return null;
    }

    // The files a project with <EmitCompilerGeneratedFiles> has under obj/.../generated/,
    // bound and never formatted. The `generated/` segment leaves out GlobalUsings.g.cs and
    // the assembly attributes, which ImplicitGlobalUsingsTree and InternalsVisibleToTree
    // supply.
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
                file => CSharpSyntaxTree
                    .ParseText(
                        File
                            .ReadAllText(
                                file),
                        cSharpParseOptions,
                        file))
            .ToList();

    // Its packages' analyzers (the assets file lists their files), the reference pack's own
    // beside the BCL, the projects it references (an in-repo generator), and the Razor SDK's.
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
            .Select(
                reference => reference
                    .FilePath)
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

    // A restore that failed still writes the assets file, so the project loads with a hole
    // in its package graph where the error is: Degraded, with the restore's first error.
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
                loadedProject
                    .Project,
                ProjectSoundness.Degraded,
                Detail: $"restore of {projectFileName} reported {restoreErrors[0]}{more}");
        }

        return everyTfmResolved
            ? new ProjectLoadOutcome(
                loadedProject
                    .Project,
                ProjectSoundness.Sound,
                Detail: null)
            : new ProjectLoadOutcome(
                loadedProject
                    .Project,
                ProjectSoundness.Degraded,
                Detail: $"one or more references did not resolve for {projectFileName}");
    }

    // 0 for a net{N}.{M} framework, which has a ref pack, 1 for the rest, which bind against
    // the host's BCL only: the first sort key, so that SemanticModelProvider binds a file
    // against a compilation that resolves.
    private static int NotResolvableTfmRank(
        ProjectCompilation projectCompilation)
        => projectCompilation
            .TargetFramework
            .NetVersion is null
            ? 1
            : 0;

    // The second sort key, descending: the newest framework first.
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
            .Select(
                outcome => CycleAwareOutcome(
                    cyclicProjectPaths,
                    outcome))
            .OrderBy(
                outcome => outcome
                    .Project
                    .ProjectFilePath,
                StringComparer.Ordinal)
            .ToList();

    // A cycle member is Degraded whatever resolved: its peer's compilation may have been
    // present by a timing accident of the parallel build, and a family across a cycle cannot
    // be verified.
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

    // Tarjan's algorithm with an explicit work stack, so that a chain of hundreds of projects
    // cannot overflow the call stack.
    internal static List<List<string>> StronglyConnectedComponents(
        IReadOnlyList<string> nodes,
        IReadOnlyDictionary<string, List<string>> outEdges)
    {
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
            if (discoveryIndex
                .ContainsKey(
                    node))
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

    // One search tree from rootNode; returns the next free discovery index.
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
                discoveryIndex[tarjanFrame.Node]
                    = nextIndex;

                lowLink[tarjanFrame.Node]
                    = nextIndex;

                nextIndex++;

                tarjanStack
                    .Push(
                        tarjanFrame
                            .Node);

                onStack
                    .Add(
                        tarjanFrame
                            .Node);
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

            // Every edge processed, the node's lowLink is final; equal to its own index, the
            // node roots a component.
            if (lowLink[tarjanFrame.Node] == discoveryIndex[tarjanFrame.Node])
            {
                CloseComponent(
                    components,
                    onStack,
                    tarjanFrame
                        .Node,
                    tarjanStack);
            }

            workStack
                .Pop();

            PropagateLowLinkToParent(
                tarjanFrame
                    .Node,
                lowLink,
                workStack);
        }

        return nextIndex;
    }

    // A target still on the Tarjan stack is in an open component and tightens the lowLink;
    // one no longer on it belongs to a closed component.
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

        if (onStack
            .Contains(
                target))
        {
            lowLink[frame.Node]
                = Math
                    .Min(
                        lowLink[frame.Node],
                        targetDiscoveryIndex);
        }

        return nextIndex;
    }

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

            if (string
                .Equals(
                    member,
                    rootNode,
                    StringComparison.Ordinal))
            {
                break;
            }
        }

        components
            .Add(
                component);
    }

    // Tarjan's step on return from the recursion.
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

    private readonly record struct BuiltCompilation(
        bool AllResolved,
        CSharpCompilation Compilation,
        bool ReferencesAreApproximate);

    // Internal so that GeneratedSourceFiles can name it.
    internal sealed record LoadedProject(
        AssetsFile Assets,
        ProjectFile Project);

    private readonly record struct ResolvedReferences(
        bool AllResolved,
        List<MetadataReference> References,
        bool ReferencesAreApproximate);

    // The state a recursive Tarjan keeps in a local: the node and how far through its edges
    // the walk is.
    private sealed class TarjanFrame(
        string node)
    {
        public int NextEdge { get; set; }

        public string Node { get; }
            = node;
    }
}
