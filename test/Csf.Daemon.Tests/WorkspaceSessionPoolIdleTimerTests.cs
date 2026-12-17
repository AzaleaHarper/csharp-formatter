using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// The pool sweeps idle sessions on a timer of its own. Before, the sweep ran only inside
/// Acquire, so the last sessions of a quiet daemon stayed, with their memory, until somebody
/// asked for another one. The clock and the timer are the test's, so the sweep is driven by
/// hand.
/// </summary>
public sealed class WorkspaceSessionPoolIdleTimerTests
    : IDisposable
{
    private readonly string _tempRoot
        = Directory
            .CreateTempSubdirectory(
                "csf-pool-timer-")
            .FullName;

    [Fact]
    public void A_Leased_Session_Survives_The_Timer()
    {
        List<EvictionEvent> evictions
            = new();

        RecordingClock clock
            = new();

        using WorkspaceSessionPool pool
            = new(
                onEvict: evictions
                    .Add,
                sessionIdle: TimeSpan
                    .FromMinutes(
                        5),
                timeProvider: clock);

        using var lease
            = pool
                .Acquire(
                    MakeDir(
                        "ws-a"));

        clock
            .Advance(
                TimeSpan
                    .FromHours(
                        1));

        clock
            .FireTimer();

        Assert
            .Empty(
                evictions);
    }

    [Fact]
    public void An_Idle_Session_Is_Evicted_By_The_Timer_Without_An_Acquire()
    {
        List<EvictionEvent> evictions
            = new();

        RecordingClock clock
            = new();

        using WorkspaceSessionPool pool
            = new(
                onEvict: evictions
                    .Add,
                sessionIdle: TimeSpan
                    .FromMinutes(
                        5),
                timeProvider: clock);

        var root
            = MakeDir(
                "ws-a");

        pool
            .Acquire(
                root)
            .Dispose();

        clock
            .Advance(
                TimeSpan
                    .FromMinutes(
                        6));

        Assert
            .Empty(
                evictions);

        clock
            .FireTimer();

        var eviction
            = Assert
                .Single(
                    evictions);

        Assert
            .Equal(
                "idle",
                eviction
                    .Reason);

        Assert
            .Equal(
                root,
                eviction
                    .WorkspaceRoot);

        Assert
            .Empty(
                pool
                    .Internal_LruOrderForTesting());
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
        Directory
            .Delete(
                _tempRoot,
                recursive: true);
    }

    [Fact]
    public void Disposing_The_Pool_Disposes_The_Timer()
    {
        RecordingClock clock
            = new();

        WorkspaceSessionPool pool
            = new(
                sessionIdle: TimeSpan
                    .FromMinutes(
                        5),
                timeProvider: clock);

        pool
            .Dispose();

        Assert
            .True(
                clock
                    .TimerDisposed);
    }

    [Fact]
    public void No_Idle_Time_Means_No_Timer()
    {
        RecordingClock clock
            = new();

        using WorkspaceSessionPool pool
            = new(
                sessionIdle: TimeSpan.Zero,
                timeProvider: clock);

        Assert
            .Null(
                clock
                    .TimerPeriod);
    }

    [Fact]
    public void The_Timer_Runs_At_A_Tenth_Of_The_Idle_Time_Within_Bounds()
    {
        Assert
            .Equal(
                TimeSpan
                    .FromSeconds(
                        30),
                WorkspaceSessionPool
                    .IdleSweepPeriod(
                        TimeSpan
                            .FromMinutes(
                                5)));

        Assert
            .Equal(
                WorkspaceSessionPool.MaxIdleSweepPeriod,
                WorkspaceSessionPool
                    .IdleSweepPeriod(
                        TimeSpan
                            .FromHours(
                                1)));

        Assert
            .Equal(
                WorkspaceSessionPool.MinIdleSweepPeriod,
                WorkspaceSessionPool
                    .IdleSweepPeriod(
                        TimeSpan
                            .FromMilliseconds(
                                100)));

        RecordingClock clock
            = new();

        using WorkspaceSessionPool pool
            = new(
                sessionIdle: TimeSpan
                    .FromHours(
                        1),
                timeProvider: clock);

        Assert
            .Equal(
                TimeSpan
                    .FromMinutes(
                        1),
                clock
                    .TimerPeriod);
    }

    // A clock the test moves by hand, whose one timer the test fires by hand.
    private sealed class RecordingClock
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

        private TimerCallback? _timerCallback;

        public bool TimerDisposed { get; private set; }

        public TimeSpan? TimerPeriod { get; private set; }

        public void Advance(
            TimeSpan by)
            => _now += by;

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period)
        {
            _timerCallback
                = callback;

            TimerPeriod
                = period;

            return new RecordedTimer(
                this);
        }

        public void FireTimer()
            => _timerCallback
                ?.Invoke(
                    null);

        public override DateTimeOffset GetUtcNow()
            => _now;

        private sealed class RecordedTimer(
            RecordingClock owner)
            : ITimer
        {
            public bool Change(
                TimeSpan dueTime,
                TimeSpan period)
                => true;

            public void Dispose()
                => owner
                    .TimerDisposed = true;

            public ValueTask DisposeAsync()
            {
                Dispose();

                return ValueTask.CompletedTask;
            }
        }
    }
}
