using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// What a <see cref="WorkspaceSession"/> compares on each use, through <see cref="WorkspaceSession.Use"/>
/// with a loader of the tests' own over a project folder on disk: an edited source is parsed
/// again into the model without a load; a source added or removed, a project input changed or
/// appearing (in the folder, above it, in a sub-folder), a changed environment or project set
/// load the workspace again; and nothing changed gives the model as it is.
/// </summary>
public sealed class WorkspaceSessionFreshnessTests
    : IDisposable
{
    private int _loads;

    private readonly string _projectFolder;

    private readonly string _projectPath;

    private readonly string _root;

    private readonly WorkspaceSession _session;

    public WorkspaceSessionFreshnessTests()
    {
        _root
            = Directory
                .CreateTempSubdirectory(
                    "csf-session-fresh-")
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

        Write(
            "B.cs",
            "namespace N;\npublic class B\n{\n}\n");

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
    public void A_Changed_Assets_File_Loads_Again()
    {
        Directory
            .CreateDirectory(
                Path
                    .Combine(
                        _projectFolder,
                        "obj"));

        var assetsPath
            = Path
                .Combine(
                    _projectFolder,
                    "obj",
                    "project.assets.json");

        File
            .WriteAllText(
                assetsPath,
                "{}");

        Use();

        File
            .WriteAllText(
                assetsPath,
                "{ \"version\": 3 }");

        AssertLoadedAgain(
            "project.assets.json changed");
    }

    [Fact]
    public void A_Changed_Environment_Loads_Again()
    {
        var name
            = $"CSF_TEST_WARM_{Guid.NewGuid():N}";

        try
        {
            Use();

            Environment
                .SetEnvironmentVariable(
                    name,
                    "1");

            AssertLoadedAgain(
                "the environment changed");
        }
        finally
        {
            Environment
                .SetEnvironmentVariable(
                    name,
                    null);
        }
    }

    [Fact]
    public void A_Changed_Project_File_Loads_Again()
    {
        Use();

        File
            .WriteAllText(
                _projectPath,
                """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework><LangVersion>8</LangVersion></PropertyGroup></Project>""");

        AssertLoadedAgain(
            "App.csproj changed");
    }

    [Fact]
    public void A_Changed_Project_Set_Loads_Again()
    {
        Use();

        var warmWorkspace
            = _session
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
                            _projectPath,
                            Path
                                .Combine(
                                    _root,
                                    "Other",
                                    "Other.csproj")
                        ],
                        SolutionPath: null));

        Assert
            .Equal(
                WorkspaceUse.Loaded,
                warmWorkspace
                    .Use);

        Assert
            .Equal(
                "the project set changed",
                warmWorkspace
                    .Reason);
    }

    [Fact]
    public void A_Directory_Build_Props_Appearing_Above_The_Project_Loads_Again()
    {
        Use();

        File
            .WriteAllText(
                Path
                    .Combine(
                        _root,
                        "Directory.Build.props"),
                "<Project />");

        AssertLoadedAgain(
            "Directory.Build.props changed");
    }

    [Fact]
    public void A_Source_File_Added_Loads_Again()
    {
        Use();

        Write(
            "C.cs",
            "namespace N;\npublic class C\n{\n}\n");

        AssertLoadedAgain(
            "a file was added or removed",
            "C.cs changed");
    }

    [Fact]
    public void A_Source_File_Removed_Loads_Again()
    {
        Use();

        File
            .Delete(
                Path
                    .Combine(
                        _projectFolder,
                        "B.cs"));

        AssertLoadedAgain(
            "a file was added or removed",
            "B.cs changed");
    }

    [Fact]
    public void An_Edited_Source_Is_Parsed_Again_Without_A_Load()
    {
        var first
            = Use();

        Write(
            "A.cs",
            "namespace N;\npublic class A\n{\n    public int F() => 1;\n}\n");

        var second
            = Use();

        Assert
            .Equal(
                WorkspaceUse.Refreshed,
                second
                    .Use);

        Assert
            .Equal(
                1,
                second
                    .RefreshedFileCount);

        Assert
            .Equal(
                1,
                _loads);

        Assert
            .Equal(
                1,
                _session
                    .RefreshCountForTesting);

        Assert
            .NotSame(
                first
                    .LoadResult
                    .Model,
                second
                    .LoadResult
                    .Model);

        Assert
            .Contains(
                "public int F() => 1;",
                second
                    .LoadResult
                    .Model!
                    .Compilations[0]
                    .SyntaxTreeFor(
                        Path
                            .Combine(
                                _projectFolder,
                                "A.cs"))!
                    .ToString());

        Assert
            .Equal(
                first.Snapshot.Version + 1,
                second
                    .Snapshot
                    .Version);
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
    public void An_Editorconfig_Appearing_In_A_Sub_Folder_Loads_Again()
    {
        Use();

        Directory
            .CreateDirectory(
                Path
                    .Combine(
                        _projectFolder,
                        "sub"));

        File
            .WriteAllText(
                Path
                    .Combine(
                        _projectFolder,
                        "sub",
                        ".editorconfig"),
                "[*.cs]\nindent_size = 2\n");

        AssertLoadedAgain(
            "a file was added or removed",
            ".editorconfig changed");
    }

    // The per-use staleness check and the folder watcher both notice a new or deleted file;
    // whichever runs first names the reason, so a test about such a file accepts either the
    // check's wording or the watcher's ("<path> changed"). Both are true.
    private void AssertLoadedAgain(
        params string[] acceptableReasons)
    {
        var warmWorkspace
            = Use();

        Assert
            .Equal(
                WorkspaceUse.Loaded,
                warmWorkspace
                    .Use);

        Assert
            .NotNull(
                warmWorkspace
                    .Reason);

        Assert
            .Contains(
                acceptableReasons,
                reason => warmWorkspace
                    .Reason
                    .Contains(
                        reason));

        Assert
            .Equal(
                2,
                _loads);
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
    public void Nothing_Changed_Gives_The_Same_Model()
    {
        var first
            = Use();

        var second
            = Use();

        Assert
            .Equal(
                WorkspaceUse.Loaded,
                first
                    .Use);

        Assert
            .Equal(
                WorkspaceUse.Reused,
                second
                    .Use);

        Assert
            .Same(
                first
                    .LoadResult
                    .Model,
                second
                    .LoadResult
                    .Model);

        Assert
            .Equal(
                1,
                _loads);
    }

    [Fact]
    public void The_Tracked_Files_Are_The_Sources_And_The_Project_Inputs()
    {
        var warmWorkspace
            = Use();

        // Two sources, the project file, and the absent inputs tracked beside it: the assets
        // and lock files, and the five ancestor inputs in each folder from the project's up.
        var ancestors
            = 0;

        for (
            var folder = _projectFolder;
            folder is not null;
            folder
                = Path
                    .GetDirectoryName(
                        folder))
        {
            ancestors++;
        }

        Assert
            .Equal(
                2
                    + 1
                    + 2
                    + 5 * ancestors,
                warmWorkspace
                    .Snapshot
                    .TrackedFileCount);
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

    // A load of the tests' own: the project's .cs files as they are on disk, in one compilation.
    private LoadResult FakeLoad(
        IReadOnlyList<string> formattingScope)
    {
        _loads++;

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
}
