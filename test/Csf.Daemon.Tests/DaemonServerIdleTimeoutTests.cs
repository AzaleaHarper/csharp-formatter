using System.Diagnostics;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Pins the idle-timeout contract on <see cref="DaemonServer"/> (slice of #154):
/// when configured with a non-null <c>idleTimeout</c> and no connection arrives
/// for that long, the server cancels its own shutdown source and <c>RunAsync</c>
/// returns. When <c>idleTimeout</c> is null the server runs until externally
/// cancelled, matching the prior default behaviour.
/// </summary>
/// <remarks>
/// The watchdog wakes at ~10% of the configured idleTimeout (floor 100ms), so a
/// 300ms idleTimeout fires within a few hundred milliseconds of becoming idle.
/// Test bounds are generous to tolerate CI scheduling jitter without being so
/// loose that a real regression (watchdog never firing) hides.
/// </remarks>
public sealed class DaemonServerIdleTimeoutTests
    : IDisposable
{
    private readonly CancellationTokenSource _cts
        = new();

    private readonly string _socketPath;

    private readonly string _tempDir;

    public DaemonServerIdleTimeoutTests()
    {
        _tempDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-idle-timeout-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempDir);

        _socketPath
            = Path
                .Combine(
                    _tempDir,
                    "idle.sock");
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
            Directory
                .Delete(
                    _tempDir,
                    recursive: true);
        }
    }

    [Fact]
    public async Task RunAsync_Does_Not_Self_Exit_When_IdleTimeout_Is_Null()
    {
        // Without a configured timeout the server must run until externally cancelled.
        // Regression guard: the default behaviour of every daemon test prior to this
        // PR depends on no self-shutdown.
        using DaemonServer daemonServer
            = new(
                NoopDelegateAsync,
                _socketPath,
                _tempDir,
                idleTimeout: null);

        var runTask
            = daemonServer
                .RunAsync(
                    _cts.Token);

        // Wait long enough that an erroneously-active watchdog would have fired.
        var completed
            = await Task
                .WhenAny(
                    runTask,
                    Task
                        .Delay(
                            TimeSpan
                                .FromMilliseconds(
                                    500)));

        Assert
            .NotSame(
                runTask,
                completed);

        // Tear it down explicitly via cancellation; runTask should then complete.
        _cts
            .Cancel();

        await runTask;
    }

    [Fact]
    public async Task RunAsync_Exits_When_Idle_Beyond_Configured_Timeout()
    {
        // Short timeout — the watchdog ticks at idleTimeout/10 (floor 100ms), so
        // 300ms means the first tick fires at ~100ms and observes idle ≥ 300ms by
        // tick three (~300ms wall). RunAsync must return without us cancelling _cts.
        using DaemonServer daemonServer
            = new(
                NoopDelegateAsync,
                _socketPath,
                _tempDir,
                idleTimeout: TimeSpan
                    .FromMilliseconds(
                        300));

        var stopwatch
            = Stopwatch.StartNew();

        var runTask
            = daemonServer
                .RunAsync(
                    _cts.Token);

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

        // The server exited on its own; we never touched _cts.
        Assert
            .False(
                _cts.IsCancellationRequested);

        Assert
            .True(
                stopwatch.ElapsedMilliseconds >= 250,
                $"Server exited too early ({stopwatch
                    .ElapsedMilliseconds}ms); idle watchdog may be firing before the configured 300ms timeout.");

        Assert
            .True(
                stopwatch.ElapsedMilliseconds < 5_000,
                $"Server did not exit within 5s of becoming idle ({stopwatch
                    .ElapsedMilliseconds}ms) — watchdog likely never observed the idle window.");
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
