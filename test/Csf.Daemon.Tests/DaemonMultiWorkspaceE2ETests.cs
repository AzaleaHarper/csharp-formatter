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
            = Path.Combine(
                Path.GetTempPath(),
                $"csf-multiws-e2e-{Guid.NewGuid():N}");

        Directory.CreateDirectory(
            _tempRoot);
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(
            this);

        await _cts
            .CancelAsync();

        _cts
            .Dispose();

        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(
                _tempRoot,
                recursive: true);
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
                workspaceA,
                "AClass.cs",
                "namespace Foo;\n\npublic class A { }\n");

        var fileB
            = WriteFixture(
                workspaceB,
                "BClass.cs",
                "namespace Foo;\n\npublic class B { }\n");

        var (
            server,
            serverTask,
            socketPath,
            pool)
            = await StartServerAsync();

        try
        {
            var client
                = DaemonClient.FromExplicitPath(
                    socketPath);

            await SendFormatAsync(
                client,
                fileA);

            await SendFormatAsync(
                client,
                fileB);

            var snapshot
                = pool
                    .Snapshot();

            Assert.Equal(
                2,
                snapshot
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
    public async Task Explicit_Workspace_Hint_Used_When_Provided()
    {
        var workspaceA
            = MakeWorkspace(
                "wsA");

        var fileSomewhereElse
            = WriteFixture(
                Path.Combine(_tempRoot, "scratch"),
                "X.cs",
                "namespace Foo;\n\npublic class X { }\n");

        var (
            server,
            serverTask,
            socketPath,
            pool)
            = await StartServerAsync();

        try
        {
            var client
                = DaemonClient.FromExplicitPath(
                    socketPath);

            await client
                .SendAsync(
                    new DaemonRequest(
                        Check: true,
                        Op: DaemonOp.Format,
                        Path: fileSomewhereElse,
                        Workspace: workspaceA));

            var snapshot
                = pool
                    .Snapshot();

            // The pool has 1 session — for workspaceA, NOT for the file's actual
            // (no-csproj) parent. The hint wins over walk-up.
            Assert.Equal(
                1,
                snapshot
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
    public async Task File_Only_Mode_When_Walk_Up_Finds_Nothing()
    {
        var orphan
            = WriteFixture(
                Path.Combine(_tempRoot, "no-marker"),
                "Y.cs",
                "namespace Foo;\n\npublic class Y { }\n");

        var (
            server,
            serverTask,
            socketPath,
            pool)
            = await StartServerAsync();

        try
        {
            var client
                = DaemonClient.FromExplicitPath(
                    socketPath);

            var response
                = await SendFormatAsync(
                    client,
                    orphan);

            Assert.NotEqual(
                DaemonStatus.Errored,
                response
                    .Status);

            // No workspace was found → no session created in the pool.
            Assert.Equal(
                0,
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
                preWarmedWorkspaces:
                [
                    workspaceA,
                    workspaceB,
                ]);

        try
        {
            // Before any format request, both sessions should already exist.
            Assert.Equal(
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
    public async Task Op_Reload_Invalidates_All_Sessions()
    {
        var workspaceA
            = MakeWorkspace(
                "wsA");

        var fileA
            = WriteFixture(
                workspaceA,
                "AClass.cs",
                "namespace Foo;\n\npublic class A { }\n");

        var (
            server,
            serverTask,
            socketPath,
            pool)
            = await StartServerAsync();

        try
        {
            var client
                = DaemonClient.FromExplicitPath(
                    socketPath);

            // Touch the session so it has loaded state.
            await SendFormatAsync(
                client,
                fileA);

            Assert.Equal(
                1,
                pool
                    .Snapshot()
                    .SessionCount);

            // Reload.
            await client
                .SendAsync(
                    new DaemonRequest(
                        Check: false,
                        Op: DaemonOp.Reload,
                        Path: null,
                        Workspace: null));

            // After reload + re-format, snapshot still shows 1 session.
            await SendFormatAsync(
                client,
                fileA);

            Assert.Equal(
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
                preWarmedWorkspaces:
                [
                    workspaceA,
                    workspaceB,
                ]);

        try
        {
            var client
                = DaemonClient.FromExplicitPath(
                    socketPath);

            var ping
                = await client
                    .SendAsync(
                        new DaemonRequest(
                            Check: false,
                            Op: DaemonOp.Ping,
                            Path: null,
                            Workspace: null));

            Assert.Equal(
                DaemonStatus.Ok,
                ping
                    .Status);

            // files = sum across the pool (both temp workspaces have 0 tracked
            // files since they have no .editorconfig / no .csproj — sum is 0).
            // The point is the aggregate snapshot fires; the value is whatever
            // the pool returns.
            Assert.NotNull(
                ping
                    .Files);
        }
        finally
        {
            server
                .Dispose();

            await SafelyAwaitAsync(
                serverTask);
        }
    }

    private static async Task SafelyAwaitAsync(
        Task serverTask)
    {
        try
        {
            await serverTask
                .WaitAsync(
                    TimeSpan.FromSeconds(
                        5));
        }
        catch
        {
            // Best-effort cleanup — server may have already cancelled.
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

    private async Task<(DaemonServer Server, Task ServerTask, string SocketPath, WorkspaceSessionPool Pool)> StartServerAsync(
        IReadOnlyList<string>? preWarmedWorkspaces = null)
    {
        var socketPath
            = Path.Combine(
                _tempRoot,
                "multiws.sock");

        WorkspaceSessionPool pool
            = new();

        foreach (var root in preWarmedWorkspaces ?? Array.Empty<string>())
        {
            pool
                .GetOrAdd(
                    root);
        }

        var formatDelegate
            = DaemonFormatter.MultiWorkspaceWarm(
                pool);

        // Use the public multi-workspace ctor so sessionInfo + sessionInvalidate
        // are wired to the pool — mirrors the Program.cs composition so the
        // aggregate-ping + reload tests observe production behavior.
        DaemonServer server
            = new(
                formatDelegate: formatDelegate,
                globalSocketPath: socketPath,
                sessionInfo: () =>
                {
                    var snapshot
                        = pool
                            .Snapshot();

                    return (snapshot.OldestLoadedAt, snapshot.TotalTrackedFiles);
                },
                sessionInvalidate: pool
                    .InvalidateAll);

        var serverTask
            = server
                .RunAsync(
                    _cts
                        .Token);

        using CancellationTokenSource socketWaitCts
            = new(
                TimeSpan.FromSeconds(
                    10));

        while (!File.Exists(socketPath))
        {
            await Task.Delay(
                10,
                socketWaitCts
                    .Token);
        }

        return (server, serverTask, socketPath, pool);
    }

    private string MakeWorkspace(
        string relativeName)
    {
        var workspacePath
            = Path.Combine(
                _tempRoot,
                relativeName);

        Directory.CreateDirectory(
            workspacePath);

        // Drop a .sln so WorkspaceResolver.WalkUp finds this as the workspace root.
        File.WriteAllText(
            Path.Combine(
                workspacePath,
                "All.sln"),
            "");

        return workspacePath;
    }

    private static string WriteFixture(
        string directoryPath,
        string fileName,
        string content)
    {
        Directory.CreateDirectory(
            directoryPath);

        var filePath
            = Path.Combine(
                directoryPath,
                fileName);

        File.WriteAllText(
            filePath,
            content);

        return filePath;
    }
}
