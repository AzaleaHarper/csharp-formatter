using Csf.Cli;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// End-to-end integration tests for the multi-workspace daemon (#207 M1). Starts
/// a real <see cref="DaemonServer"/> with a <see cref="WorkspaceSessionPool"/> +
/// <see cref="DaemonFormatter.MultiWorkspaceWarm"/> backing, then sends real
/// <see cref="DaemonRequest"/>s over the wire and asserts on the responses + the
/// pool's observable state.
/// </summary>
public class DaemonMultiWorkspaceE2ETests
    : IAsyncDisposable
{
    private readonly CancellationTokenSource _cts
        = new();

    private readonly string _tempRoot;

    public DaemonMultiWorkspaceE2ETests()
    {
        _tempRoot
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-multiws-e2e-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempRoot);
    }

    [Fact]
    public async Task Concurrent_Format_Survives_Eviction_Pressure()
    {
        var workspaceRoots
            = Enumerable
                .Range(
                    0,
                    10)
                .Select(workspaceIndex => MakeWorkspace($"ws-{workspaceIndex}"))
                .ToList();

        // Write a single A.cs stub in every workspace; every request targets it.
        foreach (var workspaceRoot in workspaceRoots)
        {
            WriteFixture(
                "namespace Foo;\n\npublic class A { }\n",
                workspaceRoot,
                "A.cs");
        }

        var (
            server,
            serverTask,
            socketPath,
            pool)
            = await StartServerAsync(
                maxSessions: 3);

        try
        {
            var daemonClient
                = DaemonClient
                    .FromExplicitPath(
                        socketPath);

            // Five phased concurrent bursts (one request per workspace per round
            // = 10 in-flight) totalling 50 requests. Phasing lets deferred
            // eviction commit between rounds: leases drop to zero after each
            // burst, so the marked-for-eviction entries actually free on
            // Release. Pure all-50-at-once concurrency leaves every entry pinned
            // and re-Acquire un-marks anything the cap-loop tried to mark.
            List<DaemonResponse> responses
                = new(
                    capacity: 50);

            for (
                var roundIndex = 0;
                roundIndex < 5;
                roundIndex++)
            {
                var tasks
                    = workspaceRoots
                        .Select(
                            workspaceRoot =>
                                daemonClient
                                    .SendAsync(
                                        new DaemonRequest(
                                            Check: true,
                                            Op: DaemonOp.Format,
                                            Path: Path
                                                .Combine(
                                                    workspaceRoot,
                                                    "A.cs"),
                                            Workspace: workspaceRoot)));

                responses
                    .AddRange(
                        await Task
                            .WhenAll(
                                tasks));
            }

            Assert
                .All(
                    responses,
                    response =>
                        Assert
                            .NotEqual(
                                DaemonStatus.Errored,
                                response.Status));

            var poolSnapshot
                = pool
                    .Snapshot();

            // Cap is 3, so the pool's stable size should bounded; the spec
            // allows transient over-cap under pin pressure, so use <= 10 as
            // the loose upper-bound rather than a strict equality.
            Assert
                .True(
                    poolSnapshot.SessionCount <= 10);

            // With 10 distinct workspaces fed through a 3-slot cap across five
            // rounds, eviction pressure must have fired at least once.
            Assert
                .True(
                    poolSnapshot.Evictions > 0L);
        }
        finally
        {
            server
                .Dispose();

            await SafelyAwaitAsync(
                serverTask);
        }
    }

    public async ValueTask DisposeAsync()
    {
        GC
            .SuppressFinalize(
                this);

        await _cts
            .CancelAsync();

        _cts
            .Dispose();

        if (Directory.Exists(_tempRoot))
        {
            Directory
                .Delete(
                    _tempRoot,
                    recursive: true);
        }
    }

    private string MakeWorkspace(
        string relativeName)
    {
        var workspacePath
            = Path
                .Combine(
                    _tempRoot,
                    relativeName);

        Directory
            .CreateDirectory(
                workspacePath);

        // Drop a .sln so WorkspaceResolver.WalkUp finds this as the workspace root.
        File
            .WriteAllText(
                Path
                    .Combine(
                        workspacePath,
                        "All.sln"),
                "");

        return workspacePath;
    }

    private static string WriteFixture(
        string content,
        string directoryPath,
        string fileName)
    {
        Directory
            .CreateDirectory(
                directoryPath);

        var filePath
            = Path
                .Combine(
                    directoryPath,
                    fileName);

        File
            .WriteAllText(
                filePath,
                content);

        return filePath;
    }

    private async Task<(DaemonServer Server, Task ServerTask, string SocketPath, WorkspaceSessionPool Pool)> StartServerAsync(
        int maxSessions = 0,
        IReadOnlyList<string>? preWarmedWorkspaces = null)
    {
        var socketPath
            = Path
                .Combine(
                    _tempRoot,
                    "multiws.sock");

        WorkspaceSessionPool workspaceSessionPool
            = new(
                maxSessions: maxSessions,
                onEvict: null);

        foreach (var root in preWarmedWorkspaces
                ?? Array.Empty<string>())
        {
            workspaceSessionPool
                .Acquire(
                    root)
                .Dispose();
        }

        var formatDelegate
            = DaemonFormatter
                .MultiWorkspaceWarm(
                    workspaceSessionPool);

        // Use the public multi-workspace ctor so sessionInfo + sessionInvalidate
        // + sessionList are wired to the pool — mirrors the Program.cs composition
        // so the aggregate-ping + reload + list-sessions tests observe production
        // behavior.
        DaemonServer daemonServer
            = new(
                formatDelegate: formatDelegate,
                globalSocketPath: socketPath,
                sessionInfo: () => workspaceSessionPool.Snapshot(),
                sessionInvalidate: workspaceSessionPool.InvalidateAll,
                sessionInvalidateOne: workspaceSessionPool.Invalidate,
                sessionList: () =>
                    workspaceSessionPool
                        .SnapshotSessions()
                        .Select(
                            SnapshotToInfo)
                        .ToList());

        var task
            = daemonServer
                .RunAsync(
                    _cts.Token);

        using CancellationTokenSource cancellationTokenSource
            = new(
                TimeSpan
                    .FromSeconds(
                        10));

        while (!File
            .Exists(
                socketPath))
        {
            await Task
                .Delay(
                    10,
                    cancellationTokenSource.Token);
        }

        return (
            daemonServer,
            task,
            socketPath,
            workspaceSessionPool);
    }

    private static async Task SafelyAwaitAsync(
        Task serverTask)
    {
        try
        {
            await serverTask
                .WaitAsync(
                    TimeSpan
                        .FromSeconds(
                            5));
        }
        catch
        {
            // Best-effort cleanup — server may have already cancelled.
        }
    }

    [Fact]
    public async Task Explicit_Workspace_Hint_Used_When_Provided()
    {
        var workspaceA
            = MakeWorkspace(
                "wsA");

        var fileSomewhereElse
            = WriteFixture(
                "namespace Foo;\n\npublic class X { }\n",
                Path
                    .Combine(
                        _tempRoot,
                        "scratch"),
                "X.cs");

        var (
            server,
            serverTask,
            socketPath,
            pool)
            = await StartServerAsync();

        try
        {
            var daemonClient
                = DaemonClient
                    .FromExplicitPath(
                        socketPath);

            await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Check: true,
                        Op: DaemonOp.Format,
                        Path: fileSomewhereElse,
                        Workspace: workspaceA));

            var poolSnapshot
                = pool
                    .Snapshot();

            // The pool has 1 session — for workspaceA, NOT for the file's actual
            // (no-csproj) parent. The hint wins over walk-up.
            Assert
                .Equal(
                    1,
                    poolSnapshot.SessionCount);
        }
        finally
        {
            server
                .Dispose();

            await SafelyAwaitAsync(
                serverTask);
        }
    }

    [Fact]
    public async Task ListSessions_Empty_Pool_Returns_Empty_Array()
    {
        var (
            server,
            serverTask,
            socketPath,
            _)
            = await StartServerAsync();

        try
        {
            var daemonClient
                = DaemonClient
                    .FromExplicitPath(
                        socketPath);

            var daemonResponse
                = await SendListSessionsAsync(
                    daemonClient);

            Assert
                .NotNull(
                    daemonResponse.Sessions);

            Assert
                .Empty(
                    daemonResponse.Sessions);
        }
        finally
        {
            server
                .Dispose();

            await SafelyAwaitAsync(
                serverTask);
        }
    }

    private static async Task<DaemonResponse> SendListSessionsAsync(
        DaemonClient client)
        => await client
            .SendAsync(
                new DaemonRequest(
                    Check: false,
                    Op: DaemonOp.ListSessions,
                    Path: null,
                    Workspace: null));

    [Fact]
    public async Task ListSessions_Returns_All_Warm_Sessions()
    {
        var firstRoot
            = MakeWorkspace(
                "ws-a");

        var secondRoot
            = MakeWorkspace(
                "ws-b");

        var (
            server,
            serverTask,
            socketPath,
            _)
            = await StartServerAsync();

        try
        {
            var daemonClient
                = DaemonClient
                    .FromExplicitPath(
                        socketPath);

            await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Check: true,
                        Op: DaemonOp.Format,
                        Path: WriteFixture(
                            "namespace Foo;\n\npublic class A { }\n",
                            firstRoot,
                            "A.cs"),
                        Workspace: firstRoot));

            await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Check: true,
                        Op: DaemonOp.Format,
                        Path: WriteFixture(
                            "namespace Foo;\n\npublic class B { }\n",
                            secondRoot,
                            "B.cs"),
                        Workspace: secondRoot));

            var daemonResponse
                = await SendListSessionsAsync(
                    daemonClient);

            Assert
                .NotNull(
                    daemonResponse.Sessions);

            Assert
                .Equal(
                    2,
                    daemonResponse
                        .Sessions
                        .Length);

            // Pool returns LRU head→tail (most-recently-acquired first), so the
            // second workspace formatted comes back first.
            Assert
                .Equal(
                    secondRoot,
                    daemonResponse.Sessions[0].WorkspaceRoot);

            Assert
                .Equal(
                    firstRoot,
                    daemonResponse.Sessions[1].WorkspaceRoot);
        }
        finally
        {
            server
                .Dispose();

            await SafelyAwaitAsync(
                serverTask);
        }
    }

    [Fact]
    public async Task Marker_Less_Path_Pools_Its_Own_Directory()
    {
        var orphan
            = WriteFixture(
                "namespace Foo;\n\npublic class Y { }\n",
                Path
                    .Combine(
                        _tempRoot,
                        "no-marker"),
                "Y.cs");

        var (
            server,
            serverTask,
            socketPath,
            pool)
            = await StartServerAsync();

        try
        {
            var daemonClient
                = DaemonClient
                    .FromExplicitPath(
                        socketPath);

            var daemonResponse
                = await SendFormatAsync(
                    daemonClient,
                    orphan);

            Assert
                .NotEqual(
                    DaemonStatus.Errored,
                    daemonResponse.Status);

            // WalkUp is total (daemon-default spec §4): no .sln/.csproj up-tree →
            // the orphan resolves to its own directory, which IS pooled. The
            // synthesized root loads no Compilation, so the session degrades to
            // file-only/syntactic mode — but it is a real, counted pool session.
            Assert
                .Equal(
                    1,
                    pool
                        .Snapshot()
                        .SessionCount);
        }
        finally
        {
            server
                .Dispose();

            await SafelyAwaitAsync(
                serverTask);
        }
    }

    private static async Task<DaemonResponse> SendFormatAsync(
        DaemonClient client,
        string filePath)
        => await client
            .SendAsync(
                new DaemonRequest(
                    Check: true,
                    Op: DaemonOp.Format,
                    Path: filePath,
                    Workspace: null));

    [Fact]
    public async Task Op_Ping_Returns_Aggregate_Across_Pool()
    {
        var workspaceA
            = MakeWorkspace(
                "wsA");

        var workspaceB
            = MakeWorkspace(
                "wsB");

        var (
            server,
            serverTask,
            socketPath,
            pool)
            = await StartServerAsync(
                preWarmedWorkspaces: [
                    workspaceA,
                    workspaceB,
                ]);

        try
        {
            var daemonClient
                = DaemonClient
                    .FromExplicitPath(
                        socketPath);

            var daemonResponse
                = await daemonClient
                    .SendAsync(
                        new DaemonRequest(
                            Check: false,
                            Op: DaemonOp.Ping,
                            Path: null,
                            Workspace: null));

            Assert
                .Equal(
                    DaemonStatus.Ok,
                    daemonResponse.Status);

            // files = sum across the pool (both temp workspaces have 0 tracked
            // files since they have no .editorconfig / no .csproj — sum is 0).
            // The point is the aggregate snapshot fires; the value is whatever
            // the pool returns.
            Assert
                .NotNull(
                    daemonResponse.Files);
        }
        finally
        {
            server
                .Dispose();

            await SafelyAwaitAsync(
                serverTask);
        }
    }

    [Fact]
    public async Task Op_Reload_Invalidates_All_Sessions()
    {
        var workspaceA
            = MakeWorkspace(
                "wsA");

        var fileA
            = WriteFixture(
                "namespace Foo;\n\npublic class A { }\n",
                workspaceA,
                "AClass.cs");

        var (
            server,
            serverTask,
            socketPath,
            pool)
            = await StartServerAsync();

        try
        {
            var daemonClient
                = DaemonClient
                    .FromExplicitPath(
                        socketPath);

            // Touch the session so it has loaded state.
            await SendFormatAsync(
                daemonClient,
                fileA);

            Assert
                .Equal(
                    1,
                    pool
                        .Snapshot()
                        .SessionCount);

            // Reload.
            await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Check: false,
                        Op: DaemonOp.Reload,
                        Path: null,
                        Workspace: null));

            // After reload + re-format, snapshot still shows 1 session.
            await SendFormatAsync(
                daemonClient,
                fileA);

            Assert
                .Equal(
                    1,
                    pool
                        .Snapshot()
                        .SessionCount);
        }
        finally
        {
            server
                .Dispose();

            await SafelyAwaitAsync(
                serverTask);
        }
    }

    [Fact]
    public async Task Ping_Reports_Evictions_And_MaxSessions()
    {
        var (
            server,
            serverTask,
            socketPath,
            _)
            = await StartServerAsync(
                maxSessions: 2);

        try
        {
            var daemonClient
                = DaemonClient
                    .FromExplicitPath(
                        socketPath);

            var initialPing
                = await daemonClient
                    .SendAsync(
                        new DaemonRequest(
                            Check: false,
                            Op: DaemonOp.Ping,
                            Path: null,
                            Workspace: null));

            Assert
                .Equal(
                    0L,
                    initialPing.Evictions);

            Assert
                .Equal(
                    2,
                    initialPing.MaxSessions);

            // Format files in three distinct workspaces — with maxSessions=2 the
            // third request evicts the oldest, bumping lifetime Evictions to 1.
            var firstWorkspace
                = MakeWorkspace(
                    "ws-a");

            var secondWorkspace
                = MakeWorkspace(
                    "ws-b");

            var thirdWorkspace
                = MakeWorkspace(
                    "ws-c");

            await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Check: true,
                        Op: DaemonOp.Format,
                        Path: WriteFixture(
                            "namespace Foo;\n\npublic class A { }\n",
                            firstWorkspace,
                            "A.cs"),
                        Workspace: firstWorkspace));

            await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Check: true,
                        Op: DaemonOp.Format,
                        Path: WriteFixture(
                            "namespace Foo;\n\npublic class B { }\n",
                            secondWorkspace,
                            "B.cs"),
                        Workspace: secondWorkspace));

            await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Check: true,
                        Op: DaemonOp.Format,
                        Path: WriteFixture(
                            "namespace Foo;\n\npublic class C { }\n",
                            thirdWorkspace,
                            "C.cs"),
                        Workspace: thirdWorkspace));

            var afterEvictionPing
                = await daemonClient
                    .SendAsync(
                        new DaemonRequest(
                            Check: false,
                            Op: DaemonOp.Ping,
                            Path: null,
                            Workspace: null));

            Assert
                .Equal(
                    1L,
                    afterEvictionPing.Evictions);

            Assert
                .Equal(
                    2,
                    afterEvictionPing.MaxSessions);
        }
        finally
        {
            server
                .Dispose();

            await SafelyAwaitAsync(
                serverTask);
        }
    }

    [Fact]
    public async Task Pool_Evicts_When_Cap_Exceeded()
    {
        var firstRoot
            = MakeWorkspace(
                "ws-a");

        var secondRoot
            = MakeWorkspace(
                "ws-b");

        var thirdRoot
            = MakeWorkspace(
                "ws-c");

        var firstFile
            = WriteFixture(
                "namespace Foo;\n\npublic class A { }\n",
                firstRoot,
                "A.cs");

        var secondFile
            = WriteFixture(
                "namespace Foo;\n\npublic class B { }\n",
                secondRoot,
                "B.cs");

        var thirdFile
            = WriteFixture(
                "namespace Foo;\n\npublic class C { }\n",
                thirdRoot,
                "C.cs");

        var (
            server,
            serverTask,
            socketPath,
            pool)
            = await StartServerAsync(
                maxSessions: 2);

        try
        {
            var daemonClient
                = DaemonClient
                    .FromExplicitPath(
                        socketPath);

            await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Check: true,
                        Op: DaemonOp.Format,
                        Path: firstFile,
                        Workspace: firstRoot));

            await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Check: true,
                        Op: DaemonOp.Format,
                        Path: secondFile,
                        Workspace: secondRoot));

            await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Check: true,
                        Op: DaemonOp.Format,
                        Path: thirdFile,
                        Workspace: thirdRoot));

            var poolSnapshot
                = pool
                    .Snapshot();

            Assert
                .Equal(
                    2,
                    poolSnapshot.SessionCount);

            Assert
                .Equal(
                    1L,
                    poolSnapshot.Evictions);

            // The first workspace (oldest, LRU) should be gone from the pool.
            var workspaceSession
                = pool
                    .GetSessionForTesting(
                        firstRoot);

            Assert
                .Null(
                    workspaceSession);
        }
        finally
        {
            server
                .Dispose();

            await SafelyAwaitAsync(
                serverTask);
        }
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

        var (
            server,
            serverTask,
            socketPath,
            pool)
            = await StartServerAsync(
                preWarmedWorkspaces: [
                    workspaceA,
                    workspaceB,
                ]);

        try
        {
            // Before any format request, both sessions should already exist.
            Assert
                .Equal(
                    2,
                    pool
                        .Snapshot()
                        .SessionCount);
        }
        finally
        {
            server
                .Dispose();

            await SafelyAwaitAsync(
                serverTask);
        }
    }

    [Fact]
    public async Task Targeted_OpReload_Absent_Workspace_Returns_Ok_NoOp()
    {
        var (
            server,
            serverTask,
            socketPath,
            _)
            = await StartServerAsync();

        try
        {
            var daemonClient
                = DaemonClient
                    .FromExplicitPath(
                        socketPath);

            var daemonResponse
                = await SendReloadAsync(
                    daemonClient,
                    workspaceHint: "/nonexistent/workspace");

            Assert
                .Equal(
                    DaemonStatus.Ok,
                    daemonResponse.Status);
        }
        finally
        {
            server
                .Dispose();

            await SafelyAwaitAsync(
                serverTask);
        }
    }

    private static async Task<DaemonResponse> SendReloadAsync(
        DaemonClient client,
        string? workspaceHint)
        => await client
            .SendAsync(
                new DaemonRequest(
                    Check: false,
                    Op: DaemonOp.Reload,
                    Path: null,
                    Workspace: workspaceHint));

    [Fact]
    public async Task Targeted_OpReload_Invalidates_Only_Specified_Workspace()
    {
        var workspaceA
            = MakeWorkspace(
                "ws-a");

        var workspaceB
            = MakeWorkspace(
                "ws-b");

        var fileA
            = WriteFixture(
                "namespace Foo;\n\npublic class A { }\n",
                workspaceA,
                "AClass.cs");

        var fileB
            = WriteFixture(
                "namespace Foo;\n\npublic class B { }\n",
                workspaceB,
                "BClass.cs");

        var (
            server,
            serverTask,
            socketPath,
            pool)
            = await StartServerAsync();

        try
        {
            var daemonClient
                = DaemonClient
                    .FromExplicitPath(
                        socketPath);

            // Warm both sessions so each has a non-null LoadedAt.
            await SendFormatAsync(
                daemonClient,
                fileA);

            await SendFormatAsync(
                daemonClient,
                fileB);

            // Peek via LastLoadedAtOrNull rather than Snapshot — the sessions are already
            // loaded by the format requests above, and we want to observe the pre-reload
            // / post-reload loaded state without forcing any re-load that would mask the
            // test's intent ("did workspaceA get invalidated?").
            var loadedAtABefore
                = pool
                    .GetSessionForTesting(
                        workspaceA)
                    ?.LastLoadedAtOrNull;

            var loadedAtBBefore
                = pool
                    .GetSessionForTesting(
                        workspaceB)
                    ?.LastLoadedAtOrNull;

            Assert
                .NotNull(
                    loadedAtABefore);

            Assert
                .NotNull(
                    loadedAtBBefore);

            // Targeted reload of workspaceA only.
            var daemonResponse
                = await SendReloadAsync(
                    daemonClient,
                    workspaceHint: workspaceA);

            Assert
                .Equal(
                    DaemonStatus.Ok,
                    daemonResponse.Status);

            var loadedAtAAfter
                = pool
                    .GetSessionForTesting(
                        workspaceA)
                    ?.LastLoadedAtOrNull;

            var loadedAtBAfter
                = pool
                    .GetSessionForTesting(
                        workspaceB)
                    ?.LastLoadedAtOrNull;

            // workspaceA was invalidated → LastLoadedAtOrNull drops to null until next format.
            Assert
                .Null(
                    loadedAtAAfter);

            // workspaceB was untouched → LastLoadedAtOrNull preserved exactly.
            Assert
                .Equal(
                    loadedAtBBefore,
                    loadedAtBAfter);
        }
        finally
        {
            server
                .Dispose();

            await SafelyAwaitAsync(
                serverTask);
        }
    }

    [Fact]
    public async Task Two_Workspaces_Routed_Correctly_By_Walk_Up()
    {
        var workspaceA
            = MakeWorkspace(
                "wsA");

        var workspaceB
            = MakeWorkspace(
                "wsB");

        var fileA
            = WriteFixture(
                "namespace Foo;\n\npublic class A { }\n",
                workspaceA,
                "AClass.cs");

        var fileB
            = WriteFixture(
                "namespace Foo;\n\npublic class B { }\n",
                workspaceB,
                "BClass.cs");

        var (
            server,
            serverTask,
            socketPath,
            pool)
            = await StartServerAsync();

        try
        {
            var daemonClient
                = DaemonClient
                    .FromExplicitPath(
                        socketPath);

            await SendFormatAsync(
                daemonClient,
                fileA);

            await SendFormatAsync(
                daemonClient,
                fileB);

            var poolSnapshot
                = pool
                    .Snapshot();

            Assert
                .Equal(
                    2,
                    poolSnapshot.SessionCount);
        }
        finally
        {
            server
                .Dispose();

            await SafelyAwaitAsync(
                serverTask);
        }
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
}
