using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class SolutionLocatorTests
{
    [Fact]
    public void Locate_Falls_Back_To_The_Owning_Project_When_No_Sln_Exists()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "Lib.csproj");

            File
                .WriteAllText(
                    projectPath,
                    "<Project />");

            var sourcePath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "Thing.cs");

            File
                .WriteAllText(
                    sourcePath,
                    "class Thing { }");

            var solutionScope
                = SolutionLocator
                    .Locate(
                        [
                            sourcePath
                        ]);

            Assert
                .Null(
                    solutionScope
                        .SolutionPath);

            Assert
                .Equal(
                    [
                        Path
                            .GetFullPath(
                                projectPath)
                    ],
                    solutionScope
                        .ProjectPaths);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // An empty solution above the files (new, or emptied) made the scope empty: every file
    // formatted without type information, and nothing said so.
    [Fact]
    public void Locate_Falls_Back_To_The_Owning_Project_When_The_Nearest_Solution_Lists_No_Project()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            File
                .WriteAllText(
                    Path
                        .Combine(
                            directoryInfo
                                .FullName,
                            "Empty.slnx"),
                    "<Solution>\n</Solution>\n");

            var projectPath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "Lib.csproj");

            File
                .WriteAllText(
                    projectPath,
                    "<Project />");

            var sourcePath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "Thing.cs");

            File
                .WriteAllText(
                    sourcePath,
                    "class Thing { }");

            var solutionScope
                = SolutionLocator
                    .Locate(
                        [
                            sourcePath
                        ]);

            Assert
                .Null(
                    solutionScope
                        .SolutionPath);

            Assert
                .Equal(
                    [
                        Path
                            .GetFullPath(
                                projectPath)
                    ],
                    solutionScope
                        .ProjectPaths);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Locate_Finds_A_Slnx_And_Prefers_It_Over_A_Colocated_Sln()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            File
                .WriteAllText(
                    Path
                        .Combine(
                            directoryInfo
                                .FullName,
                            "App.csproj"),
                    "<Project />");

            var slnxPath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "Demo.slnx");

            File
                .WriteAllText(
                    slnxPath,
                    """
                <Solution>
                  <Project Path="App.csproj" />
                </Solution>
                """);

            // A stale classic `.sln` co-located with the `.slnx`: a repo mid-migration. The `.slnx`
            // is the source of truth, so Locate must pick it.
            File
                .WriteAllText(
                    Path
                        .Combine(
                            directoryInfo
                                .FullName,
                            "Demo.sln"),
                    "Microsoft Visual Studio Solution File, Format Version 12.00");

            var sourcePath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "Thing.cs");

            File
                .WriteAllText(
                    sourcePath,
                    "class Thing { }");

            var solutionScope
                = SolutionLocator
                    .Locate(
                        [
                            sourcePath
                        ]);

            Assert
                .Equal(
                    Path
                        .GetFullPath(
                            slnxPath),
                    solutionScope
                        .SolutionPath);

            Assert
                .Equal(
                    [
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "App.csproj")
                    ],
                    solutionScope
                        .ProjectPaths);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Locate_Finds_The_Enclosing_Sln_And_Its_Projects()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "App"));

            var projectPath
                = Path
                    .Combine(
                        projectDirectory
                            .FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    projectPath,
                    "<Project />");

            var sourcePath
                = Path
                    .Combine(
                        projectDirectory
                            .FullName,
                        "Program.cs");

            File
                .WriteAllText(
                    sourcePath,
                    "class Program { }");

            File
                .WriteAllText(
                    Path
                        .Combine(
                            directoryInfo
                                .FullName,
                            "Demo.sln"),
                    """
                Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "App", "App\App.csproj", "{11111111-1111-1111-1111-111111111111}"
                EndProject
                """);

            var solutionScope
                = SolutionLocator
                    .Locate(
                        [
                            sourcePath
                        ]);

            Assert
                .EndsWith(
                    "Demo.sln",
                    solutionScope
                        .SolutionPath);

            Assert
                .Equal(
                    [
                        Path
                            .GetFullPath(
                                projectPath)
                    ],
                    solutionScope
                        .ProjectPaths);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Locate_Prefers_The_Outermost_Sln_Over_A_Nested_One()
    {
        // A repo whose root .sln lists every project, with a narrow nested .sln
        // (a test project's own solution) under a subdirectory. Files that span
        // both must resolve to the ROOT solution, so every file's project loads;
        // otherwise files outside the nested solution have no owning project and
        // version gates misfire (e.g. a C# 7.3 file emitted as file-scoped).
        var root
            = Directory.CreateTempSubdirectory();

        try
        {
            var appDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                root
                                    .FullName,
                                "App"));

            var appProject
                = Path
                    .Combine(
                        appDirectory
                            .FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    appProject,
                    "<Project />");

            var appSource
                = Path
                    .Combine(
                        appDirectory
                            .FullName,
                        "Program.cs");

            File
                .WriteAllText(
                    appSource,
                    "class Program { }");

            var testDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                root
                                    .FullName,
                                "test",
                                "Tests"));

            var testProject
                = Path
                    .Combine(
                        testDirectory
                            .FullName,
                        "Tests.csproj");

            File
                .WriteAllText(
                    testProject,
                    "<Project />");

            var testSource
                = Path
                    .Combine(
                        testDirectory
                            .FullName,
                        "Test.cs");

            File
                .WriteAllText(
                    testSource,
                    "class Test { }");

            File
                .WriteAllText(
                    Path
                        .Combine(
                            root
                                .FullName,
                            "Root.sln"),
                    """
                Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "App", "App\App.csproj", "{11111111-1111-1111-1111-111111111111}"
                EndProject
                Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Tests", "test\Tests\Tests.csproj", "{22222222-2222-2222-2222-222222222222}"
                EndProject
                """);

            File
                .WriteAllText(
                    Path
                        .Combine(
                            testDirectory
                                .FullName,
                            "Tests.sln"),
                    """
                Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Tests", "Tests.csproj", "{22222222-2222-2222-2222-222222222222}"
                EndProject
                """);

            // The nested-solution file is listed FIRST, exposing the old
            // first-file-wins behaviour that picked the narrow nested solution.
            var solutionScope
                = SolutionLocator
                    .Locate(
                        [
                            testSource,
                            appSource
                        ]);

            Assert
                .EndsWith(
                    "Root.sln",
                    solutionScope
                        .SolutionPath);

            Assert
                .Contains(
                    Path
                        .GetFullPath(
                            appProject),
                    solutionScope
                        .ProjectPaths);
        }
        finally
        {
            root
                .Delete(
                    recursive: true);
        }
    }
}
