using Csf.Daemon;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The version guard, through the csf binary: a run that finds a daemon answering on the
/// socket with another build's identity shuts it down, starts a daemon of this build in its
/// place, and goes through that one. The stale daemon is a <see cref="DaemonServer"/> in this
/// process advertising an identity that is not this build's, as the auto-spawn's unit test
/// stands one in; that test's spawn target is <c>/bin/true</c>, so its respawn ends in a
/// timeout. Here the respawn is real: a csf daemon process, found by its runtime folder,
/// answering with this build's identity, serving the run, and ended by <c>--stop</c>.
/// </summary>
[Collection("DaemonParity")]
public sealed class DaemonStaleIdentityProcessTests
    : IDisposable
{
    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-stale-")
            .FullName;

    public DaemonStaleIdentityProcessTests()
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

    private string LogPath
        => Path
            .Combine(
                RuntimeDirectory,
                "csf",
                "csf-daemon.log");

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

    private string Work
        => Path
            .Combine(
                _root,
                "work");

    [Fact]
    public async Task A_Run_Replaces_A_Daemon_Of_Another_Build_And_Goes_Through_The_New_One()
    {
        using DaemonServer staleDaemon
            = new(
                globalSocketPath: SocketPath,
                identity: $"stale-build-{Guid.NewGuid():N}");

        using CancellationTokenSource stop
            = new();

        var serving
            = staleDaemon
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

        var run
            = await CsfProcess
                .RunAsync(
                    Work,
                    [
                        "--check",
                        file
                    ],
                    RuntimeDirectory);

        // The stale daemon was told to shut down and did, with nobody here stopping it.
        await serving
            .WaitAsync(
                TimeSpan
                    .FromSeconds(
                        30));

        Assert
            .False(
                stop
                    .IsCancellationRequested);

        // The run went through a daemon: the unformatted file would change, and neither
        // fallback to the client's own process was taken.
        Assert
            .True(
                run.ExitCode == 1,
                run
                    .ToString());

        Assert
            .DoesNotContain(
                "daemon unavailable",
                run
                    .StandardError,
                StringComparison.Ordinal);

        Assert
            .DoesNotContain(
                Program.BusyFallbackMessage,
                run
                    .StandardError,
                StringComparison.Ordinal);

        // The daemon that served it is one csf process of this build, on the same socket,
        // logging beside it.
        var pid
            = Assert
                .Single(
                    DaemonProcesses
                        .WithRuntimeDirectory(
                            RuntimeDirectory));

        var ping
            = await DaemonClient
                .FromExplicitPath(
                    SocketPath)
                .SendAsync(
                    DaemonRequest
                        .Control(
                            DaemonOp.Ping));

        Assert
            .Equal(
                DaemonStatus.Ok,
                ping
                    .Status);

        Assert
            .Equal(
                FormatBuildIdentity
                    .Current
                    .ToString(),
                ping
                    .Identity);

        Assert
            .Contains(
                $"csf daemon: pid={pid}",
                await File
                    .ReadAllTextAsync(
                        LogPath),
                StringComparison.Ordinal);

        var stopRun
            = await CsfProcess
                .RunAsync(
                    Work,
                    [
                        "daemon",
                        "--stop"
                    ],
                    RuntimeDirectory);

        Assert
            .True(
                stopRun.ExitCode == 0,
                stopRun
                    .ToString());

        Assert
            .Empty(
                await DaemonProcesses
                    .WaitUntilGoneAsync(
                        RuntimeDirectory,
                        TimeSpan
                            .FromSeconds(
                                30)));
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
