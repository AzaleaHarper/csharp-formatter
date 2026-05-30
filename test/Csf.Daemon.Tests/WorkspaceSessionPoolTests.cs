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
    public void GetOrAdd_Returns_Same_Session_For_Same_Root()
    {
        using WorkspaceSessionPool pool
            = new();

        var workspaceRoot
            = MakeDir(
                "workspace");

        var sessionA
            = pool
                .GetOrAdd(
                    workspaceRoot);

        var sessionB
            = pool
                .GetOrAdd(
                    workspaceRoot);

        Assert.Same(
            sessionA,
            sessionB);
    }

    [Fact]
    public void GetOrAdd_Returns_Different_Sessions_For_Different_Roots()
    {
        using WorkspaceSessionPool pool
            = new();

        var firstRoot
            = MakeDir(
                "workspace-a");

        var secondRoot
            = MakeDir(
                "workspace-b");

        var firstSession
            = pool
                .GetOrAdd(
                    firstRoot);

        var secondSession
            = pool
                .GetOrAdd(
                    secondRoot);

        Assert.NotSame(
            firstSession,
            secondSession);
    }

    [Fact]
    public void Concurrent_GetOrAdd_Does_Not_Create_Duplicate_Sessions()
    {
        using WorkspaceSessionPool pool
            = new();

        var workspaceRoot
            = MakeDir(
                "workspace");

        var sessions
            = new WorkspaceSession[1000];

        Parallel.For(
            0,
            1000,
            i => sessions[i] = pool.GetOrAdd(workspaceRoot));

        // Every parallel GetOrAdd must return the same instance, despite the race.
        // The Lazy<> guard inside the pool prevents duplicate WorkspaceSession
        // construction (and the associated FileSystemWatcher leak).
        Assert.All(
            sessions,
            session =>
                Assert.Same(
                    sessions[0],
                    session));

        Assert.Equal(
            1,
            pool
                .Snapshot()
                .SessionCount);
    }

    [Fact]
    public void InvalidateAll_Calls_Invalidate_On_Every_Session()
    {
        using WorkspaceSessionPool pool
            = new();

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        var firstSession
            = pool
                .GetOrAdd(
                    firstRoot);

        var secondSession
            = pool
                .GetOrAdd(
                    secondRoot);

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

        pool
            .InvalidateAll();

        Assert.Null(
            firstSession
                .LoadedAt);

        Assert.Null(
            secondSession
                .LoadedAt);
    }

    [Fact]
    public void Snapshot_Returns_Aggregate_Of_Loaded_Sessions()
    {
        using WorkspaceSessionPool pool
            = new();

        var emptySnapshot
            = pool
                .Snapshot();

        Assert.Equal(
            0,
            emptySnapshot
                .SessionCount);

        Assert.Equal(
            0,
            emptySnapshot
                .TotalTrackedFiles);

        var firstRoot
            = MakeDir(
                "ws-a");

        var secondRoot
            = MakeDir(
                "ws-b");

        var firstSession
            = pool
                .GetOrAdd(
                    firstRoot);

        var secondSession
            = pool
                .GetOrAdd(
                    secondRoot);

        firstSession
            .EnsureFresh();

        secondSession
            .EnsureFresh();

        var populatedSnapshot
            = pool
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

    [Fact]
    public void Dispose_Disposes_Every_Session()
    {
        WorkspaceSessionPool pool
            = new();

        var firstRoot
            = MakeDir(
                "ws-a");

        var firstSession
            = pool
                .GetOrAdd(
                    firstRoot);

        firstSession
            .EnsureFresh();

        pool
            .Dispose();

        // After pool dispose, calling EnsureFresh on a session that was in the pool
        // must throw ObjectDisposedException — the session was disposed by the pool.
        Assert.Throws<ObjectDisposedException>(
            () => firstSession
                .EnsureFresh());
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
}
