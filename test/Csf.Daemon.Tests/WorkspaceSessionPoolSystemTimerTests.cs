using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// The idle sweep on the system clock. <see cref="WorkspaceSessionPoolIdleTimerTests"/>
/// drives the sweep by hand through a clock of its own; here the pool is given none, so
/// its timer is a real one, and it evicts an idle session with nobody calling Acquire or
/// SweepIdleNow. The idle time is shorter than the shortest sweep period, so the first tick
/// finds the session idle; the test waits for the eviction event, never for a time.
/// </summary>
public sealed class WorkspaceSessionPoolSystemTimerTests
    : IDisposable
{
    private readonly string _tempRoot
        = Directory
            .CreateTempSubdirectory(
                "csf-pool-clock-")
            .FullName;

    public void Dispose()
    {
        Directory
            .Delete(
                _tempRoot,
                recursive: true);
    }

    [Fact]
    public async Task The_Real_Timer_Evicts_An_Idle_Session_With_No_Call_From_Anyone()
    {
        TaskCompletionSource<EvictionEvent> evicted
            = new(
                TaskCreationOptions.RunContinuationsAsynchronously);

        using WorkspaceSessionPool pool
            = new(
                onEvict: evictionEvent => evicted
                    .TrySetResult(
                        evictionEvent),
                sessionIdle: TimeSpan
                    .FromMilliseconds(
                        100));

        var root
            = Path
                .Combine(
                    _tempRoot,
                    "ws-a");

        Directory
            .CreateDirectory(
                root);

        pool
            .Acquire(
                root)
            .Dispose();

        var eviction
            = await evicted
                .Task
                .WaitAsync(
                    TimeSpan
                        .FromSeconds(
                            30));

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
}
