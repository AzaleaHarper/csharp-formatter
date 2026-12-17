using Csf.Daemon;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A run that finds no daemon starts one, which outlives the run. It must hold none of the
/// run's streams: whatever reads csf's output to its end would wait for as long as the daemon
/// lives, as a git client running a hook does, or <c>$(csf ...)</c>.
/// </summary>
[Collection("DaemonParity")]
public sealed class DaemonSpawnTests
    : IAsyncLifetime
{
    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-spawn-")
            .FullName;

    private string RuntimeDirectory
        => Path
            .Combine(
                _root,
                "runtime");

    private string SocketPath
        => Path
            .Combine(
                RuntimeDirectory,
                "csf",
                "global.sock");

    [Fact]
    public async Task A_Run_That_Starts_The_Daemon_Ends_Its_Output_When_It_Ends()
    {
        var project
            = await ProjectAsync();

        // Throws when the output does not end, as it would not while the daemon held it.
        var run
            = await CsfProcess
                .RunAsync(
                    project,
                    [
                        "A.cs"
                    ],
                    RuntimeDirectory);

        Assert
            .Equal(
                0,
                run
                    .ExitCode);

        Assert
            .Equal(
                $"formatted: <copy>/A.cs{Environment.NewLine}",
                run
                    .StandardOutput);

        // The daemon served the run: csf did not fall back to formatting in its own process.
        Assert
            .DoesNotContain(
                "in-process",
                run
                    .StandardError,
                StringComparison.Ordinal);

        Assert
            .True(
                File
                    .Exists(
                        SocketPath),
                "the run did not leave a daemon running");
    }

    public async Task DisposeAsync()
    {
        try
        {
            await CsfProcess
                .RunAsync(
                    _root,
                    [
                        "daemon",
                        "--stop"
                    ],
                    RuntimeDirectory);
        }
        catch (TimeoutException)
        {
            // Nothing more to stop.
        }

        Directory
            .Delete(
                _root,
                recursive: true);
    }

    public Task InitializeAsync()
    {
        Directory
            .CreateDirectory(
                RuntimeDirectory);

        return Task.CompletedTask;
    }

    [Fact]
    public async Task The_Daemon_Keeps_Serving_After_Writing_To_The_Streams_Its_Starter_Closed()
    {
        var project
            = await ProjectAsync();

        Assert
            .Equal(
                0,
                (await CsfProcess
                    .RunAsync(
                        project,
                        [
                            "A.cs"
                        ],
                        RuntimeDirectory))
                    .ExitCode);

        // A new daemon would make a new socket.
        var socketMadeAt
            = File
                .GetLastWriteTimeUtc(
                    SocketPath);

        // A run that cannot begin makes the daemon write why to its own stderr, whose reader
        // ended with the run that started it. The answer comes after that write.
        var failed
            = await DaemonClient
                .FromExplicitPath(
                    SocketPath)
                .RunAsync(
                    new DaemonRequest(
                        Op: DaemonOp.Run,
                        Workspace: null)
                    {
                        Arguments =
                        [
                            "--check",
                            "A.cs"
                        ],
                        EnvironmentVariables = new Dictionary<string, string>(),
                        Files =
                        [
                            Path
                                .Combine(
                                    project,
                                    "A.cs")
                        ],
                        WorkingDirectory
                            = Path
                                .Combine(
                                    _root,
                                    "gone"),
                    },
                    TextWriter.Null,
                    TextWriter.Null);

        Assert
            .Equal(
                DaemonRunOutcome.NotStarted,
                failed
                    .Outcome);

        Assert
            .StartsWith(
                "the run failed: ",
                failed
                    .Error,
                StringComparison.Ordinal);

        var next
            = await CsfProcess
                .RunAsync(
                    project,
                    [
                        "--check",
                        "A.cs"
                    ],
                    RuntimeDirectory);

        Assert
            .Equal(
                0,
                next
                    .ExitCode);

        Assert
            .DoesNotContain(
                "in-process",
                next
                    .StandardError,
                StringComparison.Ordinal);

        Assert
            .Equal(
                socketMadeAt,
                File
                    .GetLastWriteTimeUtc(
                        SocketPath));
    }

    private async Task<string> ProjectAsync()
    {
        var project
            = Path
                .Combine(
                    _root,
                    "project");

        Directory
            .CreateDirectory(
                project);

        await File
            .WriteAllTextAsync(
                Path
                    .Combine(
                        project,
                        "A.cs"),
                "namespace N;\n\npublic class A\n{\n        public int F() => 1;\n}\n");

        return project;
    }
}
