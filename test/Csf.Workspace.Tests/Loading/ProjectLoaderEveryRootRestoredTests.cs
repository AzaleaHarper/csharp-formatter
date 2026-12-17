using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// Two project roots with no solution above them, each owning a formatted file. The restore
/// target is the first project, whose restore reaches its own graph only; the second root
/// was never restored and loaded Failed (audit NST, 2026-12-13: a nested repository's
/// project sorted first, and the outer project formatted without type information). Every
/// root the target's restore did not reach gets its own restore. A real restore runs, as it
/// does for csf.
/// </summary>
public sealed class ProjectLoaderEveryRootRestoredTests
{
    [Fact]
    public void Load_Restores_A_Second_Root_The_First_Projects_Restore_Did_Not_Reach()
    {
        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    "csf-every-root-");

        try
        {
            List<string> sources =
            [
                WriteProject(
                    "Alpha",
                    directoryInfo
                        .FullName),
                WriteProject(
                    "Beta",
                    directoryInfo
                        .FullName),
            ];

            var workspaceModel
                = ProjectLoader
                    .Load(
                        sources)
                    .Model;

            Assert
                .NotNull(
                    workspaceModel);

            Assert
                .Equal(
                    2,
                    workspaceModel
                        .Outcomes
                        .Count);

            Assert
                .All(
                    workspaceModel
                        .Outcomes,
                    outcome => Assert
                        .Equal(
                            ProjectSoundness.Sound,
                            outcome
                                .Soundness));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    private static string WriteProject(
        string name,
        string root)
    {
        var directory
            = Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            root,
                            name))
                .FullName;

        File
            .WriteAllText(
                Path
                    .Combine(
                        directory,
                        $"{name}.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                </Project>
                """);

        var sourcePath
            = Path
                .Combine(
                    directory,
                    "Thing.cs");

        File
            .WriteAllText(
                sourcePath,
                $"namespace {name}; public sealed class Thing {{ }}");

        return sourcePath;
    }
}
