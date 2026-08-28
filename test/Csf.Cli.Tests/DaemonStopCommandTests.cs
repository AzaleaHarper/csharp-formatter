using Csf.Daemon;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Behaviour tests for <see cref="DaemonStopCommand"/> (slice 4 lifecycle, the
/// hidden <c>csf daemon --stop</c> verb). Verifies the two paths:
/// <list type="bullet">
/// <item>against a RUNNING daemon (an in-process <see cref="DaemonServer"/> bound to
/// an explicit socket) it sends <see cref="DaemonOp.Shutdown"/>, the server stops,
/// and it returns <c>0</c>;</item>
/// <item>against NO daemon (no socket, or a stale socket file with no listener) it
/// returns <c>0</c> without throwing — stopping an absent daemon is a no-op.</item>
/// </list>
/// The <c>socketPath</c> seam keeps every case off the real global socket and
/// deterministic.
/// </summary>
public sealed class DaemonStopCommandTests
    : IDisposable
{
    private readonly string _socketPath;

    private readonly string _tempDir;

    public DaemonStopCommandTests()
    {
        _tempDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-daemon-stop-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempDir);

        _socketPath
            = Path
                .Combine(
                    _tempDir,
                    "stop.sock");
    }

    public void Dispose()
    {
        GC
            .SuppressFinalize(
                this);

        if (Directory.Exists(_tempDir))
        {
            Directory
                .Delete(
                    _tempDir,
                    recursive: true);
        }
    }

    [Fact]
    public async Task Stop_Against_No_Daemon_Returns_Zero()
    {
        // No server was started, so the socket file does not exist: stop is a no-op.
        var exitCode
            = await DaemonStopCommand
                .RunAsync(
                    cancellationToken: CancellationToken.None,
                    socketPath: _socketPath);

        Assert
            .Equal(
                0,
                exitCode);
    }

    [Fact]
    public async Task Stop_Against_Running_Daemon_Stops_It_And_Returns_Zero()
    {
        using CancellationTokenSource cancellationTokenSource
            = new();

        // The public multi-workspace ctor (the production daemon-default shape):
        // per-request routing, no single workspace root. op:shutdown is all --stop
        // exercises, so a no-op format delegate suffices.
        using DaemonServer daemonServer
            = new(
                NoopFormatDelegateAsync,
                _socketPath);

        var task
            = daemonServer
                .RunAsync(
                    cancellationTokenSource.Token);

        await WaitForSocketAsync();

        var exitCode
            = await DaemonStopCommand
                .RunAsync(
                    cancellationToken: CancellationToken.None,
                    socketPath: _socketPath);

        Assert
            .Equal(
                0,
                exitCode);

        // The shutdown op cancelled the server's own shutdown source, so RunAsync
        // returns shortly without us touching cts.
        await task
            .WaitAsync(
                TimeSpan
                    .FromSeconds(
                        5));

        Assert
            .False(
                cancellationTokenSource.IsCancellationRequested);
    }

    private async Task WaitForSocketAsync()
    {
        using CancellationTokenSource cancellationTokenSource
            = new(
                TimeSpan
                    .FromSeconds(
                        10));

        while (!File
            .Exists(
                _socketPath))
        {
            await Task
                .Delay(
                    10,
                    cancellationTokenSource.Token);
        }
    }

    [Fact]
    public async Task Stop_Against_Stale_Socket_File_Returns_Zero()
    {
        // A leftover socket file with no listening process must not wedge --stop:
        // the connect fails, the file never disappears, and after the (here tiny)
        // socket-gone timeout the command reports "no daemon running" and exits 0.
        // The short timeout keeps the test fast — a stale file never vanishes.
        await File
            .WriteAllTextAsync(
                _socketPath,
                "");

        var exitCode
            = await DaemonStopCommand
                .RunAsync(
                    cancellationToken: CancellationToken.None,
                    socketGoneTimeout: TimeSpan
                        .FromMilliseconds(
                            200),
                    socketPath: _socketPath);

        Assert
            .Equal(
                0,
                exitCode);
    }

    private static Task<DaemonFormatResult> NoopFormatDelegateAsync(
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
