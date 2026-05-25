using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Workspace.Loading;

/// <summary>
/// Orchestrates project loading: locates the file universe, parses each project,
/// restores when stale, parses restore output, and builds one
/// <see cref="ProjectCompilation"/> per (project, target framework) pair —
/// matching MSBuild's compilation model so global usings, namespace imports, and
/// conditional defines do not cross project boundaries.
/// <para>
/// This class never throws — any failure to obtain a complete reference set returns a
/// <see cref="LoadResult"/> whose <see cref="LoadResult.DisabledReason"/> is non-null,
/// instructing the caller to skip parameter reordering for the whole run.
/// </para>
/// </summary>
public static class ProjectLoader
{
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
            = Path.Combine(
                Path.GetDirectoryName(
                    Path.GetFullPath(
                        projectPath))!,
                "bin");

        if (!Directory.Exists(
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
            .OrderByDescending(dll => dll.Contains($"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(
                Path.GetFullPath)
            .FirstOrDefault();
    }

    /// <summary>
    /// Loads the workspace for <paramref name="formattingScope"/> and returns a
    /// <see cref="LoadResult"/>. Never throws.
    /// </summary>
    public static LoadResult Load(
        IReadOnlyList<string> formattingScope)
    {
        try
        {
            return LoadCore(
                formattingScope);
        }
        catch (Exception exception)
        when (exception is IOException or NotSupportedException or System.Xml.XmlException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            return LoadResult.Disabled(
                $"project load failed: {exception
                    .Message}");
        }
    }

    private static LoadResult LoadCore(
        IReadOnlyList<string> formattingScope)
    {
        var solutionScope
            = SolutionLocator.Locate(
                formattingScope);

        if (solutionScope.ProjectPaths.Count == 0)
        {
            return LoadResult.Disabled(
                "no project found for the formatted files");
        }

        var missingProject
            = MissingProject(
                solutionScope
                    .ProjectPaths);

        if (missingProject is not null)
        {
            return LoadResult.Disabled(
                $"project not found: {missingProject}");
        }

        var restoreFailure
            = RestoreOnceIfAnyStale(
                solutionScope);

        if (restoreFailure is not null)
        {
            return LoadResult.Disabled(
                restoreFailure);
        }

        List<LoadedProject> loadedProjects
            = new();

        foreach (string projectPath in solutionScope.ProjectPaths)
        {
            var loadReason
                = LoadOneProject(
                    loadedProjects,
                    projectPath);

            if (loadReason is not null)
            {
                return LoadResult.Disabled(
                    loadReason);
            }
        }

        var topologicalLevels
            = TopologicalLevels(
                loadedProjects);

        if (topologicalLevels is null)
        {
            return LoadResult.Disabled(
                "project graph has a cycle");
        }

        var unresolvableExternalRef
            = UnresolvableExternalReference(
                loadedProjects);

        if (unresolvableExternalRef is not null)
        {
            return LoadResult.Disabled(
                $"a referenced project outside the loaded set has no build output: {unresolvableExternalRef}");
        }

        return LoadResult.Loaded(
            BuildModel(
                formattingScope,
                topologicalLevels));
    }

    // The first path in `projectPaths` that does not exist on disk, or null when
    // every path exists. Checked up-front so the restore-once decision sees a
    // complete project set.
    private static string? MissingProject(
        IReadOnlyList<string> projectPaths)
    {
        foreach (string projectPath in projectPaths)
        {
            if (!File.Exists(
                projectPath))
            {
                return projectPath;
            }
        }

        return null;
    }

    // Runs `dotnet restore` exactly once for the whole solution, IF any project's
    // assets file is missing or older than its governing inputs. Returns null on
    // success or when no restore was needed, else a disabling reason. A no-op
    // restore — already up to date — does not bump the assets file's mtime, so a
    // per-project IsAssetsStale loop would re-fire the restore for every
    // already-fresh project. The up-front decision avoids that quadratic.
    private static string? RestoreOnceIfAnyStale(
        SolutionScope solutionScope)
    {
        if (!AnyAssetsStale(
            solutionScope
                .ProjectPaths))
        {
            return null;
        }

        var restoreTarget
            = solutionScope.SolutionPath ?? solutionScope.ProjectPaths[0];

        return RestoreInvoker.Restore(
            restoreTarget)
            ? null
            : $"dotnet restore failed for {restoreTarget}";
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

    private static string? LoadOneProject(
        List<LoadedProject> loadedProjects,
        string projectPath)
    {
        var assetsPath
            = RestoreInvoker.AssetsPathFor(
                projectPath);

        if (!File.Exists(
            assetsPath))
        {
            return $"no restore output for {projectPath}";
        }

        loadedProjects
            .Add(
                new LoadedProject(
                    AssetsFile.Parse(
                        assetsPath),
                    ProjectFile.Parse(
                        projectPath)));

        return null;
    }

    // Kahn's algorithm, grouped by level. Returns null when a cycle is detected
    // (rare — MSBuild rejects cyclic project graphs, so the loader would only
    // see one from a deliberately malformed solution). On success the result is
    // a list of LEVELS: each level depends only on earlier levels, so projects
    // within one level can build in parallel. Level 0 is the leaves (no in-set
    // ProjectReferences); each subsequent level depends on the previous.
    private static List<List<LoadedProject>>? TopologicalLevels(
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

        Dictionary<string, int> indegree
            = new(
                StringComparer.Ordinal);

        Dictionary<string, List<string>> dependents
            = new(
                StringComparer.Ordinal);

        foreach (var loadedProject in loadedProjects)
        {
            indegree[loadedProject.Project.ProjectFilePath]
                = 0;

            dependents[loadedProject.Project.ProjectFilePath]
                = new List<string>();
        }

        foreach (var loadedProject in loadedProjects)
        {
            foreach (var referencedProjectPath in loadedProject.Project.ProjectReferencePaths)
            {
                if (!byPath
                    .ContainsKey(
                        referencedProjectPath))
                {
                    // Out-of-set; handled separately as a metadata reference.
                    continue;
                }

                dependents[referencedProjectPath]
                    .Add(
                        loadedProject
                            .Project
                            .ProjectFilePath);

                indegree[loadedProject.Project.ProjectFilePath]++;
            }
        }

        var currentLevel
            = loadedProjects
                .Where(loadedProject => indegree[loadedProject.Project.ProjectFilePath] == 0)
                .Select(
                    loadedProject =>
                        loadedProject
                            .Project
                            .ProjectFilePath)
                .ToList();

        List<List<LoadedProject>> levels
            = new();

        var processedCount
            = 0;

        while (currentLevel.Count > 0)
        {
            levels
                .Add(
                    currentLevel
                        .Select(path => byPath[path])
                        .ToList());

            processedCount
                += currentLevel
                    .Count;

            List<string> nextLevel
                = new();

            foreach (var path in currentLevel)
            {
                foreach (var dependentPath in dependents[path])
                {
                    if (--indegree[dependentPath] == 0)
                    {
                        nextLevel
                            .Add(
                                dependentPath);
                    }
                }
            }

            currentLevel
                = nextLevel;
        }

        if (processedCount != loadedProjects.Count)
        {
            // A cycle remains.
            return null;
        }

        return levels;
    }

    // An in-set project reference resolves to a CompilationReference — same-TFM
    // first, then the project's nearest base TFM. An out-of-set reference falls
    // back to its build-output DLL (only resolution available without loading
    // the project's own assets). A reference that resolves to nothing is
    // silently dropped: the rewriter's safety gate will then leave anything
    // unresolved alone — preferable to failing the whole load on a single
    // weakly-coupled project reference.
    private static void AddProjectReference(
        ConcurrentDictionary<(string ProjectFilePath, string Moniker), CSharpCompilation> alreadyBuilt,
        Dictionary<string, LoadedProject> inSetByPath,
        string referencedProjectPath,
        List<MetadataReference> references,
        TargetFramework targetFramework)
    {
        if (inSetByPath.TryGetValue(referencedProjectPath, out var referencedProject))
        {
            var matched
                = MatchedTargetFramework(
                    referencedProject,
                    targetFramework);

            if (matched is { } matchedTargetFramework
                && alreadyBuilt.TryGetValue((referencedProjectPath, matchedTargetFramework.Moniker), out var referencedCompilation))
            {
                references
                    .Add(
                        referencedCompilation
                            .ToMetadataReference());
            }

            return;
        }

        var externalAssembly
            = ExternalProjectReferenceAssembly(
                referencedProjectPath,
                targetFramework);

        if (externalAssembly is null)
        {
            return;
        }

        references
            .Add(
                MetadataReferenceCache.Get(
                    externalAssembly));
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
        foreach (var frameworkReferenceUse in loadedProject.Assets.FrameworkReferences)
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

    private static CSharpCompilation BuildCompilation(
        ConcurrentDictionary<(string ProjectFilePath, string Moniker), CSharpCompilation> alreadyBuilt,
        Dictionary<string, LoadedProject> inSetByPath,
        LoadedProject loadedProject,
        TargetFramework targetFramework)
    {
        var cSharpParseOptions
            = new CSharpParseOptions()
                .WithPreprocessorSymbols(
                    PreprocessorSymbols.For(
                        loadedProject
                            .Project
                            .DefineConstantsFor(
                                targetFramework),
                        targetFramework));

        var syntaxTrees
            = loadedProject
                .Project
                .CompileFiles
                .Where(
                    File.Exists)
                .Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), cSharpParseOptions, file))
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

        var references
            = ReferencesFor(
                alreadyBuilt,
                inSetByPath,
                loadedProject,
                targetFramework);

        // Prefer the MSBuild-resolved AssemblyName (from project.restore.projectName
        // in assets.json — picks up <AssemblyName> overrides + SDK defaults like
        // Directory.Build.props's `$(BaseNamespace).$(MSbuildProjectName)`) so
        // [InternalsVisibleTo("X")] matches the actual consuming assembly. Fall
        // back to the project's filename stem only when assets had no name (a
        // weakly-restored project, or our own tests that fabricate assets).
        return CSharpCompilation.Create(
            assemblyName: loadedProject.Assets.AssemblyName ?? Path.GetFileNameWithoutExtension(loadedProject.Project.ProjectFilePath),
            options: new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: loadedProject
                    .Project
                    .NullableContextOptions),
            references: references,
            syntaxTrees: syntaxTrees);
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
                ? File.ReadAllText(
                    generatedFile)
                : string.Concat(
                    SdkImplicitUsings
                        .Select(@namespace => $"global using global::{@namespace};\n"));

        return CSharpSyntaxTree.ParseText(
            source,
            cSharpParseOptions,
            path: generatedFile ?? "(csf implicit global usings).g.cs");
    }

