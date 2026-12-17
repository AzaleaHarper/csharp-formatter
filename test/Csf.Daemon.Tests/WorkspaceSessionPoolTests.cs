using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Pool semantics tests for <see cref="WorkspaceSessionPool"/>. The pool holds
/// <see cref="WorkspaceSession"/>s keyed by absolute workspace root; M1 has no
/// eviction so sessions accumulate (#207 M1).
/// </summary>
public class WorkspaceSessionPoolTests
    : IDisposable
{
    private readonly string _tempRoot;

    public WorkspaceSessionPoolTests()
    {
        _tempRoot
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-pool-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempRoot);
    }

    [Fact]
    public void Acquire_Moves_Entry_To_LRU_Head()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        workspaceSessionPool
            .Acquire(
                firstRoot)
            .Dispose();

        workspaceSessionPool
            .Acquire(
                secondRoot)
            .Dispose();

        // Order should be: secondRoot (head) → firstRoot (tail)
        var orderAfterTwoNewAcquires
            = workspaceSessionPool
                .Internal_LruOrderForTesting();

        Assert
            .Equal(
                new[]
                {
                    secondRoot,
                    firstRoot,
                },
                orderAfterTwoNewAcquires);

        // Touch firstRoot again — it should move to head
        workspaceSessionPool
            .Acquire(
                firstRoot)
            .Dispose();

        var orderAfterReTouch
            = workspaceSessionPool
                .Internal_LruOrderForTesting();

        Assert
            .Equal(
                new[]
                {
                    firstRoot,
                    secondRoot,
                },
                orderAfterReTouch);
    }

    [Fact]
    public void Acquire_Returns_Different_Sessions_For_Different_Roots()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var firstRoot
            = MakeDir(
                "workspace-a");

        var secondRoot
            = MakeDir(
                "workspace-b");

        using var firstLease
            = workspaceSessionPool
                .Acquire(
                    firstRoot);

        using var secondLease
            = workspaceSessionPool
                .Acquire(
                    secondRoot);

        Assert
            .NotSame(
                firstLease
                    .Session,
                secondLease
                    .Session);
    }

    [Fact]
    public void Acquire_Returns_Same_Session_For_Same_Root()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var workspaceRoot
            = MakeDir(
                "workspace");

        using var firstLease
            = workspaceSessionPool
                .Acquire(
                    workspaceRoot);

        using var secondLease
            = workspaceSessionPool
                .Acquire(
                    workspaceRoot);

        Assert
            .Same(
                firstLease
                    .Session,
                secondLease
                    .Session);
    }

    [Fact]
    public void Concurrent_Acquire_Does_Not_Create_Duplicate_Sessions()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var workspaceRoot
            = MakeDir(
                "workspace");

        var leases
            = new WorkspaceSessionLease[1000];

        Parallel
            .For(
                0,
                1000,
                i => leases[i]
                    = workspaceSessionPool
                        .Acquire(
                            workspaceRoot));

        // Every parallel Acquire must return the same underlying session, despite the
        // race. The pool's internal _lock makes the TryGetValue+construct+insert window
        // atomic so only one WorkspaceSession (and its FileSystemWatcher) is created.
        Assert
            .All(
                leases,
                lease => Assert
                    .Same(
                        leases[0]
                            .Session,
                        lease
                            .Session));

        foreach (var lease in leases)
        {
            lease
                .Dispose();
        }

        Assert
            .Equal(
                1,
                workspaceSessionPool
                    .Snapshot()
                    .SessionCount);
    }

    [Fact]
    public void Deferred_Dispose_Fires_When_Marked_Lease_Releases()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new(
                maxSessions: 1);

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        var workspaceSessionLease
            = workspaceSessionPool
                .Acquire(
                    firstRoot);

        // Acquire B over cap=1 → A pinned → mark A, accept over-cap, insert B
        workspaceSessionPool
            .Acquire(
                secondRoot)
            .Dispose();

        // A is still alive (pinned)
        Assert
            .False(
                IsSessionDisposed(
                    workspaceSessionLease
                        .Session));

        Assert
            .Equal(
                0L,
                workspaceSessionPool
                    .Snapshot()
                    .Evictions);

        // Release A's lease → deferred Dispose fires
        workspaceSessionLease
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
    public void Dispose_Disposes_Every_Session()
    {
        WorkspaceSessionPool workspaceSessionPool
            = new();

        var firstRoot
            = MakeDir(
                "ws-a");

        using var workspaceSessionLease
            = workspaceSessionPool
                .Acquire(
                    firstRoot);

        var workspaceSession
            = workspaceSessionLease
                .Session;

        // Snapshot() to force a load — the test needs the session to be in a loaded
        // state before pool dispose, so disposal actually has something to tear down.
        workspaceSession
            .Snapshot();

        workspaceSessionPool
            .Dispose();

        // After pool dispose, calling Snapshot on a session that was in the pool
        // must throw ObjectDisposedException — the session was disposed by the pool.
        Assert
            .Throws<ObjectDisposedException>(
                () => workspaceSession
                    .Snapshot());
    }

    [Fact]
    public void Eviction_All_Pinned_Accepts_Temporary_Overcap()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new(
                maxSessions: 2);

        var firstLease
            = workspaceSessionPool
                .Acquire(
                    MakeDir(
                        "ws-a"));

        var secondLease
            = workspaceSessionPool
                .Acquire(
                    MakeDir(
                        "ws-b"));

        var thirdLease
            = workspaceSessionPool
                .Acquire(
                    MakeDir(
                        "ws-c"));

        var poolSnapshot
            = workspaceSessionPool
                .Snapshot();

        Assert
            .Equal(
                3,
                poolSnapshot
                    .SessionCount);

        Assert
            .Equal(
                0L,
                poolSnapshot
                    .Evictions);

        firstLease
            .Dispose();

        secondLease
            .Dispose();

        thirdLease
            .Dispose();
    }

    [Fact]
    public void Eviction_At_Cap_Disposes_Oldest_Unpinned()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new(
                maxSessions: 2);

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        var thirdRoot
            = MakeDir(
                "ws-c");

        WorkspaceSession workspaceSession;

        using (var firstLease = workspaceSessionPool
            .Acquire(
                firstRoot))
        {
            workspaceSession
                = firstLease
                    .Session;
        }

        workspaceSessionPool
            .Acquire(
                secondRoot)
            .Dispose();

        // Third Acquire over cap: oldest unpinned (firstRoot) should be evicted
        workspaceSessionPool
            .Acquire(
                thirdRoot)
            .Dispose();

        var poolSnapshot
            = workspaceSessionPool
                .Snapshot();

        Assert
            .Equal(
                2,
                poolSnapshot
                    .SessionCount);

        Assert
            .Equal(
                1L,
                poolSnapshot
                    .Evictions);

        // The evicted session should now throw on use — Snapshot is the post-Phase-4
        // public mutator that throws ObjectDisposedException after Dispose.
        Assert
            .Throws<ObjectDisposedException>(
                () => workspaceSession
                    .Snapshot());
    }

    [Fact]
    public void Eviction_Skips_Pinned_Entry_Evicts_Next_Oldest()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new(
                maxSessions: 2);

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        var thirdRoot
            = MakeDir(
                "ws-c");

        // Hold A pinned; release B; acquire C → A pinned, B is unpinned LRU-tail-after-A
        var workspaceSessionLease
            = workspaceSessionPool
                .Acquire(
                    firstRoot);

        WorkspaceSession workspaceSession;

        // Capture B's session, then release the lease so B has LeaseCount=0
        using (var secondLease = workspaceSessionPool
            .Acquire(
                secondRoot))
        {
            workspaceSession
                = secondLease
                    .Session;
        }

        // LRU is: B (head, unpinned) ← A (tail, pinned)
        // Acquire C → cap exceeded → walk from tail → A pinned, mark+rotate → B unpinned, evict
        workspaceSessionPool
            .Acquire(
                thirdRoot)
            .Dispose();

        var poolSnapshot
            = workspaceSessionPool
                .Snapshot();

        // SessionCount: A (still pinned, marked), C (newly added). B was disposed.
        Assert
            .Equal(
                2,
                poolSnapshot
                    .SessionCount);

        Assert
            .Equal(
                1L,
                poolSnapshot
                    .Evictions);

        // firstSession (A) is alive — its lease is still held
        Assert
            .False(
                IsSessionDisposed(
                    workspaceSessionLease
                        .Session));

        Assert
            .True(
                IsSessionDisposed(
                    workspaceSession));

        workspaceSessionLease
            .Dispose();
    }

    [Fact]
    public void InvalidateAll_Calls_Invalidate_On_Every_Session()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        using var firstLease
            = workspaceSessionPool
                .Acquire(
                    firstRoot);

        using var secondLease
            = workspaceSessionPool
                .Acquire(
                    secondRoot);

        var firstSession
            = firstLease
                .Session;

        var secondSession
            = secondLease
                .Session;

        // Snapshot() to force a load on each session — the test needs both in a loaded
        // state so InvalidateAll() has something to clear.
        firstSession
            .Snapshot();

        secondSession
            .Snapshot();

        Assert
            .NotNull(
                firstSession
                    .LastLoadedAtOrNull);

        Assert
            .NotNull(
                secondSession
                    .LastLoadedAtOrNull);

        workspaceSessionPool
            .InvalidateAll();

        // Peek post-invalidate via LastLoadedAtOrNull so the assertion observes the
        // cleared state instead of forcing an immediate re-load.
        Assert
            .Null(
                firstSession
                    .LastLoadedAtOrNull);

        Assert
            .Null(
                secondSession
                    .LastLoadedAtOrNull);
    }

    [Fact]
    public void Lease_Dispose_Releases_Refcount()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var workspaceRoot
            = MakeDir(
                "workspace");

        var firstLease
            = workspaceSessionPool
                .Acquire(
                    workspaceRoot);

        var secondLease
            = workspaceSessionPool
                .Acquire(
                    workspaceRoot);

        // Same underlying session
        Assert
            .Same(
                firstLease
                    .Session,
                secondLease
                    .Session);

        // First dispose: refcount 2 → 1; session stays alive
        firstLease
            .Dispose();

        // Session still alive — Snapshot does not throw (it's the post-Phase-4 public
        // mutator that throws ObjectDisposedException if the session was disposed).
        var exception
            = Record
                .Exception(
                    () => secondLease
                        .Session
                        .Snapshot());

        Assert
            .Null(
                exception);

        // Second dispose: refcount 1 → 0; session still alive (no eviction without cap)
        secondLease
            .Dispose();

        Assert
            .Equal(
                1,
                workspaceSessionPool
                    .Snapshot()
                    .SessionCount);
    }

    [Fact]
    public void MaxSessions_Zero_Means_Unbounded()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new(
                maxSessions: 0);

        for (
            var i = 0;
            i < 100;
            i++)
        {
            workspaceSessionPool
                .Acquire(
                    MakeDir(
                        $"ws-{i}"))
                .Dispose();
        }

        var poolSnapshot
            = workspaceSessionPool
                .Snapshot();

        Assert
            .Equal(
                100,
                poolSnapshot
                    .SessionCount);

        Assert
            .Equal(
                0L,
                poolSnapshot
                    .Evictions);

        Assert
            .Equal(
                0,
                poolSnapshot
                    .MaxSessions);
    }

    [Fact]
    public void OnEvict_Callback_Exception_Swallowed()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new(
                maxSessions: 1,
                onEvict: _ => throw new InvalidOperationException(
                    "boom"));

        workspaceSessionPool
            .Acquire(
                MakeDir(
                    "ws-a"))
            .Dispose();

        // Callback throws; pool stays consistent
        var exception
            = Record
                .Exception(
                    () => workspaceSessionPool
                        .Acquire(
                            MakeDir(
                                "ws-b"))
                        .Dispose());

        Assert
            .Null(
                exception);

        Assert
            .Equal(
                1L,
                workspaceSessionPool
                    .Snapshot()
                    .Evictions);
    }

    [Fact]
    public void OnEvict_Callback_Fires_With_Correct_Payload()
    {
        List<EvictionEvent> capturedEvents
            = new();

        using WorkspaceSessionPool workspaceSessionPool
            = new(
                maxSessions: 1,
                onEvict: evictionEvent => capturedEvents
                    .Add(
                        evictionEvent));

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        // Snapshot() to force a load — the eviction callback's LoadedAt field is sourced
        // from the session's loaded state, so the test needs the session loaded before
        // we trigger eviction.
        using (var firstLease = workspaceSessionPool
            .Acquire(
                firstRoot))
        {
            firstLease
                .Session
                .Snapshot();
        }

        workspaceSessionPool
            .Acquire(
                secondRoot)
            .Dispose();

        Assert
            .Single(
                capturedEvents);

        var evictionEvent
            = capturedEvents[0];

        Assert
            .Equal(
                firstRoot,
                evictionEvent
                    .WorkspaceRoot);

        Assert
            .Equal(
                "lru",
                evictionEvent
                    .Reason);

        // evictionEvent.LoadedAt is the EvictionEvent wire record's field (not the
        // deleted WorkspaceSession.LoadedAt getter) — that's why this still reads .LoadedAt.
        Assert
            .NotNull(
                evictionEvent
                    .LoadedAt);
    }

    [Fact]
    public void OnEvict_Fires_With_Idle_Reason_For_Idle_Eviction()
    {
        List<EvictionEvent> capturedEvents
            = new();

        ManualClock clock
            = new();

        using WorkspaceSessionPool workspaceSessionPool
            = new(
                onEvict: evictionEvent => capturedEvents
                    .Add(
                        evictionEvent),
                sessionIdle: TimeSpan
                    .FromMilliseconds(
                        100),
                timeProvider: clock);

        workspaceSessionPool
            .Acquire(
                MakeDir(
                    "ws-a"))
            .Dispose();

        clock
            .Advance(
                TimeSpan
                    .FromMilliseconds(
                        300));

        workspaceSessionPool
            .Acquire(
                MakeDir(
                    "ws-b"))
            .Dispose();

        Assert
            .Single(
                capturedEvents);

        Assert
            .Equal(
                "idle",
                capturedEvents[0]
                    .Reason);
    }

    [Fact]
    public void ReAcquire_Clears_MarkedForEviction()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new(
                maxSessions: 1);

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        var firstLease
            = workspaceSessionPool
                .Acquire(
                    firstRoot);

        // Mark A by exceeding cap
        workspaceSessionPool
            .Acquire(
                secondRoot)
            .Dispose();

        // Re-Acquire A — should un-mark
        var firstLeaseSecond
            = workspaceSessionPool
                .Acquire(
                    firstRoot);

        // Release both A leases
        firstLease
            .Dispose();

        firstLeaseSecond
            .Dispose();

        // A should NOT be disposed — re-use cleared the mark
        Assert
            .False(
                IsSessionDisposed(
                    firstLeaseSecond
                        .Session));

        Assert
            .Equal(
                0L,
                workspaceSessionPool
                    .Snapshot()
                    .Evictions);
    }

    private static bool IsSessionDisposed(
        WorkspaceSession session)
    {
        // Snapshot is the public post-Phase-4 mutator that throws ObjectDisposedException
        // on a disposed session — use it as the "is this session disposed?" probe.
        try
        {
            session
                .Snapshot();

            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    [Fact]
    public void SessionIdle_Does_Not_Evict_Pinned_Idle_Session()
    {
        ManualClock clock
            = new();

        using WorkspaceSessionPool workspaceSessionPool
            = new(
                sessionIdle: TimeSpan
                    .FromMilliseconds(
                        100),
                timeProvider: clock);

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        using var workspaceSessionLease
            = workspaceSessionPool
                .Acquire(
                    firstRoot);

        clock
            .Advance(
                TimeSpan
                    .FromMilliseconds(
                        300));

        workspaceSessionPool
            .Acquire(
                secondRoot)
            .Dispose();

        var poolSnapshot
            = workspaceSessionPool
                .Snapshot();

        Assert
            .Equal(
                2,
                poolSnapshot
                    .SessionCount);

        Assert
            .Equal(
                0L,
                poolSnapshot
                    .Evictions);
    }

    [Fact]
    public void SessionIdle_Evicts_Unpinned_Idle_Session()
    {
        ManualClock clock
            = new();

        using WorkspaceSessionPool workspaceSessionPool
            = new(
                sessionIdle: TimeSpan
                    .FromMilliseconds(
                        100),
                timeProvider: clock);

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        workspaceSessionPool
            .Acquire(
                firstRoot)
            .Dispose();

        clock
            .Advance(
                TimeSpan
                    .FromMilliseconds(
                        300));

        workspaceSessionPool
            .Acquire(
                secondRoot)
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

    [Fact]
    public void SessionIdle_Updates_LastAcquiredAt_On_ReAcquire()
    {
        ManualClock clock
            = new();

        using WorkspaceSessionPool workspaceSessionPool
            = new(
                sessionIdle: TimeSpan
                    .FromMilliseconds(
                        200),
                timeProvider: clock);

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        workspaceSessionPool
            .Acquire(
                firstRoot)
            .Dispose();

        clock
            .Advance(
                TimeSpan
                    .FromMilliseconds(
                        150));

        workspaceSessionPool
            .Acquire(
                firstRoot)
            .Dispose(); // Re-touch resets LastAcquiredAt

        clock
            .Advance(
                TimeSpan
                    .FromMilliseconds(
                        150));

        workspaceSessionPool
            .Acquire(
                secondRoot)
            .Dispose();

        // A's last touch was 150 ms ago, under the 200 ms limit → NOT evicted
        Assert
            .Equal(
                2,
                workspaceSessionPool
                    .Snapshot()
                    .SessionCount);

        // 51 ms on, A has been idle 201 ms since its re-acquire (B 51 ms): the next new
        // session's sweep (the sweep runs when a session is created) evicts A alone. This
        // also shows the pool reads the given clock: on real time nothing here would ever
        // be idle long enough.
        clock
            .Advance(
                TimeSpan
                    .FromMilliseconds(
                        51));

        workspaceSessionPool
            .Acquire(
                MakeDir(
                    "ws-c"))
            .Dispose();

        Assert
            .Equal(
                2,
                workspaceSessionPool
                    .Snapshot()
                    .SessionCount);

        Assert
            .Equal(
                1L,
                workspaceSessionPool
                    .Snapshot()
                    .Evictions);
    }

    [Fact]
    public void SessionIdle_Zero_Disables_Sweep()
    {
        ManualClock clock
            = new();

        using WorkspaceSessionPool workspaceSessionPool
            = new(
                sessionIdle: TimeSpan.Zero,
                timeProvider: clock);

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        workspaceSessionPool
            .Acquire(
                firstRoot)
            .Dispose();

        clock
            .Advance(
                TimeSpan
                    .FromDays(
                        1));

        workspaceSessionPool
            .Acquire(
                secondRoot)
            .Dispose();

        var poolSnapshot
            = workspaceSessionPool
                .Snapshot();

        Assert
            .Equal(
                2,
                poolSnapshot
                    .SessionCount);

        Assert
            .Equal(
                0L,
                poolSnapshot
                    .Evictions);
    }

    [Fact]
    public void SnapshotSessions_Reports_LastAcquiredAt()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var workspaceRoot
            = MakeDir(
                "ws-a");

        var dateTimeOffset
            = DateTimeOffset.UtcNow;

        workspaceSessionPool
            .Acquire(
                workspaceRoot)
            .Dispose();

        var workspaceSessionSnapshot
            = workspaceSessionPool
                .SnapshotSessions()[0];

        Assert
            .True(
                workspaceSessionSnapshot.LastAcquiredAt >= dateTimeOffset);

        Assert
            .True(
                workspaceSessionSnapshot
                    .LastAcquiredAt
                    <= DateTimeOffset.UtcNow);
    }

    [Fact]
    public void SnapshotSessions_Reports_LeaseCount()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var workspaceRoot
            = MakeDir(
                "ws-a");

        using (var firstLease = workspaceSessionPool
            .Acquire(
                workspaceRoot))
        {
            var snapshot
                = workspaceSessionPool
                    .SnapshotSessions()[0];

            Assert
                .Equal(
                    1,
                    snapshot
                        .LeaseCount);
        }

        var afterReleaseSnapshot
            = workspaceSessionPool
                .SnapshotSessions()[0];

        Assert
            .Equal(
                0,
                afterReleaseSnapshot
                    .LeaseCount);
    }

    [Fact]
    public void SnapshotSessions_Reports_LoadedAt_And_TrackedFileCount()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var workspaceRoot
            = MakeDir(
                "ws-a");

        // Snapshot() to force a load — SnapshotSessions reports per-session LoadedAt
        // populated from the session's loaded state, which requires a forced load here.
        using (var lease = workspaceSessionPool
            .Acquire(
                workspaceRoot))
        {
            lease
                .Session
                .Snapshot();
        }

        // snapshot.LoadedAt / snapshot.TrackedFileCount are on the WorkspaceSessionSnapshot
        // wire record (not the deleted WorkspaceSession getters), so they remain readable.
        var workspaceSessionSnapshot
            = workspaceSessionPool
                .SnapshotSessions()[0];

        Assert
            .NotNull(
                workspaceSessionSnapshot
                    .LoadedAt);

        Assert
            .Equal(
                0,
                workspaceSessionSnapshot
                    .TrackedFileCount);
    }

    [Fact]
    public void SnapshotSessions_Reports_MarkedForEviction()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new(
                maxSessions: 1);

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        using var workspaceSessionLease
            = workspaceSessionPool
                .Acquire(
                    firstRoot);

        workspaceSessionPool
            .Acquire(
                secondRoot)
            .Dispose();

        var snapshots
            = workspaceSessionPool
                .SnapshotSessions();

        var workspaceSessionSnapshot
            = snapshots
                .Single(
                    s => s.WorkspaceRoot == firstRoot);

        Assert
            .True(
                workspaceSessionSnapshot
                    .MarkedForEviction);
    }

    [Fact]
    public void SnapshotSessions_Returns_Empty_When_Pool_Empty()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var sessions
            = workspaceSessionPool
                .SnapshotSessions();

        Assert
            .Empty(
                sessions);
    }

    [Fact]
    public void SnapshotSessions_Returns_Sessions_In_LRU_Order_Head_To_Tail()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        var thirdRoot
            = MakeDir(
                "ws-c");

        workspaceSessionPool
            .Acquire(
                firstRoot)
            .Dispose();

        workspaceSessionPool
            .Acquire(
                secondRoot)
            .Dispose();

        workspaceSessionPool
            .Acquire(
                thirdRoot)
            .Dispose();

        var snapshots
            = workspaceSessionPool
                .SnapshotSessions();

        Assert
            .Equal(
                new[]
                {
                    thirdRoot,
                    secondRoot,
                    firstRoot,
                },
                snapshots
                    .Select(
                        s => s
                            .WorkspaceRoot)
                    .ToArray());

        workspaceSessionPool
            .Acquire(
                firstRoot)
            .Dispose();

        var afterTouch
            = workspaceSessionPool
                .SnapshotSessions();

        Assert
            .Equal(
                new[]
                {
                    firstRoot,
                    thirdRoot,
                    secondRoot,
                },
                afterTouch
                    .Select(
                        s => s
                            .WorkspaceRoot)
                    .ToArray());
    }

    [Fact]
    public void Snapshot_MaxSessions_Reflects_Ctor_Arg()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new(
                maxSessions: 7);

        Assert
            .Equal(
                7,
                workspaceSessionPool
                    .Snapshot()
                    .MaxSessions);
    }

    [Fact]
    public void Snapshot_Returns_Aggregate_Of_Loaded_Sessions()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var emptySnapshot
            = workspaceSessionPool
                .Snapshot();

        Assert
            .Equal(
                0,
                emptySnapshot
                    .SessionCount);

        Assert
            .Equal(
                0,
                emptySnapshot
                    .TotalTrackedFiles);

        Assert
            .Equal(
                0L,
                emptySnapshot
                    .Evictions);

        Assert
            .Equal(
                16,
                emptySnapshot
                    .MaxSessions);

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        using var firstLease
            = workspaceSessionPool
                .Acquire(
                    firstRoot);

        using var secondLease
            = workspaceSessionPool
                .Acquire(
                    secondRoot);

        var firstSession
            = firstLease
                .Session;

        var secondSession
            = secondLease
                .Session;

        // Snapshot() to force a load — the test sums each session's TrackedFileCount
        // and checks it matches the pool aggregate. We capture each session's snapshot
        // into a local so we read TrackedFileCount from one coherent view (avoids torn
        // reads if the FSW or a sibling test fires an invalidation between assertions).
        var firstSnapshot
            = firstSession
                .Snapshot();

        var secondSnapshot
            = secondSession
                .Snapshot();

        var populatedSnapshot
            = workspaceSessionPool
                .Snapshot();

        Assert
            .Equal(
                2,
                populatedSnapshot
                    .SessionCount);

        Assert
            .Equal(
                firstSnapshot
                    .TrackedFileCount
                    + secondSnapshot
                        .TrackedFileCount,
                populatedSnapshot
                    .TotalTrackedFiles);

        Assert
            .NotNull(
                populatedSnapshot
                    .OldestLoadedAt);
    }

    [Fact]
    public void Targeted_Invalidate_Absent_Workspace_NoOp()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var exception
            = Record
                .Exception(
                    () => workspaceSessionPool
                        .Invalidate(
                            "/nonexistent/workspace"));

        Assert
            .Null(
                exception);
    }

    [Fact]
    public void Targeted_Invalidate_Present_Workspace()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var workspaceRoot
            = MakeDir(
                "ws-a");

        WorkspaceSession workspaceSession;

        // Snapshot() to force a load — the test verifies that Invalidate() clears the
        // loaded state, so we need a loaded state to clear.
        using (var lease = workspaceSessionPool
            .Acquire(
                workspaceRoot))
        {
            workspaceSession
                = lease
                    .Session;

            workspaceSession
                .Snapshot();
        }

        Assert
            .NotNull(
                workspaceSession
                    .LastLoadedAtOrNull);

        workspaceSessionPool
            .Invalidate(
                workspaceRoot);

        // Peek post-invalidate via LastLoadedAtOrNull so the assertion observes the
        // cleared state instead of forcing an immediate re-load.
        Assert
            .Null(
                workspaceSession
                    .LastLoadedAtOrNull);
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

    // The pool's clock in the idle tests: time moves only when a test moves it, so a busy
    // machine cannot push a session past its idle limit. On real time,
    // SessionIdle_Updates_LastAcquiredAt_On_ReAcquire (150 ms sleeps against a 200 ms
    // limit) failed main's CI run on 2026-12-12.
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

        public override DateTimeOffset GetUtcNow()
            => _now;
    }
}
