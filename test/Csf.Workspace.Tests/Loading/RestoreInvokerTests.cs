using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class RestoreInvokerTests
{
    [Fact]
    public void IsAssetsStale_Is_False_When_Assets_Is_Newer_Than_The_Project()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    projectPath,
                    "<Project />");

            var objDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo.FullName,
                                "obj"));

            var assetsPath
                = Path
                    .Combine(
                        objDirectory.FullName,
                        "project.assets.json");

            File
                .WriteAllText(
                    assetsPath,
                    "{}");

            File
                .SetLastWriteTimeUtc(
                    assetsPath,
                    File
                        .GetLastWriteTimeUtc(
                            projectPath)
                        .AddMinutes(
                            1));

            Assert
                .False(
                    RestoreInvoker
                        .IsAssetsStale(
                            projectPath));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void IsAssetsStale_Is_True_When_The_Assets_File_Is_Missing()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    projectPath,
                    "<Project />");

            Assert
                .True(
                    RestoreInvoker
                        .IsAssetsStale(
                            projectPath));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void IsAssetsStale_Is_True_When_The_Project_Is_Newer_Than_Assets()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    projectPath,
                    "<Project />");

            var objDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo.FullName,
                                "obj"));

            var assetsPath
                = Path
                    .Combine(
                        objDirectory.FullName,
                        "project.assets.json");

            File
                .WriteAllText(
                    assetsPath,
                    "{}");

            File
                .SetLastWriteTimeUtc(
                    assetsPath,
                    File
                        .GetLastWriteTimeUtc(
                            projectPath)
                        .AddMinutes(
                            -1));

            Assert
                .True(
                    RestoreInvoker
                        .IsAssetsStale(
                            projectPath));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }
}
