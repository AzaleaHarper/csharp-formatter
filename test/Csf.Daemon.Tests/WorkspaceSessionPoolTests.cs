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
            = Path.Combine(
                Path.GetTempPath(),
                $"csf-pool-{Guid.NewGuid():N}");

        Directory.CreateDirectory(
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

        Assert.Equal(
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

        Assert.Equal(
            new[]
            {
                firstRoot,
                secondRoot,
            },
            orderAfterReTouch);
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

        Assert.NotSame(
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

        Assert.Same(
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

        Parallel.For(
            0,
            1000,
            i => leases[i] = workspaceSessionPool.Acquire(workspaceRoot));

        // Every parallel Acquire must return the same underlying session, despite the
        // race. The pool's internal _lock makes the TryGetValue+construct+insert window
        // atomic so only one WorkspaceSession (and its FileSystemWatcher) is created.
        Assert.All(
            leases,
            lease => Assert.Same(leases[0].Session, lease.Session));

        foreach (var lease in leases)
        {
            lease
                .Dispose();
        }

        Assert.Equal(
            1,
            workspaceSessionPool
                .Snapshot()
                .SessionCount);
    }

    public void Dispose()
    {
        GC.SuppressFinalize(
            this);

        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(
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

        workspaceSession
            .EnsureFresh();

        workspaceSessionPool
            .Dispose();

        // After pool dispose, calling EnsureFresh on a session that was in the pool
        // must throw ObjectDisposedException — the session was disposed by the pool.
        Assert.Throws<ObjectDisposedException>(() => workspaceSession.EnsureFresh());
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

        using (var firstLease = workspaceSessionPool.Acquire(firstRoot))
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

        Assert.Equal(
            2,
            poolSnapshot
                .SessionCount);

        Assert.Equal(
            1L,
            poolSnapshot
                .Evictions);

        // The evicted session should now throw on use
        Assert.Throws<ObjectDisposedException>(() => workspaceSession.EnsureFresh());
    }

    [Fact]
    public void Eviction_All_Pinned_Accepts_Temporary_Overcap()
    {
        using WorkspaceSessionPool pool
            = new(
                maxSessions: 2);

        var firstLease
            = pool
                .Acquire(
                    MakeDir("ws-a"));

        var secondLease
            = pool
                .Acquire(
                    MakeDir("ws-b"));

        var thirdLease
            = pool
                .Acquire(
                    MakeDir("ws-c"));

        var snapshot
            = pool
                .Snapshot();

        Assert.Equal(
            3,
            snapshot.SessionCount);

        Assert.Equal(
            0L,
            snapshot.Evictions);

        firstLease
            .Dispose();

        secondLease
            .Dispose();

        thirdLease
            .Dispose();
    }

    [Fact]
    public void Eviction_Skips_Pinned_Entry_Evicts_Next_Oldest()
    {
        using WorkspaceSessionPool pool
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
        var firstLease
            = pool
                .Acquire(
                    firstRoot);

        WorkspaceSession secondSession;

        // Capture B's session, then release the lease so B has LeaseCount=0
        using (var secondLease = pool.Acquire(secondRoot))
        {
            secondSession
                = secondLease
                    .Session;
        }

        // LRU is: B (head, unpinned) ← A (tail, pinned)
        // Acquire C → cap exceeded → walk from tail → A pinned, mark+rotate → B unpinned, evict
        pool
            .Acquire(
                thirdRoot)
            .Dispose();

        var snapshot
            = pool
                .Snapshot();

        // SessionCount: A (still pinned, marked), C (newly added). B was disposed.
        Assert.Equal(
            2,
            snapshot.SessionCount);

        Assert.Equal(
            1L,
            snapshot.Evictions);

        // firstSession (A) is alive — its lease is still held
        Assert.False(
            IsSessionDisposed(
                firstLease.Session));

        Assert.True(
            IsSessionDisposed(
                secondSession));

        firstLease
            .Dispose();
    }

    [Fact]
    public void Deferred_Dispose_Fires_When_Marked_Lease_Releases()
    {
        using WorkspaceSessionPool pool
            = new(
                maxSessions: 1);

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        var firstLease
            = pool
                .Acquire(
                    firstRoot);

        // Acquire B over cap=1 → A pinned → mark A, accept over-cap, insert B
        pool
            .Acquire(
                secondRoot)
            .Dispose();

        // A is still alive (pinned)
        Assert.False(
            IsSessionDisposed(
                firstLease.Session));

        Assert.Equal(
            0L,
            pool
                .Snapshot()
                .Evictions);

        // Release A's lease → deferred Dispose fires
        firstLease
            .Dispose();

        var snapshot
            = pool
                .Snapshot();

        Assert.Equal(
            1,
            snapshot.SessionCount);

        Assert.Equal(
            1L,
            snapshot.Evictions);
    }

    [Fact]
    public void ReAcquire_Clears_MarkedForEviction()
    {
        using WorkspaceSessionPool pool
            = new(
                maxSessions: 1);

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        var firstLease
            = pool
                .Acquire(
                    firstRoot);

        // Mark A by exceeding cap
        pool
            .Acquire(
                secondRoot)
            .Dispose();

        // Re-Acquire A — should un-mark
        var firstLeaseSecond
            = pool
                .Acquire(
                    firstRoot);

        // Release both A leases
        firstLease
            .Dispose();

        firstLeaseSecond
            .Dispose();

        // A should NOT be disposed — re-use cleared the mark
        Assert.False(
            IsSessionDisposed(
                firstLeaseSecond.Session));

        Assert.Equal(
            0L,
            pool
                .Snapshot()
                .Evictions);
    }

    private static bool IsSessionDisposed(
        WorkspaceSession session)
    {
        try
        {
            session
                .EnsureFresh();

            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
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

        firstSession
            .EnsureFresh();

        secondSession
            .EnsureFresh();

        Assert.NotNull(
            firstSession
                .LoadedAt);

        Assert.NotNull(
            secondSession
                .LoadedAt);

        workspaceSessionPool
            .InvalidateAll();

        Assert.Null(
            firstSession
                .LoadedAt);

        Assert.Null(
            secondSession
                .LoadedAt);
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
        Assert.Same(
            firstLease
                .Session,
            secondLease
                .Session);

        // First dispose: refcount 2 → 1; session stays alive
        firstLease
            .Dispose();

        // Session still alive — EnsureFresh does not throw
        var exception
            = Record.Exception(
                () =>
                    secondLease
                        .Session
                        .EnsureFresh());

        Assert.Null(
            exception);

        // Second dispose: refcount 1 → 0; session still alive (no eviction without cap)
        secondLease
            .Dispose();

        Assert.Equal(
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

        Assert.Equal(
            100,
            poolSnapshot
                .SessionCount);

        Assert.Equal(
            0L,
            poolSnapshot
                .Evictions);

        Assert.Equal(
            0,
            poolSnapshot
                .MaxSessions);
    }

    [Fact]
    public void Snapshot_MaxSessions_Reflects_Ctor_Arg()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new(
                maxSessions: 7);

        Assert.Equal(
            7,
            workspaceSessionPool
                .Snapshot()
                .MaxSessions);
    }

    [Fact]
    public void OnEvict_Callback_Fires_With_Correct_Payload()
    {
        var capturedEvents
            = new List<EvictionEvent>();

        using WorkspaceSessionPool pool
            = new(
                maxSessions: 1,
                onEvict: evictionEvent => capturedEvents.Add(evictionEvent));

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        using (var firstLease = pool.Acquire(firstRoot))
        {
            firstLease
                .Session
                .EnsureFresh();
        }

        pool
            .Acquire(
                secondRoot)
            .Dispose();

        Assert.Single(
            capturedEvents);

        var evictionEvent
            = capturedEvents[0];

        Assert.Equal(
            firstRoot,
            evictionEvent.WorkspaceRoot);

        Assert.Equal(
            "lru",
            evictionEvent.Reason);

        Assert.NotNull(
            evictionEvent.LoadedAt);
    }

    [Fact]
    public void OnEvict_Callback_Exception_Swallowed()
    {
        using WorkspaceSessionPool pool
            = new(
                maxSessions: 1,
                onEvict: _ => throw new InvalidOperationException("boom"));

        pool
            .Acquire(
                MakeDir("ws-a"))
            .Dispose();

        // Callback throws; pool stays consistent
        var exception
            = Record.Exception(
                () => pool
                    .Acquire(
                        MakeDir("ws-b"))
                    .Dispose());

        Assert.Null(
            exception);

        Assert.Equal(
            1L,
            pool
                .Snapshot()
                .Evictions);
    }

    [Fact]
    public void Targeted_Invalidate_Absent_Workspace_NoOp()
    {
        using WorkspaceSessionPool pool
            = new();

        var exception
            = Record.Exception(
                () => pool
                    .Invalidate(
                        "/nonexistent/workspace"));

        Assert.Null(
            exception);
    }

    [Fact]
    public void Targeted_Invalidate_Present_Workspace()
    {
        using WorkspaceSessionPool pool
            = new();

        var workspaceRoot
            = MakeDir(
                "ws-a");

        WorkspaceSession workspaceSession;

        using (var lease = pool.Acquire(workspaceRoot))
        {
            workspaceSession
                = lease
                    .Session;

            workspaceSession
                .EnsureFresh();
        }

        Assert.NotNull(
            workspaceSession
                .LoadedAt);

        pool
            .Invalidate(
                workspaceRoot);

        Assert.Null(
            workspaceSession
                .LoadedAt);
    }

    [Fact]
    public void SnapshotSessions_Reports_LeaseCount()
    {
        using WorkspaceSessionPool pool
            = new();

        var workspaceRoot
            = MakeDir(
                "ws-a");

        using (var firstLease = pool.Acquire(workspaceRoot))
        {
            var snapshot
                = pool
                    .SnapshotSessions()[0];

            Assert.Equal(
                1,
                snapshot.LeaseCount);
        }

        var afterReleaseSnapshot
            = pool
                .SnapshotSessions()[0];

        Assert.Equal(
            0,
            afterReleaseSnapshot.LeaseCount);
    }

    [Fact]
    public void SnapshotSessions_Reports_LoadedAt_And_TrackedFileCount()
    {
        using WorkspaceSessionPool pool
            = new();

        var workspaceRoot
            = MakeDir(
                "ws-a");

        using (var lease = pool.Acquire(workspaceRoot))
        {
            lease
                .Session
                .EnsureFresh();
        }

        var snapshot
            = pool
                .SnapshotSessions()[0];

        Assert.NotNull(
            snapshot.LoadedAt);

        Assert.Equal(
            0,
            snapshot.TrackedFileCount);
    }

    [Fact]
    public void SnapshotSessions_Reports_MarkedForEviction()
    {
        using WorkspaceSessionPool pool
            = new(
                maxSessions: 1);

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        using var firstLease
            = pool
                .Acquire(
                    firstRoot);

        pool
            .Acquire(
                secondRoot)
            .Dispose();

        var snapshots
            = pool
                .SnapshotSessions();

        var firstSnapshot
            = snapshots
                .Single(
                    s => s.WorkspaceRoot == firstRoot);

        Assert.True(
            firstSnapshot.MarkedForEviction);
    }

    [Fact]
    public void SnapshotSessions_Returns_Empty_When_Pool_Empty()
    {
        using WorkspaceSessionPool pool
            = new();

        var sessions
            = pool
                .SnapshotSessions();

        Assert.Empty(
            sessions);
    }

    [Fact]
    public void SnapshotSessions_Returns_Sessions_In_LRU_Order_Head_To_Tail()
    {
        using WorkspaceSessionPool pool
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

        pool
            .Acquire(
                firstRoot)
            .Dispose();

        pool
            .Acquire(
                secondRoot)
            .Dispose();

        pool
            .Acquire(
                thirdRoot)
            .Dispose();

        var snapshots
            = pool
                .SnapshotSessions();

        Assert.Equal(
            new[] { thirdRoot, secondRoot, firstRoot },
            snapshots
                .Select(s => s.WorkspaceRoot)
                .ToArray());

        pool
            .Acquire(
                firstRoot)
            .Dispose();

        var afterTouch
            = pool
                .SnapshotSessions();

        Assert.Equal(
            new[] { firstRoot, thirdRoot, secondRoot },
            afterTouch
                .Select(s => s.WorkspaceRoot)
                .ToArray());
    }

    [Fact]
    public void SessionIdle_Zero_Disables_Sweep()
    {
        using WorkspaceSessionPool pool
            = new(
                sessionIdle: TimeSpan.Zero);

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        pool
            .Acquire(
                firstRoot)
            .Dispose();

        Thread
            .Sleep(
                200);

        pool
            .Acquire(
                secondRoot)
            .Dispose();

        var snapshot
            = pool
                .Snapshot();

        Assert.Equal(
            2,
            snapshot.SessionCount);

        Assert.Equal(
            0L,
            snapshot.Evictions);
    }

    [Fact]
    public void SessionIdle_Evicts_Unpinned_Idle_Session()
    {
        using WorkspaceSessionPool pool
            = new(
                sessionIdle: TimeSpan.FromMilliseconds(100));

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        pool
            .Acquire(
                firstRoot)
            .Dispose();

        Thread
            .Sleep(
                300);

        pool
            .Acquire(
                secondRoot)
            .Dispose();

        var snapshot
            = pool
                .Snapshot();

        Assert.Equal(
            1,
            snapshot.SessionCount);

        Assert.Equal(
            1L,
            snapshot.Evictions);
    }

    [Fact]
    public void SessionIdle_Does_Not_Evict_Pinned_Idle_Session()
    {
        using WorkspaceSessionPool pool
            = new(
                sessionIdle: TimeSpan.FromMilliseconds(100));

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        using var firstLease
            = pool
                .Acquire(
                    firstRoot);

        Thread
            .Sleep(
                300);

        pool
            .Acquire(
                secondRoot)
            .Dispose();

        var snapshot
            = pool
                .Snapshot();

        Assert.Equal(
            2,
            snapshot.SessionCount);

        Assert.Equal(
            0L,
            snapshot.Evictions);
    }

    [Fact]
    public void SessionIdle_Updates_LastAcquiredAt_On_ReAcquire()
    {
        using WorkspaceSessionPool pool
            = new(
                sessionIdle: TimeSpan.FromMilliseconds(200));

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        pool
            .Acquire(
                firstRoot)
            .Dispose();

        Thread
            .Sleep(
                150);

        pool
            .Acquire(
                firstRoot)
            .Dispose();   // Re-touch resets LastAcquiredAt

        Thread
            .Sleep(
                150);

        pool
            .Acquire(
                secondRoot)
            .Dispose();

        // A's last touch was ~150ms ago, well under 200ms threshold → NOT evicted
        var snapshot
            = pool
                .Snapshot();

        Assert.Equal(
            2,
            snapshot.SessionCount);
    }

    [Fact]
    public void SnapshotSessions_Reports_LastAcquiredAt()
    {
        using WorkspaceSessionPool pool
            = new();

        var workspaceRoot
            = MakeDir(
                "ws-a");

        var before
            = DateTimeOffset
                .UtcNow;

        pool
            .Acquire(
                workspaceRoot)
            .Dispose();

        var snapshot
            = pool
                .SnapshotSessions()[0];

        Assert.True(
            snapshot.LastAcquiredAt >= before);

        Assert.True(
            snapshot.LastAcquiredAt <= DateTimeOffset.UtcNow);
    }

    [Fact]
    public void OnEvict_Fires_With_Idle_Reason_For_Idle_Eviction()
    {
        var capturedEvents
            = new List<EvictionEvent>();

        using WorkspaceSessionPool pool
            = new(
                sessionIdle: TimeSpan.FromMilliseconds(100),
                onEvict: evictionEvent => capturedEvents.Add(evictionEvent));

        pool
            .Acquire(
                MakeDir("ws-a"))
            .Dispose();

        Thread
            .Sleep(
                300);

        pool
            .Acquire(
                MakeDir("ws-b"))
            .Dispose();

        Assert.Single(
            capturedEvents);

        Assert.Equal(
            "idle",
            capturedEvents[0].Reason);
    }

    [Fact]
    public void Snapshot_Returns_Aggregate_Of_Loaded_Sessions()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var emptySnapshot
            = workspaceSessionPool
                .Snapshot();

        Assert.Equal(
            0,
            emptySnapshot
                .SessionCount);

        Assert.Equal(
            0,
            emptySnapshot
                .TotalTrackedFiles);

        Assert.Equal(
            0L,
            emptySnapshot
                .Evictions);

        Assert.Equal(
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

        firstSession
            .EnsureFresh();

        secondSession
            .EnsureFresh();

        var populatedSnapshot
            = workspaceSessionPool
                .Snapshot();

        Assert.Equal(
            2,
            populatedSnapshot
                .SessionCount);

        Assert.Equal(
            firstSession.TrackedFileCount + secondSession.TrackedFileCount,
            populatedSnapshot
                .TotalTrackedFiles);

        Assert.NotNull(
            populatedSnapshot
                .OldestLoadedAt);
    }
}
