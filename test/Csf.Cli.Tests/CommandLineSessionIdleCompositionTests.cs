using Csf.Daemon;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Pins the composition root for workspace idle eviction (slice 4 lifecycle): how
/// the parsed <see cref="CommandLineOptions.SessionIdle"/> maps to the
/// <see cref="WorkspaceSessionPool"/>'s nullable idle via
/// <see cref="Program.ResolvePoolSessionIdle"/>, which is what
/// <c>RunDaemonServerAsync</c> calls.
/// <para>
/// The contract under test:
/// <list type="bullet">
/// <item>an UNSPECIFIED <c>--session-idle</c> (default 1h) → a non-null pool idle =
/// eviction ENABLED (so the auto-spawned daemon evicts idle workspaces after 1h —
/// they are the timed accessories under the immortal daemon);</item>
/// <item><c>--session-idle 0</c> → a null pool idle = eviction DISABLED (the escape
/// hatch that keeps a warm workspace immortal alongside the daemon).</item>
/// </list>
/// The actual eviction TIMING is proven against a small injected idle (not 1h) by
/// reusing the pool's own idle-eviction behaviour.
/// </para>
/// </summary>
public sealed class CommandLineSessionIdleCompositionTests
    : IDisposable
{
    private readonly string _tempRoot;

    public CommandLineSessionIdleCompositionTests()
    {
        _tempRoot
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-session-idle-comp-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempRoot);
    }

    [Fact]
    public void Composed_Pool_From_Unspecified_Default_Evicts_Idle_Session()
    {
        // End-to-end of the composition seam: feed ResolvePoolSessionIdle a small
        // positive idle (standing in for the 1h default — same non-zero branch) and
        // confirm the resulting pool actually evicts an unpinned idle session. This
        // bridges "unspecified daemon → eviction enabled" to the pool's proven
        // idle-eviction behaviour without waiting an hour.
        var poolSessionIdle
            = Program
                .ResolvePoolSessionIdle(
                    TimeSpan
                        .FromMilliseconds(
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
                TimeSpan
                    .FromMilliseconds(
                        300));

        workspaceSessionPool
            .SweepIdleNow();

        workspaceSessionPool
            .Acquire(
                MakeDir(
                    "ws-b"))
            .Dispose();

        var poolSnapshot
            = workspaceSessionPool
                .Snapshot();

        Assert
            .Equal(
                1,
                poolSnapshot
                    .SessionCount);

        Assert
            .Equal(
                1L,
                poolSnapshot
                    .Evictions);
    }

    private string MakeDir(
        string relativePath)
    {
        var directoryPath
            = Path
                .Combine(
                    _tempRoot,
                    relativePath);

        Directory
            .CreateDirectory(
                directoryPath);

        return directoryPath;
    }

    public void Dispose()
    {
        GC
            .SuppressFinalize(
                this);

        if (Directory
            .Exists(
                _tempRoot))
        {
            Directory
                .Delete(
                    _tempRoot,
                    recursive: true);
        }
    }

    [Fact]
    public void ResolvePoolSessionIdle_Maps_Positive_Duration_To_Itself()
        => Assert
            .Equal(
                TimeSpan
                    .FromMinutes(
                        30),
                Program
                    .ResolvePoolSessionIdle(
                        TimeSpan
                            .FromMinutes(
                                30)));

    [Fact]
    public void ResolvePoolSessionIdle_Maps_Zero_To_Null_Disabling_Eviction()
        => Assert
            .Null(
                Program
                    .ResolvePoolSessionIdle(
                        TimeSpan.Zero));

    [Fact]
    public void Unspecified_Daemon_Composes_To_Enabled_Eviction()
    {
        // Parse an auto-spawn-shaped `csf daemon` (no --session-idle) and run its
        // SessionIdle through the same map the server uses: the result must be a
        // non-null 1h idle, i.e. eviction is ON for the immortal daemon's workspaces.
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon"
                    ]);

        var poolSessionIdle
            = Program
                .ResolvePoolSessionIdle(
                    commandLineOptions
                        .SessionIdle);

        Assert
            .Equal(
                TimeSpan
                    .FromHours(
                        1),
                poolSessionIdle);
    }

    [Fact]
    public void Unspecified_Daemon_With_Session_Idle_Zero_Composes_To_Disabled_Eviction()
    {
        // The escape hatch end-to-end: `csf daemon --session-idle 0` composes to a
        // null pool idle, so the warm workspace is never evicted (immortal alongside
        // the daemon).
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--session-idle",
                        "0"
                    ]);

        var poolSessionIdle
            = Program
                .ResolvePoolSessionIdle(
                    commandLineOptions
                        .SessionIdle);

        Assert
            .Null(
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
