using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class SolutionFileTests
{
    [Fact]
    public void ProjectPaths_Reads_The_Xml_Slnx_Including_Nested_Folders_And_Forward_Slashes()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var solutionPath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "Demo.slnx");

            // `.slnx` is XML: `<Project>` elements both nested in a `<Folder>` and at the top level,
            // with `/`-separated paths. A `<File>` (a solution item) is NOT a project and is skipped.
            File
                .WriteAllText(
                    solutionPath,
                    """
                <Solution>
                  <Folder Name="/src/">
                    <Project Path="src/App/App.csproj" />
                    <Project Path="src/Lib/Lib.csproj" />
                  </Folder>
                  <Project Path="tools/Tool.csproj" />
                  <File Path="README.md" />
                </Solution>
                """);

            var projectPaths
                = SolutionFile
                    .ProjectPaths(
                        solutionPath);

            string[] expected =
            [
                Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "src",
                        "App",
                        "App.csproj"),
                Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "src",
                        "Lib",
                        "Lib.csproj"),
                Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "tools",
                        "Tool.csproj"),
            ];

            Assert
                .Equal(
                    expected,
                    projectPaths);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void ProjectPaths_Returns_Absolute_Csproj_Paths_From_The_Sln()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var solutionPath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "Demo.sln");

            File
                .WriteAllText(
                    solutionPath,
                    """
                Microsoft Visual Studio Solution File, Format Version 12.00
                Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "App", "src\App\App.csproj", "{11111111-1111-1111-1111-111111111111}"
                EndProject
                Global
                EndGlobal
                """);

            var projectPaths
                = SolutionFile
                    .ProjectPaths(
                        solutionPath);

            var expected
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "src",
                        "App",
                        "App.csproj");

            Assert
                .Equal(
                    [
                        expected
                    ],
                    projectPaths);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void ProjectPaths_Skips_Solution_Folders_And_Non_Csproj_Entries()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var solutionPath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "Demo.sln");

            File
                .WriteAllText(
                    solutionPath,
                    """
                Project("{2150E333-8FDC-42A3-9474-1A3956D46DE8}") = "Solution Items", "Solution Items", "{22222222-2222-2222-2222-222222222222}"
                EndProject
                """);

            Assert
                .Empty(
                    SolutionFile
                        .ProjectPaths(
                            solutionPath));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }
}
