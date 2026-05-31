// test/Csf.Daemon.Tests/WorkspaceSessionConcurrencyTests.cs
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Concurrency invariants for <see cref="WorkspaceSession"/>'s
/// reader/writer lock (Phase 4, issue #155). Each test asserts a single
/// property of the snapshot-then-release model.
/// </summary>
public class WorkspaceSessionConcurrencyTests
    : IDisposable
{
    private readonly string _tempDir;

    public WorkspaceSessionConcurrencyTests()
    {
        _tempDir
            = Path.Combine(
                Path.GetTempPath(),
                $"csf-session-concurrency-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempDir);
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);

        try
        {
            Directory
                .Delete(
                    _tempDir,
                    recursive: true);
        }
        catch
        {
            // Best-effort cleanup; per-test tempdir leaks are tolerable.
        }
    }

    [Fact]
    public void Snapshot_OnFreshSession_TakesOnlyReadLock()
    {
        using WorkspaceSession workspaceSession
            = new(
                _tempDir);

        workspaceSession
            .Snapshot();  // warm the session once

        Parallel.For(
            0,
            50,
            _ => workspaceSession
                .Snapshot());

        Assert.Equal(
            1,
            workspaceSession
                .LoadCountForTesting);
    }

    [Fact]
    public void Snapshot_OnNullState_LoadsExactlyOnce()
    {
        using WorkspaceSession workspaceSession
            = new(
                _tempDir);

        Parallel.For(
            0,
            50,
            _ => workspaceSession
                .Snapshot());

        Assert.Equal(
            1,
            workspaceSession
                .LoadCountForTesting);
    }

    [Fact]
    public async Task Invalidate_DuringConcurrentSnapshots_DoesNotTear()
    {
        using WorkspaceSession workspaceSession
            = new(
                _tempDir);

        workspaceSession
            .Snapshot();  // warm

        using var cancellationTokenSource
            = new CancellationTokenSource(
                TimeSpan.FromSeconds(2));

        var invalidatorTask
            = Task.Run(
                () =>
                {
                    while (!cancellationTokenSource
                        .Token
                        .IsCancellationRequested)
                    {
                        workspaceSession
                            .Invalidate();

                        Thread
                            .Sleep(
                                10);
                    }
                });

        Parallel.For(
            0,
            200,
            _ =>
            {
                var snapshot
                    = workspaceSession
                        .Snapshot();

                // Coherence: a captured snapshot's
                // (LoadedAt, WorkspaceFingerprint, WorkspaceModel) must come from
                // the same SessionState. The proxy here is that LoadedAt is never
                // default and the model+fingerprint nullness state is consistent
                // (both null in file-only mode, or both populated in workspace mode —
                // an in-flight torn read would mix the two).
                Assert.NotEqual(
                    default,
                    snapshot
                        .LoadedAt);

                if (snapshot.WorkspaceModel is null)
                {
                    Assert.Null(
                        snapshot
                            .WorkspaceFingerprint);
                }
            });

        cancellationTokenSource
            .Cancel();

        await invalidatorTask;
    }

    [Fact]
    public async Task FswEvent_DuringLoad_QueuesBehindWriter()
    {
        using WorkspaceSession workspaceSession
            = new(
                _tempDir);

        using var loadGate
            = new ManualResetEventSlim(
                initialState: false);

        using var loadStarted
            = new ManualResetEventSlim(
                initialState: false);

        workspaceSession
            .OnBeforeLoadForTesting
            = () =>
            {
                loadStarted
                    .Set();

                loadGate
                    .Wait(
                        TimeSpan.FromSeconds(5));
            };

        var snapshotTask
            = Task.Run(
                () => workspaceSession
                    .Snapshot());

        Assert.True(
            loadStarted
                .Wait(
                    TimeSpan.FromSeconds(2)),
            "LoadSession should have started");

        // FSW callback runs on a thread-pool thread; it will block on
        // EnterWriteLock until the snapshot's write lock is released. Use the
        // internal test hook to drive the FSW code path directly rather than
        // relying on inotify timing.
        var watcherTask
            = Task.Run(
                workspaceSession
                    .InvokeWatcherCallbackForTesting);

        // Give the watcher task a chance to actually contend for the lock.
        Thread
            .Sleep(
                100);

        Assert.False(
            watcherTask
                .IsCompleted,
            "FSW callback must wait for the in-flight LoadSession");

        loadGate
            .Set();

        await snapshotTask
            .WaitAsync(
                TimeSpan.FromSeconds(2));

        await watcherTask
            .WaitAsync(
                TimeSpan.FromSeconds(2));

        Assert.Equal(
            1,
            workspaceSession
                .LoadCountForTesting);

        // Post-invalidate: the next Snapshot must reload.
        workspaceSession
            .OnBeforeLoadForTesting
            = null;

        workspaceSession
            .Snapshot();

        Assert.Equal(
            2,
            workspaceSession
                .LoadCountForTesting);
    }

    [Fact]
    public async Task Dispose_DuringInFlightSnapshot_Drains()
    {
        WorkspaceSession workspaceSession
            = new(
                _tempDir);

        using var loadGate
            = new ManualResetEventSlim(
                initialState: false);

        using var loadStarted
            = new ManualResetEventSlim(
                initialState: false);

        workspaceSession
            .OnBeforeLoadForTesting
            = () =>
            {
                loadStarted
                    .Set();

                loadGate
                    .Wait(
                        TimeSpan.FromSeconds(5));
            };

        var snapshotTask
            = Task.Run(
                () => workspaceSession
                    .Snapshot());

        Assert.True(
            loadStarted
                .Wait(
                    TimeSpan.FromSeconds(2)),
            "LoadSession should have started");

        var disposeTask
            = Task.Run(
                workspaceSession
                    .Dispose);

        Thread
            .Sleep(
                100);

        Assert.False(
            disposeTask
                .IsCompleted,
            "Dispose must wait for the in-flight reader");

        loadGate
            .Set();

        await snapshotTask
            .WaitAsync(
                TimeSpan.FromSeconds(2));

        await disposeTask
            .WaitAsync(
                TimeSpan.FromSeconds(2));

        Assert.Throws<ObjectDisposedException>(
            () => workspaceSession
                .Snapshot());
    }

    [Fact]
    public void Snapshot_NoRecursion_OnDoubleEnter()
    {
        using WorkspaceSession workspaceSession
            = new(
                _tempDir);

        workspaceSession
            .OnAfterReadLockEnteredForTesting
            = () =>
            {
                // Nested Snapshot() on the same thread tries to re-enter the read
                // lock — NoRecursion policy throws LockRecursionException.
                workspaceSession
                    .Snapshot();
            };

        Assert.Throws<LockRecursionException>(
            () => workspaceSession
                .Snapshot());
    }
}
