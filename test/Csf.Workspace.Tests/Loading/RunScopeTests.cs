using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// A run keeps what it reads from disk for itself alone (<see cref="RunScope"/>): a daemon
/// serves many runs from one process, and each must see the files as they are when it runs.
/// </summary>
[Collection("RunScope")]
public sealed class RunScopeTests
    : IDisposable
{
    private const string Lib
        = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net11.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n";

    private const string LibReferencingCore
        = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net11.0</TargetFramework>\n  </PropertyGroup>\n  <ItemGroup>\n    <ProjectReference Include=\"../Core/Core.csproj\" />\n  </ItemGroup>\n</Project>\n";

    private readonly DirectoryInfo _directory
        = Directory.CreateTempSubdirectory();

    [Fact]
    public void A_New_Run_Reads_A_Project_Edited_Since_The_Last()
    {
        var projectPath
            = Write(
                "Lib/Lib.csproj",
                Lib);

        using (RunScope.Begin())
        {
            Assert
                .Empty(
                    ProjectFile
                        .Parse(
                            projectPath)
                        .ProjectReferencePaths);
        }

        Write(
            "Lib/Lib.csproj",
            LibReferencingCore);

        using (RunScope.Begin())
        {
            Assert
                .Single(
                    ProjectFile
                        .Parse(
                            projectPath)
                        .ProjectReferencePaths);
        }
    }

    [Fact]
    public void A_New_Run_Sees_A_Project_Edited_After_The_Restore_An_Earlier_Run_Checked()
    {
        var projectPath
            = Write(
                "App/App.csproj",
                Lib);

        var assetsPath
            = Write(
                "App/obj/project.assets.json",
                "{}");

        File
            .SetLastWriteTimeUtc(
                projectPath,
                new DateTime(
                    2026,
                    1,
                    1,
                    0,
                    0,
                    0,
                    DateTimeKind.Utc));

        File
            .SetLastWriteTimeUtc(
                assetsPath,
                new DateTime(
                    2026,
                    1,
                    2,
                    0,
                    0,
                    0,
                    DateTimeKind.Utc));

        using (RunScope.Begin())
        {
            Assert
                .False(
                    RestoreInvoker
                        .IsAssetsStale(
                            projectPath));

            // Edited after the restore: the run that already checked keeps its answer.
            File
                .SetLastWriteTimeUtc(
                    projectPath,
                    new DateTime(
                        2026,
                        1,
                        3,
                        0,
                        0,
                        0,
                        DateTimeKind.Utc));

            Assert
                .False(
                    RestoreInvoker
                        .IsAssetsStale(
                            projectPath));
        }

        using (RunScope.Begin())
        {
            Assert
                .True(
                    RestoreInvoker
                        .IsAssetsStale(
                            projectPath));
        }
    }

    [Fact]
    public void A_Run_Parses_Each_Project_Once()
    {
        var projectPath
            = Write(
                "Lib/Lib.csproj",
                Lib);

        using (RunScope.Begin())
        {
            Assert
                .Same(
                    ProjectFile
                        .Parse(
                            projectPath),
                    ProjectFile
                        .Parse(
                            projectPath));
        }
    }

    public void Dispose()
        => _directory
            .Delete(
                recursive: true);

    [Fact]
    public void Outside_A_Run_Every_Parse_Reads_The_Project()
    {
        var projectPath
            = Write(
                "Lib/Lib.csproj",
                Lib);

        Assert
            .Empty(
                ProjectFile
                    .Parse(
                        projectPath)
                    .ProjectReferencePaths);

        Write(
            "Lib/Lib.csproj",
            LibReferencingCore);

        Assert
            .Single(
                ProjectFile
                    .Parse(
                        projectPath)
                    .ProjectReferencePaths);
    }

    private string Write(
        string relativePath,
        string text)
    {
        var path
            = Path
                .Combine(
                    _directory
                        .FullName,
                    relativePath);

        Directory
            .CreateDirectory(
                Path
                    .GetDirectoryName(
                        path)!);

        File
            .WriteAllText(
                path,
                text);

        return path;
    }
}
