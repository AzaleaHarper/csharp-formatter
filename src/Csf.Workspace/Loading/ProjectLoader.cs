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

        var assetsFiles = new List<AssetsFile>();

        var projectFiles = new List<ProjectFile>();

        foreach (var projectPath in solutionScope.ProjectPaths)
        {
            var disabledReason = LoadProject(
                assetsFiles,
                projectFiles,
                projectPath,
                solutionScope);

            if (disabledReason is not null)
            {
                return LoadResult.Disabled(
                    disabledReason);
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

    private static string? LoadProject(
        List<AssetsFile> assetsFiles,
        List<ProjectFile> projectFiles,
        string projectPath,
        SolutionScope solutionScope)
    {
        if (!File.Exists(
            projectPath))
        {
            return $"project not found: {projectPath}";
        }

        var restoreTarget = solutionScope.SolutionPath ?? projectPath;

        if (RestoreInvoker.IsAssetsStale(projectPath))
        {
            if (!RestoreInvoker.Restore(
                restoreTarget))
            {
                return $"dotnet restore failed for {projectPath}";
            }
        }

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

    private static void AddPackageReference(
        AssetsReference assetsReference,
        HashSet<string> dllPaths,
        TargetFramework targetFramework)
    {
        if (assetsReference.TargetFramework != targetFramework)
        {
            return;
        }

        dllPaths
            .Add(
                assetsReference
                .DllPath);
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

        var compilations
            = targetFrameworks
                .Select(targetFramework => BuildCompilation(assetsFiles, externalReferences, projectFiles, targetFramework))
                .ToList();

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
        var dllPaths = new HashSet<string>(
            StringComparer.Ordinal);

        foreach (var refAssembly in FrameworkReferences.RefAssemblies(targetFramework))
        {
            dllPaths
                .Add(
                    refAssembly);
        }

        foreach (var assetsFile in assetsFiles)
        {
            foreach (var assetsReference in assetsFile.References)
            {
                AddPackageReference(
                    assetsReference,
                    dllPaths,
                    targetFramework);
            }
        }

        foreach (string externalReference in externalReferences)
        {
            dllPaths
                .Add(
                    externalReference);
        }

        return dllPaths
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
