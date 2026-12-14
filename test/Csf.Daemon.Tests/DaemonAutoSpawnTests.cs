using Csf.Cli;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Pins the auto-spawn contract on <see cref="DaemonAutoSpawn"/> (slice of #154):
/// when an existing daemon is reachable the client connects without spawning, and
/// when the spawn target never produces a socket the helper surfaces a clear
/// <see cref="InvalidOperationException"/> within the configured wait budget.
/// </summary>
/// <remarks>
/// A full "spawn a real csf daemon" end-to-end is intentionally out of scope here —
/// it would couple the test to the test-output layout and risk forking the test
/// host. The two cases below pin the contract without that risk:
/// <list type="bullet">
/// <item>Already-running path: spawn target is a non-existent path — if the helper
/// ever calls <see cref="Process.Start(ProcessStartInfo)"/> at all the call throws
/// (file not found) and the test fails. A green run proves Start was never invoked
/// and the existing-daemon branch was taken.</item>
/// <item>Socket-never-appears path: spawn target is <c>/bin/true</c> — exits
/// immediately, never creates a socket, exercises the timeout branch.</item>
/// </list>
/// TODO(@ai-dev): this file pins a Csf.Cli surface (DaemonAutoSpawn) and should live in
/// Csf.Cli.Tests; deferred — see PR review (Minor #5).
/// </remarks>
public sealed class DaemonAutoSpawnTests
    : IDisposable
{
    private readonly CancellationTokenSource _cts
        = new();

    private readonly string _tempDir;

    public DaemonAutoSpawnTests()
    {
        _tempDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-auto-spawn-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempDir);
    }

    public void Dispose()
    {
        GC
            .SuppressFinalize(
                this);

        _cts
            .Cancel();

        _cts
            .Dispose();

        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory
                    .Delete(
                        _tempDir,
                        recursive: true);
            }
            catch (IOException)
            {
                // Best-effort cleanup — leftover socket files in the runtime dir
                // are harmless and another test run will overwrite them.
            }
        }
    }

    [Fact]
    public async Task TryConnectOrSpawnAsync_Returns_Existing_Daemon_Without_Spawning()
    {
        // Under #207 M1, DaemonAutoSpawn targets GlobalSocketPath.Resolve() by
        // default, but accepts an injected socket path for testability. Bind the
        // in-test daemon to a unique per-test path under _tempDir, then point the
        // helper at the same path — verifies the "existing daemon found" branch
        // is taken without requiring the global socket (which would collide with
        // a real daemon on the dev machine). The daemon advertises THIS client's
        // build identity so the version guard reuses it (a mismatch would respawn).
        var socketPath
            = Path
                .Combine(
                    _tempDir,
                    "global.sock");

        using DaemonServer daemonServer
            = new(
                formatDelegate: NoopDelegateAsync,
                socketPath: socketPath,
                workspaceRoot: _tempDir,
                identity: FormatBuildIdentity
                    .Current
                    .ToString());

        var task
            = daemonServer
                .RunAsync(
                    _cts.Token);

        try
        {
            await WaitForSocketAsync(
                socketPath);

            // A non-existent spawn target means Process.Start throws (file not
            // found) and the helper surfaces InvalidOperationException via
            // SpawnFailed. The test passes only when the existing-daemon branch
            // is taken and Start is never invoked.
            var daemonClient
                = await DaemonAutoSpawn
                    .TryConnectOrSpawnAsync(
                        cancellationToken: _cts.Token,
                        csfExecutablePath: "/no/such/csf-binary-for-test",
                        socketPath: socketPath);

            DaemonRequest daemonRequest
                = new(
                    Check: false,
                    Op: DaemonOp.Ping,
                    Path: null,
                    Workspace: null);

            var daemonResponse
                = await daemonClient
                    .SendAsync(
                        daemonRequest);

            Assert
                .NotEqual(
                    DaemonStatus.Errored,
                    daemonResponse.Status);

            // The matching daemon was reused, not shut down — its server task is still
            // running (the version guard only stops a mismatched daemon).
            Assert
                .False(
                    task.IsCompleted);
        }
        finally
        {
            await _cts
                .CancelAsync();

            try
            {
                await task
                    .WaitAsync(
                        TimeSpan
                            .FromSeconds(
                                5));
            }
            catch (OperationCanceledException)
            {
                // Expected.
            }
        }
    }

    [Fact]
    public async Task TryConnectOrSpawnAsync_Shuts_Down_And_Respawns_On_Identity_Mismatch()
    {
        // Version guard, respawn branch: a daemon advertising a DIFFERENT identity must
        // be shut down (op:shutdown → its socket disappears) before a fresh daemon is
        // spawned. The spawn target is /bin/true, which exits without recreating the
        // socket — so TryConnectOrSpawnAsync runs the guard, shuts the stale daemon
        // down, attempts a respawn, then times out waiting for the socket. The throw
        // is the expected signal that the respawn path was entered; the deterministic
        // proof of the SHUTDOWN is that the stale server's RunAsync task completes and
        // the socket file is gone.
        var socketPath
            = Path
                .Combine(
                    _tempDir,
                    "global.sock");

        using DaemonServer daemonServer
            = new(
                formatDelegate: NoopDelegateAsync,
                socketPath: socketPath,
                workspaceRoot: _tempDir,
                identity: "stale-identity-not-matching-this-build");

        using CancellationTokenSource cancellationTokenSource
            = new();

        var task
            = daemonServer
                .RunAsync(
                    cancellationTokenSource.Token);

        try
        {
            await WaitForSocketAsync(
                socketPath);

            await Assert
                .ThrowsAsync<InvalidOperationException>(
                    () =>
                        DaemonAutoSpawn
                            .TryConnectOrSpawnAsync(
                                cancellationToken: _cts.Token,
                                csfExecutablePath: "/bin/true",
                                socketPath: socketPath,
                                socketWaitTimeout: TimeSpan
                                    .FromMilliseconds(
                                        500)));

            // The stale daemon received op:shutdown and stopped on its own (we never
            // cancelled staleCts), and its socket file was removed — the two signals
            // the respawn path waits on.
            await task
                .WaitAsync(
                    TimeSpan
                        .FromSeconds(
                            5));

            Assert
                .True(
                    task.IsCompleted);

            Assert
                .False(
                    File
                        .Exists(
                            socketPath));
        }
        finally
        {
            await cancellationTokenSource
                .CancelAsync();

            try
            {
                await task
                    .WaitAsync(
                        TimeSpan
                            .FromSeconds(
                                5));
            }
            catch (OperationCanceledException)
            {
                // Expected if the daemon had not already stopped.
            }
        }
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

    private static async Task WaitForSocketAsync(
        string socketPath)
    {
        using CancellationTokenSource cancellationTokenSource
            = new(
                TimeSpan
                    .FromSeconds(
                        10));

        while (!File
            .Exists(
                socketPath))
        {
            await Task
                .Delay(
                    10,
                    cancellationTokenSource.Token);
        }
    }

    [Fact]
    public async Task TryConnectOrSpawnAsync_Throws_When_Socket_Never_Appears()
    {
        // /bin/true exits immediately and never creates a socket. The helper must
        // surface the timeout as an InvalidOperationException mentioning the spawn
        // target, with a short socketWaitTimeout so the test stays fast. The
        // injected socket path under _tempDir keeps the test isolated from any
        // real daemon that may be running on the dev machine's global socket.
        var socketPath
            = Path
                .Combine(
                    _tempDir,
                    "global.sock");

        var invalidOperationException
            = await Assert
                .ThrowsAsync<InvalidOperationException>(
                    () =>
                        DaemonAutoSpawn
                            .TryConnectOrSpawnAsync(
                                cancellationToken: _cts.Token,
                                csfExecutablePath: "/bin/true",
                                socketPath: socketPath,
                                socketWaitTimeout: TimeSpan
                                    .FromMilliseconds(
                                        500)));

        Assert
            .Contains(
                "/bin/true",
                invalidOperationException.Message);
    }
}
