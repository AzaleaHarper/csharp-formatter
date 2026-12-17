using Csf.Daemon;
using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Runs through a real <see cref="WorkspaceSession"/> over two unrelated projects: once the
/// files are clean a run records them, the next run skips them, and after an edit to one
/// project's file that file is formatted and reported while the other project's file, whose
/// compilation the refresh kept, is still skipped.
/// </summary>
[Collection("ActiveWorkspace")]
public sealed class CleanFileMemoRunTests
    : IDisposable
{
    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-clean-memo-run-")
            .FullName;

    [Fact]
    public async Task A_Second_Run_Skips_The_Clean_Files_And_An_Edited_File_Is_Formatted_Again()
    {
        Write(
            "lib/Lib.csproj",
            """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup></Project>""");

        Write(
            "app/App.csproj",
            """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup></Project>""");

        Write(
            "All.slnx",
            "<Solution>\n  <Project Path=\"lib/Lib.csproj\" />\n  <Project Path=\"app/App.csproj\" />\n</Solution>\n");

        var libFile
            = Write(
                "lib/A.cs",
                "namespace Lib;\n\npublic class A\n{\n}\n");

        var appFile
            = Write(
                "app/B.cs",
                "namespace App;\n\npublic class B\n{\n}\n");

        List<string> files =
        [
            appFile,
            libFile
        ];

        using WorkspaceSession session
            = new(
                Path
                    .Combine(
                        _root,
                        "All.slnx"),
                files);

        SessionLoader loader
            = new(
                session);

        // Whatever the files held, they are clean once written.
        await RunAsync(
            checkOnly: false,
            files: files,
            loader: loader);

        var memo
            = loader
                .Last!
                .Analyses
                .CleanFiles;

        Assert
            .Equal(
                0,
                await RunAsync(
                    checkOnly: true,
                    files: files,
                    loader: loader));

        Assert
            .Equal(
                2,
                memo
                    .Count);

        Assert
            .Equal(
                0,
                await RunAsync(
                    checkOnly: true,
                    files: files,
                    loader: loader));

        Assert
            .Equal(
                2,
                memo
                    .LastSkippedCount);

        Assert
            .Equal(
                0,
                memo
                    .LastRecordedCount);

        Write(
            "app/B.cs",
            "namespace App;\n\npublic class B\n{\n    public int  F( ) => 1;\n}\n");

        Assert
            .Equal(
                1,
                await RunAsync(
                    checkOnly: true,
                    files: files,
                    loader: loader));

        Assert
            .Equal(
                WorkspaceUse.Refreshed,
                loader
                    .Last
                    .Use);

        Assert
            .Equal(
                1,
                memo
                    .LastSkippedCount);

        Assert
            .Equal(
                0,
                memo
                    .LastRecordedCount);
    }

    private string Write(
        string relativePath,
        string text)
    {
        var path
            = Path
                .Combine(
                    _root,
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

    private static Task<int> RunAsync(
        bool checkOnly,
        List<string> files,
        IWorkspaceLoader loader)
        => Program
            .RunInProcessAsync(
                CommandLineOptions
                    .Parse(
                        checkOnly
                            ? [
                                "--no-daemon",
                                "--check",
                                ..files
                            ]
                            : [
                                "--no-daemon",
                                ..files
                            ]),
                files,
                workspaceLoader: loader);

    public void Dispose()
        => Directory
            .Delete(
                _root,
                recursive: true);

    // The daemon's loader in miniature: the run's workspace comes from the session.
    private sealed class SessionLoader(
        WorkspaceSession session)
        : IWorkspaceLoader
    {
        public WarmWorkspace? Last { get; private set; }

        public LoadedWorkspace Load(
            IReadOnlyList<string> formattingScope)
        {
            var solutionScope
                = SolutionLocator
                    .Locate(
                        formattingScope);

            Last
                = session
                    .Use(
                        formattingScope,
                        scope => ProjectLoader
                            .Load(
                                scope,
                                solutionScope),
                        solutionScope);

            return new LoadedWorkspace(
                Last
                    .Analyses,
                Last
                    .LoadResult);
        }
    }
}
