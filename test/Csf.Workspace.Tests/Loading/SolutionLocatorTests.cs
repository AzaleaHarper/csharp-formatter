using System.IO;
using System.Linq;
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
                = Path.Combine(
                    directoryInfo
                        .FullName,
                    "Lib.csproj");

            File.WriteAllText(
                projectPath,
                "<Project />");

            var sourcePath
                = Path.Combine(
                    directoryInfo
                        .FullName,
                    "Thing.cs");

            File.WriteAllText(
                sourcePath,
                "class Thing { }");

            var solutionScope
                = SolutionLocator.Locate(
                    [
                        sourcePath
                    ]);

            Assert.Null(
                solutionScope
                    .SolutionPath);

            Assert.Equal(
                [
                    Path.GetFullPath(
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
    public void Locate_Finds_The_Enclosing_Sln_And_Its_Projects()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        directoryInfo
                            .FullName,
                        "App"));

            var projectPath
                = Path.Combine(
                    projectDirectory
                        .FullName,
                    "App.csproj");

            File.WriteAllText(
                projectPath,
                "<Project />");

            var sourcePath
                = Path.Combine(
                    projectDirectory
                        .FullName,
                    "Program.cs");

            File.WriteAllText(
                sourcePath,
                "class Program { }");

            File.WriteAllText(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "Demo.sln"),
                """
                Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "App", "App\App.csproj", "{11111111-1111-1111-1111-111111111111}"
                EndProject
                """);

            var solutionScope
                = SolutionLocator.Locate(
                    [
                        sourcePath
                    ]);

            Assert.EndsWith(
                "Demo.sln",
                solutionScope
                    .SolutionPath!);

            Assert.Equal(
                [
                    Path.GetFullPath(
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
}
