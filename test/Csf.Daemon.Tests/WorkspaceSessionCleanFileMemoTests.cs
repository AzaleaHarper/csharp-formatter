using Csf.Workspace;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// The <see cref="CleanFileMemo"/> a <see cref="WorkspaceSession"/> hands out with every use:
/// one object for the session's life, kept across a refresh (the entries of files outside the
/// edit's cone are still good: their keys name the compilation instances the refresh kept) and
/// cleared by a load (every compilation is new, so no entry could be found again).
/// </summary>
public sealed class WorkspaceSessionCleanFileMemoTests
    : IDisposable
{
    private static readonly CleanFileKey AnyKey
        = new(
            Guid.NewGuid(),
            string.Empty,
            "Utf8NoBom:00",
            "settings");

    private readonly string _projectFolder;

    private readonly string _projectPath;

    private readonly string _root;

    private readonly WorkspaceSession _session;

    public WorkspaceSessionCleanFileMemoTests()
    {
        _root
            = Directory
                .CreateTempSubdirectory(
                    "csf-session-clean-")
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
    public void A_Changed_Source_Keeps_The_Clean_Files()
    {
        RecordThrough(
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

        Assert
            .Equal(
                1,
                warmWorkspace
                    .Analyses
                    .CleanFiles
                    .Count);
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
    public void A_Load_Clears_The_Clean_Files()
    {
        RecordThrough(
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

        Assert
            .Equal(
                0,
                warmWorkspace
                    .Analyses
                    .CleanFiles
                    .Count);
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
    public void Two_Uses_Of_An_Unchanged_Session_Share_The_Memo()
    {
        var first
            = Use();

        RecordThrough(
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
                    .Analyses
                    .CleanFiles,
                second
                    .Analyses
                    .CleanFiles);

        Assert
            .True(
                second
                    .Analyses
                    .CleanFiles
                    .IsKnownClean(
                        Path
                            .Combine(
                                _projectFolder,
                                "A.cs"),
                        AnyKey,
                        out _));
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

    private void RecordThrough(
        WarmWorkspace warmWorkspace)
        => warmWorkspace
            .Analyses
            .CleanFiles
            .Record(
                Path
                    .Combine(
                        _projectFolder,
                        "A.cs"),
                AnyKey,
                []);
}
