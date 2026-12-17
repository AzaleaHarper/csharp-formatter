using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Pool-layer tests for the dynamic workspace lifecycle ops introduced for #202:
/// <see cref="WorkspaceSessionPool.AddEagerly"/> and
/// <see cref="WorkspaceSessionPool.Remove"/>.
/// </summary>
public class WorkspaceSessionPoolAddRemoveTests
    : IDisposable
{
    private readonly string _tempRoot;

    public WorkspaceSessionPoolAddRemoveTests()
    {
        _tempRoot
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-pool-add-remove-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempRoot);
    }

    [Fact]
    public void AddEagerly_OnAFolderThatDoesNotExist_ThrowsAndLeavesNoSession()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        Assert
            .ThrowsAny<ArgumentException>(
                () => workspaceSessionPool
                    .AddEagerly(
                        Path
                            .Combine(
                                _tempRoot,
                                "no-such-folder")));

        Assert
            .Equal(
                0,
                workspaceSessionPool
                    .Snapshot()
                    .SessionCount);

        Assert
            .Empty(
                workspaceSessionPool
                    .SnapshotSessions());
    }

    [Fact]
    public void AddEagerly_OnAlreadyLoadedWorkspace_ReusesExistingSession()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var workspaceRoot
            = MakeWorkspace(
                "ws-add-twice");

        var firstSnapshot
            = workspaceSessionPool
                .AddEagerly(
                    workspaceRoot);

        var secondSnapshot
            = workspaceSessionPool
                .AddEagerly(
                    workspaceRoot);

        Assert
            .Equal(
                firstSnapshot
                    .LoadedAt,
                secondSnapshot
                    .LoadedAt);

        Assert
            .Equal(
                1,
                workspaceSessionPool
                    .Snapshot()
                    .SessionCount);

        var workspaceSession
            = workspaceSessionPool
                .GetSessionForTesting(
                    workspaceRoot);

        Assert
            .Equal(
                1,
                workspaceSession!
                    .LoadCountForTesting);
    }

    [Fact]
    public void AddEagerly_OnFreshPool_LoadsAndRegisters()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var workspaceRoot
            = MakeWorkspace(
                "ws-add-fresh");

        var workspaceSnapshot
            = workspaceSessionPool
                .AddEagerly(
                    workspaceRoot);

        Assert
            .True(
                workspaceSnapshot.LoadedAt > DateTimeOffset.MinValue);

        Assert
            .Equal(
                1,
                workspaceSessionPool
                    .Snapshot()
                    .SessionCount);

        var workspaceSession
            = workspaceSessionPool
                .GetSessionForTesting(
                    workspaceRoot);

        Assert
            .NotNull(
                workspaceSession);

        Assert
            .Equal(
                1,
                workspaceSession
                    .LoadCountForTesting);
    }

    [Fact]
    public void AddEagerly_WithSessionAlreadyAcquiredButUnloaded_LoadsExistingEntry()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var workspaceRoot
            = MakeWorkspace(
                "ws-add-existing-unloaded");

        // Acquire + Release without calling Snapshot — creates the Entry, _state stays null.
        workspaceSessionPool
            .Acquire(
                workspaceRoot)
            .Dispose();

        var workspaceSession
            = workspaceSessionPool
                .GetSessionForTesting(
                    workspaceRoot);

        Assert
            .NotNull(
                workspaceSession);

        Assert
            .Equal(
                0,
                workspaceSession
                    .LoadCountForTesting);

        // AddEagerly on the existing entry triggers the load.
        var workspaceSnapshot
            = workspaceSessionPool
                .AddEagerly(
                    workspaceRoot);

        Assert
            .True(
                workspaceSnapshot.LoadedAt > DateTimeOffset.MinValue);

        Assert
            .Equal(
                1,
                workspaceSession
                    .LoadCountForTesting);

        Assert
            .Equal(
                1,
                workspaceSessionPool
                    .Snapshot()
                    .SessionCount);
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
                    _tempRoot,
                    recursive: true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    [Fact]
    public void Remove_OfMarkedSession_StaysIdempotent()
    {
        List<EvictionEvent> evictionEvents
            = new();

        using WorkspaceSessionPool workspaceSessionPool
            = new(
                onEvict: evictionEvents
                    .Add);

        var workspaceRoot
            = MakeWorkspace(
                "ws-idempotent");

        // Single-Dispose lease: bind without `using` so the explicit Dispose
        // below is the only release — `WorkspaceSessionLease` is single-shot.
        var workspaceSessionLease
            = workspaceSessionPool
                .Acquire(
                    workspaceRoot);

        var firstOutcome
            = workspaceSessionPool
                .Remove(
                    workspaceRoot);

        var secondOutcome
            = workspaceSessionPool
                .Remove(
                    workspaceRoot);

        Assert
            .True(
                firstOutcome
                    .Affected
                    && firstOutcome
                        .Deferred);

        Assert
            .True(
                secondOutcome
                    .Affected
                    && secondOutcome
                        .Deferred);

        // No double-event before the lease releases.
        Assert
            .Empty(
                evictionEvents);

        // Single event when the lease finally releases.
        workspaceSessionLease
            .Dispose();

        Assert
            .Single(
                evictionEvents);

        Assert
            .Equal(
                "manual",
                evictionEvents[0]
                    .Reason);
    }

    [Fact]
    public void Remove_OnAbsentWorkspace_ReturnsUnaffected()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var removeOutcome
            = workspaceSessionPool
                .Remove(
                    "/nonexistent");

        Assert
            .False(
                removeOutcome
                    .Affected);

        Assert
            .False(
                removeOutcome
                    .Deferred);

        Assert
            .Null(
                removeOutcome
                    .SessionInfo);

        Assert
            .Equal(
                0,
                workspaceSessionPool
                    .Snapshot()
                    .SessionCount);
    }

    [Fact]
    public void Remove_OnIdleSession_DisposesImmediately()
    {
        List<EvictionEvent> evictionEvents
            = new();

        using WorkspaceSessionPool workspaceSessionPool
            = new(
                onEvict: evictionEvents
                    .Add);

        var workspaceRoot
            = MakeWorkspace(
                "ws-idle");

        workspaceSessionPool
            .Acquire(
                workspaceRoot)
            .Dispose();

        var removeOutcome
            = workspaceSessionPool
                .Remove(
                    workspaceRoot);

        Assert
            .True(
                removeOutcome
                    .Affected);

        Assert
            .False(
                removeOutcome
                    .Deferred);

        Assert
            .NotNull(
                removeOutcome
                    .SessionInfo);

        Assert
            .Equal(
                workspaceRoot,
                removeOutcome
                    .SessionInfo
                    .WorkspaceRoot);

        Assert
            .Equal(
                0,
                workspaceSessionPool
                    .Snapshot()
                    .SessionCount);

        Assert
            .Single(
                evictionEvents);

        Assert
            .Equal(
                "manual",
                evictionEvents[0]
                    .Reason);
    }

    [Fact]
    public void Remove_OnLruMarkedSession_PromotesReasonToManual()
    {
        List<EvictionEvent> evictionEvents
            = new();

        using WorkspaceSessionPool workspaceSessionPool
            = new(
                maxSessions: 1,
                onEvict: evictionEvents
                    .Add);

        var firstRoot
            = MakeWorkspace(
                "ws-first");

        var secondRoot
            = MakeWorkspace(
                "ws-second");

        // Pin the first workspace; LRU eviction will mark it (not dispose because pinned).
        var workspaceSessionLease
            = workspaceSessionPool
                .Acquire(
                    firstRoot);

        // Acquiring the second workspace at cap=1 triggers EvictWhileOverCap, which
        // sees the tail (firstRoot) is pinned and marks it for eviction with
        // Reason = "lru".
        workspaceSessionPool
            .Acquire(
                secondRoot)
            .Dispose();

        // Sanity check: the first entry should now be marked-for-eviction with the "lru" reason.
        Assert
            .Empty(
                evictionEvents);

        // Now user explicitly Removes the LRU-marked entry. User intent should win:
        // the final EvictionEvent must carry Reason = "manual", not "lru".
        var removeOutcome
            = workspaceSessionPool
                .Remove(
                    firstRoot);

        Assert
            .True(
                removeOutcome
                    .Affected
                    && removeOutcome
                        .Deferred);

        // Release the lease — eviction completes with the promoted "manual" reason.
        workspaceSessionLease
            .Dispose();

        Assert
            .Single(
                evictionEvents);

        Assert
            .Equal(
                "manual",
                evictionEvents[0]
                    .Reason);
    }

    [Fact]
    public void Remove_OnPinnedSession_MarksForEvictionDeferred()
    {
        List<EvictionEvent> evictionEvents
            = new();

        using WorkspaceSessionPool workspaceSessionPool
            = new(
                onEvict: evictionEvents
                    .Add);

        var workspaceRoot
            = MakeWorkspace(
                "ws-pinned");

        // Single-Dispose lease: bind without `using` so the explicit Dispose
        // below is the only release — `WorkspaceSessionLease` is single-shot.
        var workspaceSessionLease
            = workspaceSessionPool
                .Acquire(
                    workspaceRoot);

        var removeOutcome
            = workspaceSessionPool
                .Remove(
                    workspaceRoot);

        Assert
            .True(
                removeOutcome
                    .Affected);

        Assert
            .True(
                removeOutcome
                    .Deferred);

        Assert
            .NotNull(
                removeOutcome
                    .SessionInfo);

        Assert
            .True(
                removeOutcome
                    .SessionInfo
                    .MarkedForEviction);

        // Still in pool while leased.
        Assert
            .Equal(
                1,
                workspaceSessionPool
                    .Snapshot()
                    .SessionCount);

        Assert
            .Empty(
                evictionEvents);

        // Release the lease — eviction completes.
        workspaceSessionLease
            .Dispose();

        Assert
            .Equal(
                0,
                workspaceSessionPool
                    .Snapshot()
                    .SessionCount);

        Assert
            .Single(
                evictionEvents);

        Assert
            .Equal(
                "manual",
                evictionEvents[0]
                    .Reason);
    }

    private string MakeWorkspace(
        string name)
    {
        var workspaceRoot
            = Path
                .Combine(
                    _tempRoot,
                    name);

        Directory
            .CreateDirectory(
                workspaceRoot);

        // Drop an empty .sln so AddEagerly's downstream WalkUp/load doesn't
        // file-only-mode itself out — and so LoadCountForTesting actually fires.
        File
            .WriteAllText(
                Path
                    .Combine(
                        workspaceRoot,
                        "All.sln"),
                string.Empty);

        return workspaceRoot;
    }
}
