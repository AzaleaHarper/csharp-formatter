using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Workspace.Loading;

/// <summary>
/// Orchestrates project loading: locates the file universe, parses each project,
/// restores when stale, parses restore output, and builds one
/// <see cref="TfmCompilation"/> per distinct target framework.
/// <para>
/// This class never throws — any failure to obtain a complete reference set returns a
/// <see cref="LoadResult"/> whose <see cref="LoadResult.DisabledReason"/> is non-null,
/// instructing the caller to skip parameter reordering for the whole run.
/// </para>
/// </summary>
public static class ProjectLoader
{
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
        var seenSimpleNames = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase);

        var deduped = new List<string>();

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
        var binDirectory = Path.Combine(
            Path.GetDirectoryName(
                Path.GetFullPath(
                    projectPath))!,
            "bin");

        if (!Directory.Exists(
            binDirectory))
        {
            return null;
        }

        var assemblyFileName = Path.GetFileNameWithoutExtension(projectPath) + ".dll";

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
        var solutionScope = SolutionLocator.Locate(
            formattingScope);

        if (solutionScope.ProjectPaths.Count == 0)
        {
            return LoadResult.Disabled(
                "no project found for the formatted files");
        }

        var missingProject = MissingProject(
            solutionScope
                .ProjectPaths);

        if (missingProject is not null)
        {
            return LoadResult.Disabled(
                $"project not found: {missingProject}");
        }

        var restoreFailure = RestoreOnceIfAnyStale(
            solutionScope);

        if (restoreFailure is not null)
        {
            return LoadResult.Disabled(
                restoreFailure);
        }

        var assetsFiles = new List<AssetsFile>();

        var projectFiles = new List<ProjectFile>();

        foreach (string projectPath in solutionScope.ProjectPaths)
        {
            var loadReason = LoadOneProject(
                assetsFiles,
                projectFiles,
                projectPath);

            if (loadReason is not null)
            {
                return LoadResult.Disabled(
                    loadReason);
            }
        }

        var externalReferences = ExternalReferences(
            projectFiles);

        if (externalReferences is null)
        {
            return LoadResult.Disabled(
                "a referenced project outside the loaded set has no build output");
        }

        return LoadResult.Loaded(
            BuildModel(
                assetsFiles,
                externalReferences,
                formattingScope,
                projectFiles));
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

        var restoreTarget = solutionScope.SolutionPath ?? solutionScope.ProjectPaths[0];

        return RestoreInvoker.Restore(
            restoreTarget)
            ? null
            : $"dotnet restore failed for {restoreTarget}";
    }

    private static string? LoadOneProject(
        List<AssetsFile> assetsFiles,
        List<ProjectFile> projectFiles,
        string projectPath)
    {
        var assetsPath = RestoreInvoker.AssetsPathFor(
            projectPath);

        if (!File.Exists(
            assetsPath))
        {
            return $"no restore output for {projectPath}";
        }

        projectFiles
            .Add(
                ProjectFile.Parse(
                projectPath));

        assetsFiles
            .Add(
                AssetsFile.Parse(
                assetsPath));

        return null;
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

    private static TfmCompilation BuildCompilation(
        List<AssetsFile> assetsFiles,
        List<string> externalReferences,
        List<ProjectFile> projectFiles,
        TargetFramework targetFramework)
    {
        var seenFilePaths = new HashSet<string>(
            StringComparer.Ordinal);

        var syntaxTrees
            = projectFiles
                .Where(
                    projectFile =>
                    projectFile
                        .TargetFrameworks
                        .Contains(
                            targetFramework))
                .SelectMany(projectFile => ParseProjectTrees(projectFile, seenFilePaths, targetFramework))
                .ToList();

        var references = ReferencesFor(
            assetsFiles,
            externalReferences,
            targetFramework);

        var cSharpCompilation = CSharpCompilation.Create(
            assemblyName: $"Csf.Workspace.FileSet.{targetFramework
                .Moniker}",
            options: new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary),
            references: references,
            syntaxTrees: syntaxTrees);

        return new TfmCompilation(
            cSharpCompilation,
            targetFramework);
    }

    private static WorkspaceModel BuildModel(
        List<AssetsFile> assetsFiles,
        List<string> externalReferences,
        IReadOnlyList<string> formattingScope,
        List<ProjectFile> projectFiles)
    {
        var universe
            = projectFiles
                .SelectMany(
                    projectFile =>
                    projectFile
                        .CompileFiles)
                .Distinct(
                    StringComparer.Ordinal)
                .OrderBy(
                    file => file,
                    StringComparer.Ordinal)
                .ToList();

        var targetFrameworks
            = projectFiles
                .SelectMany(
                    projectFile =>
                    projectFile
                        .TargetFrameworks)
                .Distinct()
                .OrderBy(
                    targetFramework =>
                    targetFramework
                        .Moniker,
                    StringComparer.Ordinal)
                .ToList();

        // Each per-TFM CSharpCompilation.Create is independent: it owns its own
        // syntax-tree set, its own reference set, and MetadataReferenceCache is
        // already concurrent-safe. Parallel.For across distinct TFMs preserves the
        // moniker-sorted output ordering and is the biggest single perf win on
        // multi-targeting solutions.
        var compilations = new TfmCompilation[targetFrameworks.Count];

        Parallel.For(
            0,
            targetFrameworks
                .Count,
            index => compilations[index] = BuildCompilation(assetsFiles, externalReferences, projectFiles, targetFrameworks[index]));

        return new WorkspaceModel(
            compilations,
            formattingScope,
            universe);
    }

    // For each out-of-set ProjectReference, the build-output DLLs across every
    // distinct solution TFM. Returns null when an external project has no build
    // output for a TFM that needs it — the caller then disables the run.
    private static List<string>? ExternalReferences(
        IReadOnlyList<ProjectFile> projectFiles)
    {
        var loadedPaths = new HashSet<string>(
            projectFiles
                .Select(
                    projectFile =>
                    projectFile
                        .ProjectFilePath),
            StringComparer.Ordinal);

        var resolvedPaths = new HashSet<string>(
            StringComparer.Ordinal);

        var targetFrameworks
            = projectFiles
                .SelectMany(
                    projectFile =>
                    projectFile
                        .TargetFrameworks)
                .Distinct()
                .ToList();

        var references = new List<string>();

        foreach (var projectFile in projectFiles)
        {
            foreach (var referencePath in projectFile.ProjectReferencePaths)
            {
                if (loadedPaths.Contains(referencePath))
                {
                    continue;
                }

                if (!resolvedPaths
                    .Add(
                        referencePath))
                {
                    continue;
                }

                if (!ResolveExternalReference(
                    referencePath,
                    references,
                    targetFrameworks))
                {
                    return null;
                }
            }
        }

        return references;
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

    private static IEnumerable<SyntaxTree> ParseProjectTrees(
        ProjectFile projectFile,
        HashSet<string> seenFilePaths,
        TargetFramework targetFramework)
    {
        var cSharpParseOptions
            = new CSharpParseOptions()
                .WithPreprocessorSymbols(
                    PreprocessorSymbols.For(
                    projectFile
                        .DefineConstantsFor(
                            targetFramework),
                    targetFramework));

        return projectFile
            .CompileFiles
            .Where(
                File.Exists)
            .Where(
                seenFilePaths
                .Add)
            .Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), cSharpParseOptions, file));
    }

    private static List<MetadataReference> ReferencesFor(
        List<AssetsFile> assetsFiles,
        IReadOnlyList<string> externalReferences,
        TargetFramework targetFramework)
    {
        var orderedCandidates = new List<string>();

        // Ref-pack BCL first so it wins the dedup race.
        foreach (var refAssembly in FrameworkReferences.RefAssemblies(targetFramework))
        {
            orderedCandidates
                .Add(
                    refAssembly);
        }

        foreach (var assetsFile in assetsFiles)
        {
            foreach (var assetsReference in assetsFile.References)
            {
                var packageReferencePath = PackageReferencePathOrNull(
                    assetsReference,
                    targetFramework);

                if (packageReferencePath is not null)
                {
                    orderedCandidates
                        .Add(
                            packageReferencePath);
                }
            }
        }

        foreach (string externalReference in externalReferences)
        {
            orderedCandidates
                .Add(
                    externalReference);
        }

        return DeduplicateBySimpleAssemblyName(
            orderedCandidates)
            .Where(
                File.Exists)
            .Select(
                MetadataReferenceCache.Get)
            .ToList();
    }

    private static bool ResolveExternalReference(
        string referencePath,
        List<string> references,
        IReadOnlyList<TargetFramework> targetFrameworks)
    {
        var resolvedAny = false;

        foreach (var targetFramework in targetFrameworks)
        {
            var assembly = ExternalProjectReferenceAssembly(
                referencePath,
                targetFramework);

            if (assembly is null)
            {
                continue;
            }

            references
                .Add(
                    assembly);

            resolvedAny = true;
        }

        // An external project must produce an assembly for at least one solution
        // TFM, or its types stay unresolved and the reorder would be unsound.
        return resolvedAny;
    }

    // True when the DLL's immediate parent directory is the TFM (or base TFM)
    // moniker — the SDK output layout bin/<Config>/<TFM>/.
    private static bool TfmDirectoryMatches(
        string dllPath,
        TargetFramework targetFramework)
    {
        var parentName = Path.GetFileName(
            Path.GetDirectoryName(
                dllPath));

        return parentName == targetFramework.Moniker
            || parentName == targetFramework.BaseMoniker;
    }
}
