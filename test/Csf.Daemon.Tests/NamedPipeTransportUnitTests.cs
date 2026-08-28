using System.Diagnostics;
using Csf.Daemon.Transport;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Transport-level unit tests for the named-pipe path that do not need a full daemon:
/// the per-user pipe-name determinism contract and the idle-timeout behavior over the
/// pipe listener (proving the watchdog fires regardless of transport).
/// </summary>
public sealed class NamedPipeTransportUnitTests
{
    private static readonly NamedPipeDaemonTransportFactory PipeFactory
        = new();

    /// <summary>
    /// A daemon on the pipe transport with a configured idle-timeout and no traffic
    /// must self-exit, exactly like the socket transport — the watchdog is
    /// transport-agnostic but this proves AcceptAsync over the pipe unblocks on the
    /// shutdown the watchdog raises.
    /// </summary>
    [Fact]
    public async Task PipeDaemon_Exits_When_Idle_Beyond_Configured_Timeout()
    {
        var tempDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-pipe-idle-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                tempDir);

        try
        {
            using CancellationTokenSource cancellationTokenSource
                = new();

            using DaemonServer daemonServer
                = new(
                    NoopDelegateAsync,
                    $"csf-test-idle-{Guid.NewGuid():N}",
                    tempDir,
                    idleTimeout: TimeSpan
                        .FromMilliseconds(
                            300),
                    transportFactory: PipeFactory);

            var stopwatch
                = Stopwatch.StartNew();

            var runTask
                = daemonServer
                    .RunAsync(
                        cancellationTokenSource.Token);

            var completed
                = await Task
                    .WhenAny(
                        runTask,
                        Task
                            .Delay(
                                TimeSpan
                                    .FromSeconds(
                                        5)));

            Assert
                .Same(
                    runTask,
                    completed);

            await runTask;

            Assert
                .False(
                    cancellationTokenSource.IsCancellationRequested);

            Assert
                .True(
                    stopwatch.ElapsedMilliseconds >= 250,
                    $"Pipe daemon exited too early ({stopwatch
                        .ElapsedMilliseconds}ms); idle watchdog may be firing before the 300ms timeout.");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory
                    .Delete(
                        tempDir,
                        recursive: true);
            }
        }
    }

    /// <summary>
    /// Different user names must produce different pipe names (per-user isolation, so
    /// two users on one machine never collide on the same kernel pipe object).
    /// </summary>
    [Fact]
    public void WindowsPipeName_Differs_For_Different_Users()
    {
        var alice
            = GlobalEndpoint
                .WindowsPipeName(
                    "alice");

        var bob
            = GlobalEndpoint
                .WindowsPipeName(
                    "bob");

        Assert
            .NotEqual(
                alice,
                bob);
    }

    /// <summary>
    /// The same user name must always hash to the same pipe name (deterministic, so
    /// client and daemon agree without a discovery file).
    /// </summary>
    [Fact]
    public void WindowsPipeName_Is_Deterministic_For_Same_User()
    {
        var first
            = GlobalEndpoint
                .WindowsPipeName(
                    "alice");

        var second
            = GlobalEndpoint
                .WindowsPipeName(
                    "alice");

        Assert
            .Equal(
                first,
                second);

        // Sanity: matches the documented csf-{hash}-global shape.
        Assert
            .StartsWith(
                "csf-",
                first);

        Assert
            .EndsWith(
                "-global",
                first);
    }

    private static Task<DaemonFormatResult> NoopDelegateAsync(
        string absolutePath,
        bool checkOnly,
        string? workspaceHint,
        CancellationToken cancellationToken)
        => Task
            .FromResult(
                new DaemonFormatResult(
                    EndOfLine: null,
                    ErrorMessage: null,
                    FormattedText: null,
                    InsertFinalNewline: null,
                    Status: DaemonFormatStatus.NoChange,
                    Utf8Bom: null));
}
