using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A run takes its workspace through <see cref="IWorkspaceLoader"/>: the loader it is given
/// is asked once, for the absolute paths of the files it formats, and not at all without
/// the workspace. The daemon's warm sessions stand behind this seam.
/// </summary>
public sealed class WorkspaceLoaderSeamTests
{
    [Fact]
    public async Task A_Run_Asks_The_Loader_It_Is_Given_For_The_Files_It_Formats()
    {
        var folder
            = Directory
                .CreateTempSubdirectory(
                    "csf-loader-seam-")
                .FullName;

        try
        {
            var file
                = Path
                    .Combine(
                        folder,
                        "A.cs");

            await File
                .WriteAllTextAsync(
                    file,
                    "public class A{public void M(){}}");

            RecordingLoader recordingLoader
                = new();

            var exitCode
                = await Program
                    .RunInProcessAsync(
                        CommandLineOptions
                            .Parse(
                                [
                                    "--no-daemon",
                                    "--check",
                                    "A.cs"
                                ]),
                        [
                            file
                        ],
                        workspaceLoader: recordingLoader);

            Assert
                .Equal(
                    1,
                    exitCode);

            Assert
                .Equal(
                    [
                        [
                            file
                        ]
                    ],
                    recordingLoader
                        .Scopes);
        }
        finally
        {
            Directory
                .Delete(
                    folder,
                    recursive: true);
        }
    }

    [Fact]
    public async Task A_Run_Without_The_Workspace_Loads_Nothing()
    {
        var file
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-loader-seam-{Guid.NewGuid():N}.cs");

        await File
            .WriteAllTextAsync(
                file,
                "public class A\n{\n}\n");

        try
        {
            RecordingLoader recordingLoader
                = new();

            await Program
                .RunInProcessAsync(
                    CommandLineOptions
                        .Parse(
                            [
                                "--no-daemon",
                                "--no-workspace",
                                "--check",
                                file
                            ]),
                    [
                        file
                    ],
                    workspaceLoader: recordingLoader);

            Assert
                .Empty(
                    recordingLoader
                        .Scopes);
        }
        finally
        {
            File
                .Delete(
                    file);
        }
    }

    private sealed class RecordingLoader
        : IWorkspaceLoader
    {
        public List<IReadOnlyList<string>> Scopes { get; }
            = new();

        public LoadedWorkspace Load(
            IReadOnlyList<string> formattingScope)
        {
            Scopes
                .Add(
                    formattingScope);

            return new LoadedWorkspace(
                null,
                LoadResult.FileOnly);
        }
    }
}
