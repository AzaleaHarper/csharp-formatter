using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

[Collection("RunScope")]
public sealed class RestoreInvokerTests
{
    [Fact]
    public void FirstErrorLine_Reads_Standard_Error_After_Standard_Output_And_Falls_Back_To_The_Last_Line()
    {
        Assert
            .Equal(
                "error MSB4025: The project file could not be loaded.",
                RestoreInvoker
                    .FirstErrorLine(
                        "/x/Bad.csproj(2,3): error MSB4025: The project file could not be loaded. [/x/Bad.csproj]",
                        "  Determining projects to restore..."));

        Assert
            .Equal(
                "Failed to restore /x/App/App.csproj (in 126 ms).",
                RestoreInvoker
                    .FirstErrorLine(
                        "",
                        "  Determining projects to restore...\n  Failed to restore /x/App/App.csproj (in 126 ms).\n"));

        Assert
            .Null(
                RestoreInvoker
                    .FirstErrorLine(
                        "",
                        ""));
    }

    [Fact]
    public void FirstErrorLine_Takes_The_First_Error_Line_Without_The_Project_Path_Around_It()
    {
        var standardOutput
            = """
              Determining projects to restore...
            /x/App/App.csproj : error NU1101: Unable to find package No.Such.Package. No packages exist with this id in source(s): local [/x/App/App.csproj]
            /x/App/App.csproj : error NU1102: Unable to find package Other with version (>= 2.0.0)
              Failed to restore /x/App/App.csproj (in 126 ms).
            """;

        Assert
            .Equal(
                "error NU1101: Unable to find package No.Such.Package. No packages exist with this id in source(s): local",
                RestoreInvoker
                    .FirstErrorLine(
                        "",
                        standardOutput));
    }

    // The run's cache answers IsAssetsStale from the first stat; a project the run has just
    // restored has an assets file the cache does not know. IsAssetsStaleNow reads it afresh.
    [Fact]
    public void IsAssetsStaleNow_Reads_The_Assets_File_Afresh()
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
                        "App.csproj");

            File
                .WriteAllText(
                    projectPath,
                    "<Project />");

            using (RunScope.Begin())
            {
                Assert
                    .True(
                        RestoreInvoker
                            .IsAssetsStale(
                                projectPath));

                var assetsPath
                    = RestoreInvoker
                        .AssetsPathFor(
                            projectPath);

                Directory
                    .CreateDirectory(
                        Path
                            .GetDirectoryName(
                                assetsPath)!);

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
                    .True(
                        RestoreInvoker
                            .IsAssetsStale(
                                projectPath));

                Assert
                    .False(
                        RestoreInvoker
                            .IsAssetsStaleNow(
                                projectPath));
            }
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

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
                        directoryInfo
                            .FullName,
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
                                directoryInfo
                                    .FullName,
                                "obj"));

            var assetsPath
                = Path
                    .Combine(
                        objDirectory
                            .FullName,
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
                        directoryInfo
                            .FullName,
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
                        directoryInfo
                            .FullName,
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
                                directoryInfo
                                    .FullName,
                                "obj"));

            var assetsPath
                = Path
                    .Combine(
                        objDirectory
                            .FullName,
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

    // A real restore that fails: the only package source is an empty folder, so NuGet reports
    // NU1101 without the network. Under /var/tmp, as the fallback test is, with a unique root.
    [Fact]
    public void Restore_Reports_The_Package_NuGet_Cannot_Find()
    {
        var rootDirectory
            = Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            "/var/tmp",
                            $"csf-restore-error-{Path.GetRandomFileName()}"));

        try
        {
            var projectPath
                = RestoreErrorFixture
                    .Write(
                        rootDirectory
                            .FullName);

            var restoreResult
                = RestoreInvoker
                    .Restore(
                        projectPath);

            Assert
                .False(
                    restoreResult
                        .Succeeded);

            Assert
                .NotEqual(
                    0,
                    restoreResult
                        .ExitCode);

            Assert
                .StartsWith(
                    "error NU1101:",
                    restoreResult
                        .FirstError);

            Assert
                .Contains(
                    "No.Such.Package.Csf",
                    restoreResult
                        .FirstError);

            Assert
                .DoesNotContain(
                    rootDirectory
                        .FullName,
                    restoreResult
                        .FirstError);
        }
        finally
        {
            rootDirectory
                .Delete(
                    recursive: true);
        }
    }
}
