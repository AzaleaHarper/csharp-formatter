using Csf.Daemon;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// How the parsed <see cref="CommandLineOptions.SessionIdle"/> becomes the
/// <see cref="WorkspaceSessionPool"/>'s idle through <see cref="Program.ResolvePoolSessionIdle"/>,
/// as <c>RunDaemonServerAsync</c> does: an unspecified <c>--session-idle</c> (1h) enables eviction,
/// and <c>--session-idle 0</c> disables it. Eviction timing is proven with a small injected idle
/// rather than an hour.
/// </summary>
public sealed class CommandLineSessionIdleCompositionTests
    : IDisposable
{
    private readonly string _tempRoot;

    public CommandLineSessionIdleCompositionTests()
    {
        _tempRoot
            = Path.Combine(
                Path.GetTempPath(),
                $"csf-session-idle-comp-{Guid.NewGuid():N}");

        Directory.CreateDirectory(
            _tempRoot);
    }

    [Fact]
    public void Composed_Pool_From_Unspecified_Default_Evicts_Idle_Session()
    {
        // A small positive idle takes the same branch as the 1h default, so eviction is proven
        // without waiting an hour.
        var poolSessionIdle
            = Program.ResolvePoolSessionIdle(
                TimeSpan.FromMilliseconds(
                    100));

        ManualClock manualClock
            = new();

        using WorkspaceSessionPool workspaceSessionPool
            = new(
                sessionIdle: poolSessionIdle,
                timeProvider: manualClock);

        workspaceSessionPool
            .Acquire(
                MakeDir(
                    "ws-a"))
            .Dispose();

        // The idle passes on the test's own clock, and the sweep runs when asked: a real
        // timer on a loaded machine may not have fired yet, and a real sleep proves nothing.
        manualClock
            .Advance(
                TimeSpan.FromMilliseconds(
                    300));

        workspaceSessionPool.SweepIdleNow();

        workspaceSessionPool
            .Acquire(
                MakeDir(
                    "ws-b"))
            .Dispose();

        var poolSnapshot
            = workspaceSessionPool.Snapshot();

        Assert.Equal(
            1,
            poolSnapshot.SessionCount);

        Assert.Equal(
            1L,
            poolSnapshot.Evictions);
    }

    private string MakeDir(
        string relativePath)
    {
        var directoryPath
            = Path.Combine(
                _tempRoot,
                relativePath);

        Directory.CreateDirectory(
            directoryPath);

        return directoryPath;
    }

    public void Dispose()
    {
        GC.SuppressFinalize(
            this);

        if (Directory.Exists(
            _tempRoot))
        {
            Directory.Delete(
                _tempRoot,
                recursive: true);
        }
    }

    [Fact]
    public void ResolvePoolSessionIdle_Maps_Positive_Duration_To_Itself()
        => Assert.Equal(
            TimeSpan.FromMinutes(
                30),
            Program.ResolvePoolSessionIdle(
                TimeSpan.FromMinutes(
                    30)));

    [Fact]
    public void ResolvePoolSessionIdle_Maps_Zero_To_Null_Disabling_Eviction()
        => Assert.Null(
            Program.ResolvePoolSessionIdle(
                TimeSpan.Zero));

    [Fact]
    public void Unspecified_Daemon_Composes_To_Enabled_Eviction()
    {
        // An auto-spawned daemon passes no --session-idle, so the default must leave eviction on.
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "daemon",
                ]);

        var poolSessionIdle
            = Program.ResolvePoolSessionIdle(
                commandLineOptions.SessionIdle);

        Assert.Equal(
            TimeSpan.FromHours(
                1),
            poolSessionIdle);
    }

    [Fact]
    public void Unspecified_Daemon_With_Session_Idle_Zero_Composes_To_Disabled_Eviction()
    {
        // `--session-idle 0` must reach the pool as no idle at all, so the warm workspace is never
        // evicted.
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "daemon",
                    "--session-idle",
                    "0",
                ]);

        var poolSessionIdle
            = Program.ResolvePoolSessionIdle(
                commandLineOptions.SessionIdle);

        Assert.Null(
            poolSessionIdle);
    }

    // A clock the test moves by hand; the pool's own sweep timer is a no-op under it.
    private sealed class ManualClock
        : TimeProvider
    {
        private DateTimeOffset _now
            = new(
                2026,
                1,
                1,
                0,
                0,
                0,
                TimeSpan.Zero);

        public void Advance(
            TimeSpan by)
            => _now += by;

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period)
            => new NoTimer();

        public override DateTimeOffset GetUtcNow()
            => _now;

        private sealed class NoTimer
            : ITimer
        {
            public bool Change(
                TimeSpan dueTime,
                TimeSpan period)
                => true;

            public void Dispose() { }

            public ValueTask DisposeAsync()
                => ValueTask.CompletedTask;
        }
    }
}
