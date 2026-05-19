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

        var outOfSetReference = OutOfSetReference(
            projectFiles);

        if (outOfSetReference is not null)
        {
            return LoadResult.Disabled(
                $"project references a project outside the loaded set: {outOfSetReference}");
        }

        return LoadResult.Loaded(
            BuildModel(
                assetsFiles,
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

    private static WorkspaceModel BuildModel(
        List<AssetsFile> assetsFiles,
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
                .Select(targetFramework => BuildCompilation(assetsFiles, projectFiles, targetFramework))
                .ToList();

        return new WorkspaceModel(
            compilations,
            formattingScope,
            universe);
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

    private static List<MetadataReference> ReferencesFor(
        List<AssetsFile> assetsFiles,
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

        return dllPaths
            .Where(
                File.Exists)
            .Select(
                MetadataReferenceCache.Get)
            .ToList();
    }

    private static string? OutOfSetReference(
        IReadOnlyList<ProjectFile> projectFiles)
    {
        var loadedPaths = new HashSet<string>(
            projectFiles
                .Select(
                    projectFile =>
                    projectFile
                        .ProjectFilePath),
            StringComparer.Ordinal);

        foreach (var projectFile in projectFiles)
        {
            foreach (var referencePath in projectFile.ProjectReferencePaths)
            {
                if (!loadedPaths
                    .Contains(
                        referencePath))
                {
                    return referencePath;
                }
            }
        }

        return null;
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
}
