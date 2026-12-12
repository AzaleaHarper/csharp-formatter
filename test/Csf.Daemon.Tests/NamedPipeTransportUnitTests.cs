using System.Diagnostics;
using Csf.Daemon.Transport;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Transport-level unit tests for the named-pipe path that do not need a full daemon:
/// the per-user pipe-name determinism contract, the idle-timeout behavior over the
/// pipe listener (proving the watchdog fires regardless of transport), and the
/// listener's pipe instances (one always holds the pipe name while it listens).
/// </summary>
public sealed class NamedPipeTransportUnitTests
{
    private static readonly NamedPipeDaemonTransportFactory PipeFactory
        = new();

    /// <summary>
    /// Disposing the listener releases the instance it created for the next client: once
    /// the handed-off connection is closed too, nothing holds the pipe name and a connect
    /// times out (the named-pipe "no daemon" signal).
    /// </summary>
    [Fact]
    public async Task Disposed_Listener_Releases_The_Pipe_Name()
    {
        var pipeName
            = $"csf-test-release-{Guid.NewGuid():N}";

        NamedPipeDaemonConnector namedPipeDaemonConnector
            = new(
                pipeName);

        using (NamedPipeDaemonListener namedPipeDaemonListener = new(pipeName))
        {
            namedPipeDaemonListener
                .Start();

            var accept
                = namedPipeDaemonListener
                    .AcceptAsync(
                        CancellationToken.None);

            await using var client
                = await namedPipeDaemonConnector
                    .ConnectAsync(
                        CancellationToken.None);

            await using var server
                = await accept;
        }

        await Assert
            .ThrowsAsync<TimeoutException>(
                () =>
                    namedPipeDaemonConnector
                        .ConnectAsync(
                            CancellationToken.None));
    }

    /// <summary>
    /// <see cref="NamedPipeDaemonListener.Start"/> creates the first pipe instance, as the
    /// listener contract says, so a client can connect before the first
    /// <see cref="NamedPipeDaemonListener.AcceptAsync"/>.
    /// </summary>
    [Fact]
    public async Task Listener_Serves_A_Client_That_Connected_Before_The_First_Accept()
    {
        var pipeName
            = $"csf-test-start-{Guid.NewGuid():N}";

        using NamedPipeDaemonListener namedPipeDaemonListener
            = new(
                pipeName);

        namedPipeDaemonListener
            .Start();

        await using var client
            = await new NamedPipeDaemonConnector(
                pipeName)
                .ConnectAsync(
                    CancellationToken.None);

        await using var server
            = await namedPipeDaemonListener
                .AcceptAsync(
                    CancellationToken.None)
                .WaitAsync(
                    TimeSpan
                        .FromSeconds(
                            5));

        await AssertConnectedAsync(
            client,
            server);
    }

    // One byte each way: both ends hold the same live connection.
    private static async Task AssertConnectedAsync(
        Stream client,
        Stream server)
    {
        var buffer
            = new byte[1];

        await client
            .WriteAsync(
                new byte[]
                {
                    42
                });

        await client
            .FlushAsync();

        Assert
            .Equal(
                1,
                await server
                    .ReadAsync(
                        buffer));

        Assert
            .Equal(
                42,
                buffer[0]);

        await server
            .WriteAsync(
                new byte[]
                {
                    7
                });

        await server
            .FlushAsync();

        Assert
            .Equal(
                1,
                await client
                    .ReadAsync(
                        buffer));

        Assert
            .Equal(
                7,
                buffer[0]);
    }

    /// <summary>
    /// A client that connects while the previous connection is still being handled is
    /// served once that connection closes, even though the accept loop had not asked for
    /// the next client yet: the listener creates the next pipe instance as soon as a
    /// client connects. Before, on Unix the listening socket all instances share closed
    /// with the last one and reset the waiting client (an errored ping right after a
    /// reload in CI, 2026-12-12).
    /// </summary>
    [Fact]
    public async Task Listener_Serves_A_Client_That_Connected_While_The_Previous_Was_Handled()
    {
        var pipeName
            = $"csf-test-gap-{Guid.NewGuid():N}";

        using NamedPipeDaemonListener namedPipeDaemonListener
            = new(
                pipeName);

        namedPipeDaemonListener
            .Start();

        NamedPipeDaemonConnector namedPipeDaemonConnector
            = new(
                pipeName);

        var firstAccept
            = namedPipeDaemonListener
                .AcceptAsync(
                    CancellationToken.None);

        var firstClient
            = await namedPipeDaemonConnector
                .ConnectAsync(
                    CancellationToken.None);

        var firstServer
            = await firstAccept;

        await using var secondClient
            = await namedPipeDaemonConnector
                .ConnectAsync(
                    CancellationToken.None);

        // The first request finishes before the loop's next AcceptAsync, as a handler
        // that answers at once does.
        await firstServer
            .DisposeAsync();

        await firstClient
            .DisposeAsync();

        await using var secondServer
            = await namedPipeDaemonListener
                .AcceptAsync(
                    CancellationToken.None)
                .WaitAsync(
                    TimeSpan
                        .FromSeconds(
                            5));

        await AssertConnectedAsync(
            secondClient,
            secondServer);
    }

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
