using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// End-to-end protocol tests for the pool-backed admin ops: <c>op:add-workspace</c>,
/// <c>op:remove-workspace</c>, <c>op:list-sessions</c>, <c>op:reload</c> and the pool
/// fields of <c>op:ping</c>, driving <see cref="DaemonServer"/> via a real Unix-domain
/// socket connection from <see cref="DaemonClient"/>. The server is composed as
/// Program.cs composes it, so the tests observe production wiring.
/// </summary>
public class DaemonAddRemoveOpsTests
    : IAsyncDisposable
{
    private readonly CancellationTokenSource _cancellationTokenSource
        = new();

    private DaemonServer? _daemonServer;

    private Task? _serverTask;

    private readonly string _socketPath;

    private readonly string _tempRoot;

    private WorkspaceSessionPool? _workspaceSessionPool;

    public DaemonAddRemoveOpsTests()
    {
        _tempRoot
            = Path.Combine(
                Path.GetTempPath(),
                $"csf-add-remove-e2e-{Guid.NewGuid():N}");

        Directory.CreateDirectory(
            _tempRoot);

        _socketPath
            = Path.Combine(
                _tempRoot,
                "daemon.sock");
    }

    [Theory]
    [InlineData(DaemonOp.Ping)]
    [InlineData(DaemonOp.ListSessions)]
    public async Task A_Ping_Or_A_Listing_During_A_Load_Answers_At_Once(
        string op)
    {
        // Every run pings first. A ping that waited for another workspace's load held the
        // pool's lock while it waited, so every client stood behind that load and, past
        // the response timeout, was told the daemon did not answer.
        await StartPoolBackedServerAsync();

        var workspaceRoot
            = MakeWorkspace(
                "ws-loading");

        using ManualResetEventSlim loadStarted
            = new(
                initialState: false);

        var release
            = BlockLoads(
                workspaceRoot,
                TimeSpan.FromSeconds(
                    10),
                loadStarted);

        var add
            = DaemonClient.FromExplicitPath(
                _socketPath,
                responseTimeout: TimeSpan.FromSeconds(
                    30))
                .SendAsync(
                    new DaemonRequest(
                        Op: DaemonOp.AddWorkspace,
                        Workspace: workspaceRoot));

        Assert.True(
            loadStarted
                .Wait(
                    TimeSpan.FromSeconds(
                        10)),
            "the load should have started");

        var contact
            = await DaemonClient.FromExplicitPath(
                _socketPath,
                responseTimeout: TimeSpan.FromSeconds(
                    2))
                .ContactAsync(
                    DaemonRequest.Control(
                        op));

        release.Set();

        Assert.False(
            contact.TimedOut,
            contact
                .Response
                .Error);

        Assert.Equal(
            DaemonStatus.Ok,
            contact
                .Response
                .Status);

        Assert.Equal(
            DaemonStatus.Ok,
            (await add).Status);
    }

    [Fact]
    public async Task A_Request_Whose_Work_Blocks_Leaves_The_Daemon_Answering_Others()
    {
        // The accept loop hands each connection on before reading it: a request read in
        // one go, whose work then runs without yielding, cannot stop the next connection
        // from being taken.
        using ManualResetEventSlim release
            = new(
                initialState: false);

        using ManualResetEventSlim working
            = new(
                initialState: false);

        _daemonServer
            = new DaemonServer(
                globalSocketPath: _socketPath,
                sessionAddEager: workspaceRoot =>
                {
                    working.Set();

                    release
                        .Wait(
                            TimeSpan.FromSeconds(
                                10));

                    return new WorkspaceSessionInfo(
                        LastAcquiredAt: null,
                        LeaseCount: 0,
                        LoadedAt: null,
                        MarkedForEviction: false,
                        TrackedFileCount: 0,
                        WorkspaceRoot: workspaceRoot);
                });

        _serverTask
            = _daemonServer
                .RunAsync(
                    _cancellationTokenSource.Token);

        await WaitForSocketAsync();

        var adds
            = Enumerable.Range(
                0,
                4)
                .Select(
                    _ => DaemonClient.FromExplicitPath(
                        _socketPath,
                        responseTimeout: TimeSpan.FromSeconds(
                            30))
                        .SendAsync(
                            new DaemonRequest(
                                Op: DaemonOp.AddWorkspace,
                                Workspace: _tempRoot)))
                .ToList();

        Assert.True(
            working
                .Wait(
                    TimeSpan.FromSeconds(
                        10)),
            "an add should have started");

        var contact
            = await DaemonClient.FromExplicitPath(
                _socketPath,
                responseTimeout: TimeSpan.FromSeconds(
                    2))
                .ContactAsync(
                    DaemonRequest.Control(
                        DaemonOp.Ping));

        release.Set();

        await Task.WhenAll(
            adds);

        Assert.False(
            contact.TimedOut,
            contact
                .Response
                .Error);
    }

    [Fact]
    public async Task AddWorkspaceOp_MissingWorkspaceField_ReturnsErrored()
    {
        var daemonClient
            = await StartPoolBackedServerAsync();

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Op: DaemonOp.AddWorkspace,
                        Workspace: null));

        Assert.Equal(
            DaemonStatus.Errored,
            daemonResponse.Status);

        Assert.Contains(
            "missing workspace",
            daemonResponse.Error ?? "");
    }

    [Fact]
    public async Task AddWorkspaceOp_OnNewRoot_ReturnsOkWithSessionInfo()
    {
        var daemonClient
            = await StartPoolBackedServerAsync();

        var workspaceRoot
            = MakeWorkspace(
                "ws-add-e2e");

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Op: DaemonOp.AddWorkspace,
                        Workspace: workspaceRoot));

        Assert.Equal(
            DaemonStatus.Ok,
            daemonResponse.Status);

        Assert.NotNull(
            daemonResponse.Sessions);

        Assert.Single(
            daemonResponse.Sessions);

        var workspaceSessionInfo
            = daemonResponse.Sessions[0];

        Assert.Equal(
            Path.GetFullPath(
                workspaceRoot),
            workspaceSessionInfo.WorkspaceRoot);

        Assert.NotNull(
            workspaceSessionInfo.LoadedAt);
    }

    [Fact]
    public async Task AddWorkspaceOp_OnSingleWorkspaceServer_ReturnsErrored()
    {
        // The single-workspace server has no add-workspace handler (no sessionAddEager delegate).
        _daemonServer
            = new DaemonServer(
                socketPath: _socketPath,
                workspaceRoot: _tempRoot);

        _serverTask
            = _daemonServer
                .RunAsync(
                    _cancellationTokenSource.Token);

        await WaitForSocketAsync();

        var daemonClient
            = DaemonClient.FromExplicitPath(
                _socketPath);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Op: DaemonOp.AddWorkspace,
                        Workspace: "/some/path"));

        Assert.Equal(
            DaemonStatus.Errored,
            daemonResponse.Status);

        Assert.Contains(
            "not supported",
            daemonResponse.Error ?? "");
    }

    [Fact]
    public async Task AddWorkspaceOp_Whose_Load_Outlasts_The_Response_Timeout_Still_Answers()
    {
        // A large workspace takes longer to load than a client waits for a first answer
        // (vctp: 10.6 s against 10 s). The daemon says it has started at once, and the
        // client then waits for the load as it waits for a run.
        await StartPoolBackedServerAsync();

        var workspaceRoot
            = MakeWorkspace(
                "ws-slow-load");

        BlockLoads(
            workspaceRoot,
            TimeSpan.FromMilliseconds(
                1500),
            loadStarted: null);

        var daemonResponse
            = await DaemonClient.FromExplicitPath(
                _socketPath,
                responseTimeout: TimeSpan.FromMilliseconds(
                    400))
                .SendAsync(
                    new DaemonRequest(
                        Op: DaemonOp.AddWorkspace,
                        Workspace: workspaceRoot));

        Assert.Equal(
            DaemonStatus.Ok,
            daemonResponse.Status);

        Assert.NotNull(
            Assert.Single(
                daemonResponse.Sessions!)
                .LoadedAt);
    }

    // Makes the pool's session for the root and holds each of its loads inside the load,
    // write lock taken, until the returned event is set or the hold runs out.
    private ManualResetEventSlim BlockLoads(
        string workspaceRoot,
        TimeSpan hold,
        ManualResetEventSlim? loadStarted)
    {
        ManualResetEventSlim release
            = new(
                initialState: false);

        _workspaceSessionPool!
            .Acquire(
                workspaceRoot)
            .Dispose();

        _workspaceSessionPool
            .GetSessionForTesting(
                workspaceRoot)!
            .OnBeforeLoadForTesting
            = () =>
            {
                loadStarted?.Set();

                release
                    .Wait(
                        hold);
            };

        return release;
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(
            this);

        await _cancellationTokenSource.CancelAsync();

        if (_serverTask is not null)
        {
            try
            {
                await _serverTask
                    .WaitAsync(
                        TimeSpan.FromSeconds(
                            5));
            }
            catch
            {
                // OCE on cancellation, TimeoutException on a stuck server —
                // teardown is best-effort either way.
            }
        }

        _daemonServer?.Dispose();

        _workspaceSessionPool?.Dispose();

        try
        {
            Directory.Delete(
                _tempRoot,
                recursive: true);
        }
        catch
        {
            // Best-effort.
        }
    }

    [Fact]
    public async Task ListSessions_Empty_Pool_Returns_Empty_Array()
    {
        var daemonClient
            = await StartPoolBackedServerAsync();

        var daemonResponse
            = await SendListSessionsAsync(
                daemonClient);

        Assert.NotNull(
            daemonResponse.Sessions);

        Assert.Empty(
            daemonResponse.Sessions);
    }

    [Fact]
    public async Task ListSessions_Returns_All_Warm_Sessions()
    {
        var firstRoot
            = MakeWorkspace(
                "ws-a");

        var secondRoot
            = MakeWorkspace(
                "ws-b");

        var daemonClient
            = await StartPoolBackedServerAsync(
                preWarmedWorkspaces: [
                    firstRoot,
                    secondRoot,
                ]);

        var daemonResponse
            = await SendListSessionsAsync(
                daemonClient);

        Assert.NotNull(
            daemonResponse.Sessions);

        Assert.Equal(
            2,
            daemonResponse
                .Sessions
                .Length);

        // Pool returns LRU head→tail (most-recently-acquired first), so the
        // second workspace warmed comes back first.
        Assert.Equal(
            secondRoot,
            daemonResponse
                .Sessions[0]
                .WorkspaceRoot);

        Assert.Equal(
            firstRoot,
            daemonResponse
                .Sessions[1]
                .WorkspaceRoot);
    }

    private static async Task<DaemonResponse> SendListSessionsAsync(
        DaemonClient client)
        => await client
            .SendAsync(
                DaemonRequest.Control(
                    DaemonOp.ListSessions));

    [Fact]
    public async Task Op_Ping_Returns_Aggregate_Across_Pool()
    {
        var workspaceA
            = MakeWorkspace(
                "wsA");

        var workspaceB
            = MakeWorkspace(
                "wsB");

        var daemonClient
            = await StartPoolBackedServerAsync(
                preWarmedWorkspaces: [
                    workspaceA,
                    workspaceB,
                ]);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    DaemonRequest.Control(
                        DaemonOp.Ping));

        Assert.Equal(
            DaemonStatus.Ok,
            daemonResponse.Status);

        // Neither temp workspace has an .editorconfig or a .csproj, so the sum is 0: the
        // point is that the pool aggregate is reported, whatever its value.
        Assert.NotNull(
            daemonResponse.Files);
    }

    [Fact]
    public async Task Op_Reload_Invalidates_All_Sessions()
    {
        var workspaceA
            = MakeWorkspace(
                "wsA");

        var daemonClient
            = await StartPoolBackedServerAsync();

        // Load the session so it has state to drop.
        _workspaceSessionPool!
            .AddEagerly(
                workspaceA);

        Assert.NotNull(
            _workspaceSessionPool
                .GetSessionForTesting(
                    workspaceA)
                ?.LastLoadedAtOrNull);

        var daemonResponse
            = await SendReloadAsync(
                daemonClient,
                workspaceHint: null);

        Assert.Equal(
            DaemonStatus.Ok,
            daemonResponse.Status);

        // The session stays in the pool, with its loaded state dropped until its next use.
        Assert.Equal(
            1,
            _workspaceSessionPool
                .Snapshot()
                .SessionCount);

        Assert.Null(
            _workspaceSessionPool
                .GetSessionForTesting(
                    workspaceA)
                ?.LastLoadedAtOrNull);
    }

    [Fact]
    public async Task Ping_Reports_Evictions_And_MaxSessions()
    {
        var daemonClient
            = await StartPoolBackedServerAsync(
                maxSessions: 2);

        var initialPing
            = await daemonClient
                .SendAsync(
                    DaemonRequest.Control(
                        DaemonOp.Ping));

        Assert.Equal(
            0L,
            initialPing.Evictions);

        Assert.Equal(
            2,
            initialPing.MaxSessions);

        // Warm three distinct workspaces — with maxSessions=2 the third evicts the
        // oldest, bumping lifetime Evictions to 1.
        foreach (var name in new[]
            {
                "ws-a",
                "ws-b",
                "ws-c",
            })
        {
            _workspaceSessionPool!
                .Acquire(
                    MakeWorkspace(
                        name))
                .Dispose();
        }

        var afterEvictionPing
            = await daemonClient
                .SendAsync(
                    DaemonRequest.Control(
                        DaemonOp.Ping));

        Assert.Equal(
            1L,
            afterEvictionPing.Evictions);

        Assert.Equal(
            2,
            afterEvictionPing.MaxSessions);
    }

    [Fact]
    public async Task Pre_Warm_Sessions_Loaded_On_Startup()
    {
        var workspaceA
            = MakeWorkspace(
                "wsA");

        var workspaceB
            = MakeWorkspace(
                "wsB");

        await StartPoolBackedServerAsync(
            preWarmedWorkspaces: [
                workspaceA,
                workspaceB,
            ]);

        // Before any request, both sessions already exist.
        Assert.Equal(
            2,
            _workspaceSessionPool!
                .Snapshot()
                .SessionCount);
    }

    [Fact]
    public async Task RemoveWorkspaceOp_MissingWorkspaceField_ReturnsErrored()
    {
        var daemonClient
            = await StartPoolBackedServerAsync();

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Op: DaemonOp.RemoveWorkspace,
                        Workspace: null));

        Assert.Equal(
            DaemonStatus.Errored,
            daemonResponse.Status);

        Assert.Contains(
            "missing workspace",
            daemonResponse.Error ?? "");
    }

    [Fact]
    public async Task RemoveWorkspaceOp_OnAbsentWorkspace_ReturnsErroredNamingTheWorkspace()
    {
        var daemonClient
            = await StartPoolBackedServerAsync();

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Op: DaemonOp.RemoveWorkspace,
                        Workspace: "/nonexistent"));

        Assert.Equal(
            DaemonStatus.Errored,
            daemonResponse.Status);

        Assert.Equal(
            "no warm session for workspace /nonexistent",
            daemonResponse.Error);
    }

    [Fact]
    public async Task RemoveWorkspaceOp_OnIdleWorkspace_RemovesImmediately()
    {
        var daemonClient
            = await StartPoolBackedServerAsync();

        var workspaceRoot
            = MakeWorkspace(
                "ws-remove-e2e");

        await daemonClient
            .SendAsync(
                new DaemonRequest(
                    Op: DaemonOp.AddWorkspace,
                    Workspace: workspaceRoot));

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Op: DaemonOp.RemoveWorkspace,
                        Workspace: workspaceRoot));

        Assert.Equal(
            DaemonStatus.Ok,
            daemonResponse.Status);

        Assert.False(
            daemonResponse.Deferred);

        Assert.NotNull(
            daemonResponse.Sessions);

        Assert.Single(
            daemonResponse.Sessions);

        Assert.Equal(
            Path.GetFullPath(
                workspaceRoot),
            daemonResponse
                .Sessions[0]
                .WorkspaceRoot);
    }

    [Fact]
    public async Task Targeted_OpReload_Absent_Workspace_Returns_Ok_NoOp()
    {
        var daemonClient
            = await StartPoolBackedServerAsync();

        var daemonResponse
            = await SendReloadAsync(
                daemonClient,
                workspaceHint: "/nonexistent/workspace");

        Assert.Equal(
            DaemonStatus.Ok,
            daemonResponse.Status);
    }

    [Fact]
    public async Task Targeted_OpReload_Invalidates_Only_Specified_Workspace()
    {
        var workspaceA
            = MakeWorkspace(
                "ws-a");

        var workspaceB
            = MakeWorkspace(
                "ws-b");

        var daemonClient
            = await StartPoolBackedServerAsync();

        var pool
            = _workspaceSessionPool!;

        // Load both sessions so each has a non-null LoadedAt.
        pool
            .AddEagerly(
                workspaceA);

        pool
            .AddEagerly(
                workspaceB);

        var loadedAtBBefore
            = pool
                .GetSessionForTesting(
                    workspaceB)
                ?.LastLoadedAtOrNull;

        Assert.NotNull(
            pool
                .GetSessionForTesting(
                    workspaceA)
                ?.LastLoadedAtOrNull);

        Assert.NotNull(
            loadedAtBBefore);

        // Targeted reload of workspaceA only.
        var daemonResponse
            = await SendReloadAsync(
                daemonClient,
                workspaceHint: workspaceA);

        Assert.Equal(
            DaemonStatus.Ok,
            daemonResponse.Status);

        // workspaceA was invalidated → LastLoadedAtOrNull drops to null until its next use.
        Assert.Null(
            pool
                .GetSessionForTesting(
                    workspaceA)
                ?.LastLoadedAtOrNull);

        // workspaceB was untouched → LastLoadedAtOrNull preserved exactly.
        Assert.Equal(
            loadedAtBBefore,
            pool
                .GetSessionForTesting(
                    workspaceB)
                ?.LastLoadedAtOrNull);
    }

    private string MakeWorkspace(
        string name)
    {
        var workspaceRoot
            = Path.Combine(
                _tempRoot,
                name);

        Directory.CreateDirectory(
            workspaceRoot);

        File.WriteAllText(
            Path.Combine(
                workspaceRoot,
                "All.sln"),
            string.Empty);

        return workspaceRoot;
    }

    private async Task<DaemonClient> StartPoolBackedServerAsync(
        int maxSessions = 0,
        IReadOnlyList<string>? preWarmedWorkspaces = null)
    {
        _workspaceSessionPool
            = new WorkspaceSessionPool(
                maxSessions: maxSessions,
                onEvict: null);

        var workspaceSessionPool
            = _workspaceSessionPool;

        foreach (var root in preWarmedWorkspaces ?? Array.Empty<string>())
        {
            workspaceSessionPool
                .Acquire(
                    root)
                .Dispose();
        }

        _daemonServer
            = new DaemonServer(
                globalSocketPath: _socketPath,
                sessionAddEager: workspaceRoot =>
                {
                    var workspaceSnapshot
                        = workspaceSessionPool
                            .AddEagerly(
                                workspaceRoot);

                    return new WorkspaceSessionInfo(
                        LastAcquiredAt: null,
                        LeaseCount: 0,
                        LoadedAt: workspaceSnapshot
                            .LoadedAt
                            .ToString(
                                "o"),
                        MarkedForEviction: false,
                        TrackedFileCount: workspaceSnapshot.TrackedFileCount,
                        WorkspaceRoot: Path.GetFullPath(
                            workspaceRoot));
                },
                sessionInfo: () => workspaceSessionPool.Snapshot(),
                sessionInvalidate: workspaceSessionPool.InvalidateAll,
                sessionInvalidateOne: workspaceSessionPool.Invalidate,
                sessionList: () => workspaceSessionPool
                    .SnapshotSessions()
                    .Select(
                        SnapshotToInfo)
                    .ToList(),
                sessionRemove: workspaceSessionPool.Remove);

        _serverTask
            = _daemonServer
                .RunAsync(
                    _cancellationTokenSource.Token);

        await WaitForSocketAsync();

        return DaemonClient.FromExplicitPath(
            _socketPath);
    }

    private static WorkspaceSessionInfo SnapshotToInfo(
        WorkspaceSessionSnapshot workspaceSessionSnapshot)
        => new(
            LastAcquiredAt: workspaceSessionSnapshot
                .LastAcquiredAt
                .ToString(
                    "o"),
            LeaseCount: workspaceSessionSnapshot.LeaseCount,
            LoadedAt: workspaceSessionSnapshot.LoadedAt,
            MarkedForEviction: workspaceSessionSnapshot.MarkedForEviction,
            TrackedFileCount: workspaceSessionSnapshot.TrackedFileCount,
            WorkspaceRoot: workspaceSessionSnapshot.WorkspaceRoot);

    private async Task WaitForSocketAsync()
    {
        // The bind inside RunAsync is asynchronous: poll until the socket file exists,
        // for up to 10 s to tolerate slow CI.
        for (var i = 0;
             i < 500;
             i++)
        {
            if (File.Exists(
                _socketPath))
            {
                return;
            }

            await Task.Delay(
                20);
        }

        throw new InvalidOperationException(
            $"Socket {_socketPath} did not appear within 10 seconds");
    }

    private static async Task<DaemonResponse> SendReloadAsync(
        DaemonClient client,
        string? workspaceHint)
        => await client
            .SendAsync(
                DaemonRequest.Control(
                    DaemonOp.Reload,
                    workspaceHint));
}