    private static string? GeneratedGlobalUsingsFile(
        LoadedProject loadedProject,
        TargetFramework targetFramework)
    {
        var objDirectory
            = Path.Combine(
                Path.GetDirectoryName(
                    loadedProject
                        .Project
                        .ProjectFilePath)!,
                "obj");

        if (!Directory.Exists(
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
            .OrderByDescending(file => file.Contains($"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .FirstOrDefault();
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
            = string.Concat(
                loadedProject
                    .Project
                    .InternalsVisibleToAssemblies
                    .Select(assemblyName => $"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"{assemblyName}\")]\n"));

        return CSharpSyntaxTree.ParseText(
            source,
            cSharpParseOptions,
            path: "(csf internals visible to).g.cs");
    }

    private static List<MetadataReference> ReferencesFor(
        ConcurrentDictionary<(string ProjectFilePath, string Moniker), CSharpCompilation> alreadyBuilt,
        Dictionary<string, LoadedProject> inSetByPath,
        LoadedProject loadedProject,
        TargetFramework targetFramework)
    {
        List<string> dllCandidates
            = new();

        // Ref-pack BCL first so it wins the dedup race against any NuGet facade
        // that ships a same-name netstandard DLL.
        foreach (var refAssembly in FrameworkReferences.RefAssemblies(targetFramework))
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
        foreach (var frameworkReferenceUse in AdditionalFrameworkReferences(loadedProject, targetFramework))
        {
            foreach (var refAssembly in FrameworkReferences.RefAssembliesFor(frameworkReferenceUse, targetFramework))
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
            = FrameworkReferences.SharedFrameworkAssembliesByName(
                targetFramework);

        foreach (var assetsReference in loadedProject.Assets.References)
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

        var references
            = DeduplicateBySimpleAssemblyName(
                dllCandidates)
                .Where(
                    File.Exists)
                .Select(
                    MetadataReferenceCache.Get)
                .ToList();

        foreach (var referencedProjectPath in TransitiveProjectReferences(inSetByPath, loadedProject))
        {
            AddProjectReference(
                alreadyBuilt,
                inSetByPath,
                referencedProjectPath,
                references,
                targetFramework);
        }

        return references;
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
            = Path.GetFileNameWithoutExtension(
                packageReferencePath);

        return sharedFrameworkByName
            .TryGetValue(
                simpleName,
                out var refPackDll)
            ? refPackDll
            : packageReferencePath;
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

        Queue<string> pending
            = new(
                loadedProject
                    .Project
                    .ProjectReferencePaths);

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

            foreach (var transitivePath in referencedProject.Project.ProjectReferencePaths)
            {
                pending
                    .Enqueue(
                        transitivePath);
            }
        }

        return ordered;
    }

    private static void BuildLevelEntry(
        ConcurrentDictionary<(string ProjectFilePath, string Moniker), CSharpCompilation> alreadyBuilt,
        Dictionary<string, LoadedProject> inSetByPath,
        LoadedProject loadedProject,
        ConcurrentBag<ProjectCompilation> projectCompilations)
    {
        foreach (var targetFramework in OrderedTargetFrameworks(loadedProject.Project))
        {
            var cSharpCompilation
                = BuildCompilation(
                    alreadyBuilt,
                    inSetByPath,
                    loadedProject,
                    targetFramework);

            alreadyBuilt[(loadedProject.Project.ProjectFilePath, targetFramework.Moniker)]
                = cSharpCompilation;

            projectCompilations
                .Add(
                    new ProjectCompilation(
                        cSharpCompilation,
                        loadedProject
                            .Project,
                        targetFramework));
        }
    }

    private static IEnumerable<TargetFramework> OrderedTargetFrameworks(
        ProjectFile projectFile)
        => projectFile
            .TargetFrameworks
            .OrderBy(
                targetFramework => targetFramework.Moniker,
                StringComparer.Ordinal);

    private static WorkspaceModel BuildModel(
        IReadOnlyList<string> formattingScope,
        List<List<LoadedProject>> topologicalLevels)
    {
        var allProjects
            = topologicalLevels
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
        // is a ConcurrentDictionary; CompilationReference creation is
        // thread-safe; MetadataReferenceCache.Get is already documented
        // thread-safe. Cross-level dependencies are honoured by the outer
        // sequential loop.
        ConcurrentDictionary<(string ProjectFilePath, string Moniker), CSharpCompilation> alreadyBuilt
            = new();

        ConcurrentBag<ProjectCompilation> projectCompilations
            = new();

        foreach (var level in topologicalLevels)
        {
            Parallel.ForEach(
                level,
                loadedProject => BuildLevelEntry(alreadyBuilt, inSetByPath, loadedProject, projectCompilations));
        }

        // Sort the output by (project path, TFM moniker) so the Compilations
        // list is deterministic regardless of which level a project landed in
        // or which thread inside a level built it first.
        return new WorkspaceModel(
            projectCompilations
                .OrderBy(
                    projectCompilation =>
                        projectCompilation
                            .Project
                            .ProjectFilePath,
                    StringComparer.Ordinal)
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
                .ToList());
    }

    // The referenced project's TFM that best matches `targetFramework`: exact
    // moniker first, then the base moniker (e.g. net9.0-windows → net9.0). Returns
    // null when neither resolves — the reference is then unresolvable and the
    // caller drops it (mirrors MSBuild's "compatible TargetFramework" rule).
    private static TargetFramework? MatchedTargetFramework(
        LoadedProject referencedProject,
        TargetFramework targetFramework)
    {
        foreach (var candidate in referencedProject.Project.TargetFrameworks)
        {
            if (candidate.Moniker == targetFramework.Moniker)
            {
                return candidate;
            }
        }

        foreach (var candidate in referencedProject.Project.TargetFrameworks)
        {
            if (candidate.Moniker == targetFramework.BaseMoniker)
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool ResolvesForAnyOwnTfm(
        LoadedProject loadedProject,
        string referencedProjectPath)
    {
        foreach (var targetFramework in loadedProject.Project.TargetFrameworks)
        {
            if (ExternalProjectReferenceAssembly(
                    referencedProjectPath,
                    targetFramework) is not null)
            {
                return true;
            }
        }

        return false;
    }

    // True when the DLL's immediate parent directory is the TFM (or base TFM)
    // moniker — the SDK output layout bin/<Config>/<TFM>/.
    private static bool TfmDirectoryMatches(
        string dllPath,
        TargetFramework targetFramework)
    {
        var parentName
            = Path.GetFileName(
                Path.GetDirectoryName(
                    dllPath));

        return parentName == targetFramework.Moniker
            || parentName == targetFramework.BaseMoniker;
    }

    // Walks every project's out-of-set ProjectReferences and verifies each
    // resolves to a build-output DLL for at least one of the referrer's TFMs.
    // Returns the first unresolvable path on failure, null when every external
    // reference resolves. An unresolvable out-of-set reference would silently
    // hide types in the referrer's compilation — the safety gate would only
    // partially catch the fallout — so the loader fails loud instead.
    private static string? UnresolvableExternalReference(
        IReadOnlyList<LoadedProject> loadedProjects)
    {
        var inSetByPath
            = loadedProjects
                .Select(
                    loadedProject =>
                        loadedProject
                            .Project
                            .ProjectFilePath)
                .ToHashSet(
                    StringComparer.Ordinal);

        foreach (var loadedProject in loadedProjects)
        {
            foreach (var referencedProjectPath in loadedProject.Project.ProjectReferencePaths)
            {
                if (inSetByPath.Contains(referencedProjectPath))
                {
                    continue;
                }

                if (ResolvesForAnyOwnTfm(loadedProject, referencedProjectPath))
                {
                    continue;
                }

                return referencedProjectPath;
            }
        }

        return null;
    }

    /// <summary>
    /// A parsed project paired with its restored package-assets file. Pairing avoids
    /// the parallel-list bug class — every project carries the assets it actually
    /// compiles against.
    /// </summary>
    private sealed record LoadedProject(
        AssetsFile Assets,
        ProjectFile Project);
}
