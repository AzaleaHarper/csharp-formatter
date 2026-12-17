using Csf.Daemon;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A run that finds the daemon serving another run formats in its own process, and says so
/// on stderr first. Before, it fell back without a word, and the slowest path was taken
/// exactly when the machine was already busy, with nothing to say why. The busy daemon is a
/// <see cref="DaemonServer"/> in this process on the test's socket, advertising this build's
/// identity, whose run handler holds its one run until released: how the daemon's own tests
/// make it busy.
/// </summary>
[Collection("DaemonParity")]
public sealed class DaemonBusyProcessTests
    : IDisposable
{
    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-busy-")
            .FullName;

    public DaemonBusyProcessTests()
    {
        Directory
            .CreateDirectory(
                Path
                    .Combine(
                        RuntimeDirectory,
                        "csf"));

        Directory
            .CreateDirectory(
                Work);
    }

    private string RuntimeDirectory
        => Path
            .Combine(
                _root,
                "runtime");

    private string Work
        => Path
            .Combine(
                _root,
                "work");

    [Fact]
    public async Task A_Run_Meeting_A_Busy_Daemon_Says_So_And_Formats_In_Its_Own_Process()
    {
        TaskCompletionSource entered
            = new(
                TaskCreationOptions.RunContinuationsAsynchronously);

        TaskCompletionSource release
            = new(
                TaskCreationOptions.RunContinuationsAsynchronously);

        using DaemonServer daemonServer
            = new(
                globalSocketPath: Path
                    .Combine(
                        RuntimeDirectory,
                        "csf",
                        "global.sock"),
                identity: FormatBuildIdentity
                    .Current
                    .ToString(),
                runHandler: async (_, _, _, started, _) =>
                    {
                        started();

                        entered
                            .TrySetResult();

                        await release
                            .Task;

                        return 0;
                    });

        using CancellationTokenSource stop
            = new();

        var serving
            = daemonServer
                .RunAsync(
                    stop
                        .Token);

        var file
            = Path
                .Combine(
                    Work,
                    "F.cs");

        File
            .WriteAllText(
                file,
                "namespace N;\n\npublic class C\n{\n    public int X{get;set;}\n}\n");

        var held
            = CsfProcess
                .RunAsync(
                    Work,
                    [
                        "--check",
                        file
                    ],
                    RuntimeDirectory);

        await entered
            .Task
            .WaitAsync(
                TimeSpan
                    .FromSeconds(
                        30));

        var turnedAway
            = await CsfProcess
                .RunAsync(
                    Work,
                    [
                        "--check",
                        file
                    ],
                    RuntimeDirectory);

        release
            .SetResult();

        var heldRun
            = await held;

        stop
            .Cancel();

        try
        {
            await serving;
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }

        // The held run's exit code is the handler's: it went through the daemon.
        Assert
            .True(
                heldRun.ExitCode == 0,
                heldRun
                    .ToString());

        // The turned-away run formatted in its own process: the unformatted file would change.
        Assert
            .True(
                turnedAway.ExitCode == 1,
                turnedAway
                    .ToString());

        Assert
            .Contains(
                Program.BusyFallbackMessage,
                turnedAway
                    .StandardError,
                StringComparison.Ordinal);

        Assert
            .DoesNotContain(
                "daemon unavailable",
                turnedAway
                    .StandardError,
                StringComparison.Ordinal);

        Assert
            .Empty(
                DaemonProcesses
                    .WithRuntimeDirectory(
                        RuntimeDirectory));
    }

    public void Dispose()
    {
        DaemonProcesses
            .Kill(
                DaemonProcesses
                    .WithRuntimeDirectory(
                        RuntimeDirectory));

        Directory
            .Delete(
                _root,
                recursive: true);
    }
}
