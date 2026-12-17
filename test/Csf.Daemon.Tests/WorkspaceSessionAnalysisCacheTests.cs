using Csf.Workspace;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// The <see cref="WorkspaceAnalysisCache"/> a <see cref="WorkspaceSession"/> hands out with
/// every use: one object for the session's life, whose kept analysis is found again by a use
/// that gets the same model and lost by a use that refreshed or loaded it.
/// </summary>
public sealed class WorkspaceSessionAnalysisCacheTests
    : IDisposable
{
    private int _analyses;

    private readonly string _projectFolder;

    private readonly string _projectPath;

    private readonly string _root;

    private readonly WorkspaceSession _session;

    public WorkspaceSessionAnalysisCacheTests()
    {
        _root
            = Directory
                .CreateTempSubdirectory(
                    "csf-session-analyses-")
                .FullName;

        _projectFolder
            = Path
                .Combine(
                    _root,
                    "App");

        Directory
            .CreateDirectory(
                _projectFolder);

        _projectPath
            = Path
                .Combine(
                    _projectFolder,
                    "App.csproj");

        File
            .WriteAllText(
                _projectPath,
                """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup></Project>""");

        Write(
            "A.cs",
            "namespace N;\npublic class A\n{\n}\n");

        _session
            = new WorkspaceSession(
                _projectPath,
                [
                    Path
                        .Combine(
                            _projectFolder,
                            "A.cs")
                ]);
    }

    [Fact]
    public void A_Changed_Source_Drops_The_Kept_Analysis()
    {
        AnalysisThrough(
            Use());

        Write(
            "A.cs",
            "namespace N;\npublic class A\n{\n    public int X;\n}\n");

        var warmWorkspace
            = Use();

        Assert
            .Equal(
                WorkspaceUse.Refreshed,
                warmWorkspace
                    .Use);

        AnalysisThrough(
            warmWorkspace);

        Assert
            .Equal(
                2,
                _analyses);
    }

    private void Write(
        string name,
        string text)
        => File
            .WriteAllText(
                Path
                    .Combine(
                        _projectFolder,
                        name),
                text);

    [Fact]
    public void A_Load_Drops_The_Kept_Analysis()
    {
        AnalysisThrough(
            Use());

        File
            .WriteAllText(
                _projectPath,
                """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>""");

        var warmWorkspace
            = Use();

        Assert
            .Equal(
                WorkspaceUse.Loaded,
                warmWorkspace
                    .Use);

        AnalysisThrough(
            warmWorkspace);

        Assert
            .Equal(
                2,
                _analyses);
    }

    public void Dispose()
    {
        _session
            .Dispose();

        Directory
            .Delete(
                _root,
                recursive: true);
    }

    [Fact]
    public void The_Kept_Analysis_Is_Per_Reorder_Switch()
    {
        var warmWorkspace
            = Use();

        var model
            = warmWorkspace
                .LoadResult
                .Model!;

        warmWorkspace
            .Analyses
            .KeepReorderAnalysis(
                model,
                parameterReorderEnabled: true,
                Analysis(
                    model));

        Assert
            .Null(
                warmWorkspace
                    .Analyses
                    .ReorderAnalysisOf(
                        model,
                        parameterReorderEnabled: false));

        Assert
            .NotNull(
                warmWorkspace
                    .Analyses
                    .ReorderAnalysisOf(
                        model,
                        parameterReorderEnabled: true));
    }

    [Fact]
    public void Two_Uses_Of_An_Unchanged_Session_Share_The_Kept_Analysis()
    {
        var first
            = Use();

        var firstAnalysis
            = AnalysisThrough(
                first);

        var second
            = Use();

        Assert
            .Equal(
                WorkspaceUse.Reused,
                second
                    .Use);

        Assert
            .Same(
                first
                    .Analyses,
                second
                    .Analyses);

        Assert
            .Same(
                firstAnalysis,
                AnalysisThrough(
                    second));

        Assert
            .Equal(
                1,
                _analyses);
    }

    private WarmWorkspace Use()
        => _session
            .Use(
                [
                    Path
                        .Combine(
                            _projectFolder,
                            "A.cs")
                ],
                FakeLoad,
                new SolutionScope(
                    [
                        _projectPath
                    ],
                    SolutionPath: null));

    private LoadResult FakeLoad(
        IReadOnlyList<string> formattingScope)
    {
        var files
            = Directory
                .EnumerateFiles(
                    _projectFolder,
                    "*.cs",
                    SearchOption.AllDirectories)
                .Order(
                    StringComparer.Ordinal)
                .ToList();

        TargetFramework targetFramework
            = new(
                "net9.0");

        ProjectFile projectFile
            = new(
                CompileFiles: files,
                ConditionalDefineConstants: [],
                DefineConstants: [],
                ImplicitUsingsEnabled: false,
                InternalsVisibleToAssemblies: [],
                LangVersions: new Dictionary<TargetFramework, string>(),
                NullableContextOptions: NullableContextOptions.Enable,
                ProjectFilePath: _projectPath,
                ProjectReferences: [],
                TargetFrameworks: [
                    targetFramework
                ]);

        var compilation
            = CSharpCompilation
                .Create(
                    "App",
                    files
                        .Select(
                            file => CSharpSyntaxTree
                                .ParseText(
                                    File
                                        .ReadAllText(
                                            file),
                                    path: file)));

        return new LoadResult(
            new WorkspaceModel(
                Compilations: [
                    new ProjectCompilation(
                        compilation,
                        projectFile,
                        targetFramework)
                ],
                DeclaredProjects: [
                    projectFile
                ],
                FormattingScope: formattingScope,
                LoadOutcomes: [
                    new ProjectLoadOutcome(
                        projectFile,
                        ProjectSoundness.Sound,
                        null)
                ],
                Universe: files));
    }

    // What the pre-pass does with the cache: the kept analysis for this model, else a new
    // one, kept. Counts the analyses made.
    private WorkspaceReorderAnalysis AnalysisThrough(
        WarmWorkspace warmWorkspace)
    {
        var model
            = warmWorkspace
                .LoadResult
                .Model!;

        if (warmWorkspace
                .Analyses
                .ReorderAnalysisOf(
                    model,
                    parameterReorderEnabled: true) is { } kept)
        {
            return kept;
        }

        var analysis
            = Analysis(
                model);

        warmWorkspace
            .Analyses
            .KeepReorderAnalysis(
                model,
                parameterReorderEnabled: true,
                analysis);

        return analysis;
    }

    private WorkspaceReorderAnalysis Analysis(
        WorkspaceModel model)
    {
        _analyses++;

        return new WorkspaceReorderAnalysis(
            null,
            model,
            new Dictionary<string, string>(),
            []);
    }
}
