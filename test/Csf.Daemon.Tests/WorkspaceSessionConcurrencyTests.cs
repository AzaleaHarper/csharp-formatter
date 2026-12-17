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
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-session-concurrency-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempDir);
    }

    public void Dispose()
    {
        GC
            .SuppressFinalize(
                this);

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
    public async Task Dispose_DuringInFlightSnapshot_Drains()
    {
        WorkspaceSession workspaceSession
            = new(
                _tempDir);

        using ManualResetEventSlim loadGate
            = new(
                initialState: false);

        using ManualResetEventSlim loadStarted
            = new(
                initialState: false);

        workspaceSession
            .OnBeforeLoadForTesting
            = () =>
                {
                    loadStarted
                        .Set();

                    loadGate
                        .Wait(
                            TimeSpan
                                .FromSeconds(
                                    5));
                };

        var snapshotTask
            = Task
                .Run(
                    () => workspaceSession
                        .Snapshot());

        Assert
            .True(
                loadStarted
                    .Wait(
                        TimeSpan
                            .FromSeconds(
                                2)),
                "LoadSession should have started");

        var task
            = Task
                .Run(
                    workspaceSession
                        .Dispose);

        Thread
            .Sleep(
                100);

        Assert
            .False(
                task
                    .IsCompleted,
                "Dispose must wait for the in-flight writer (LoadSession holds the write lock)");

        loadGate
            .Set();

        await snapshotTask
            .WaitAsync(
                TimeSpan
                    .FromSeconds(
                        2));

        await task
            .WaitAsync(
                TimeSpan
                    .FromSeconds(
                        2));

        Assert
            .Throws<ObjectDisposedException>(
                () => workspaceSession
                    .Snapshot());
    }

    [Fact]
    public async Task FswEvent_DuringLoad_QueuesBehindWriter()
    {
        using WorkspaceSession workspaceSession
            = new(
                _tempDir);

        using ManualResetEventSlim loadGate
            = new(
                initialState: false);

        using ManualResetEventSlim loadStarted
            = new(
                initialState: false);

        workspaceSession
            .OnBeforeLoadForTesting
            = () =>
                {
                    loadStarted
                        .Set();

                    loadGate
                        .Wait(
                            TimeSpan
                                .FromSeconds(
                                    5));
                };

        var snapshotTask
            = Task
                .Run(
                    () => workspaceSession
                        .Snapshot());

        Assert
            .True(
                loadStarted
                    .Wait(
                        TimeSpan
                            .FromSeconds(
                                2)),
                "LoadSession should have started");

        // FSW callback runs on a thread-pool thread; it will block on
        // EnterWriteLock until the snapshot's write lock is released. Use the
        // internal test hook to drive the FSW code path directly rather than
        // relying on inotify timing.
        var task
            = Task
                .Run(
                    workspaceSession
                        .InvokeWatcherCallbackForTesting);

        // Give the watcher task a chance to actually contend for the lock.
        Thread
            .Sleep(
                100);

        Assert
            .False(
                task
                    .IsCompleted,
                "FSW callback must wait for the in-flight LoadSession");

        loadGate
            .Set();

        await snapshotTask
            .WaitAsync(
                TimeSpan
                    .FromSeconds(
                        2));

        await task
            .WaitAsync(
                TimeSpan
                    .FromSeconds(
                        2));

        Assert
            .Equal(
                1,
                workspaceSession
                    .LoadCountForTesting);

        // Post-invalidate: the next Snapshot must reload.
        workspaceSession
            .OnBeforeLoadForTesting
            = null;

        workspaceSession
            .Snapshot();

        Assert
            .Equal(
                2,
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
            .Snapshot(); // warm

        using CancellationTokenSource cancellationTokenSource
            = new(
                TimeSpan
                    .FromSeconds(
                        2));

        var task
            = Task
                .Run(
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

        Parallel
            .For(
                0,
                200,
                _ =>
                    {
                        var workspaceSnapshot
                            = workspaceSession
                                .Snapshot();

                        // Stress + smoke: with immutable SessionState + local capture in
                        // CaptureLocked, torn reads are structurally impossible — but this
                        // also verifies invalidator churn never produces an observably
                        // inconsistent snapshot, and that no exception escapes Snapshot
                        // under heavy write-lock contention.
                        Assert
                            .NotEqual(
                                default,
                                workspaceSnapshot
                                    .LoadedAt);
                    });

        cancellationTokenSource
            .Cancel();

        await task;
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

        Assert
            .Throws<LockRecursionException>(
                () => workspaceSession
                    .Snapshot());
    }

    [Fact]
    public void Snapshot_OnFreshSession_TakesOnlyReadLock()
    {
        using WorkspaceSession workspaceSession
            = new(
                _tempDir);

        workspaceSession
            .Snapshot(); // warm the session once

        Parallel
            .For(
                0,
                50,
                _ => workspaceSession
                    .Snapshot());

        Assert
            .Equal(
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

        Parallel
            .For(
                0,
                50,
                _ => workspaceSession
                    .Snapshot());

        Assert
            .Equal(
                1,
                workspaceSession
                    .LoadCountForTesting);
    }
}
