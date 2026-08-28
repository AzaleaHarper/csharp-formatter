using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// End-to-end protocol tests for <c>op:add-workspace</c> and
/// <c>op:remove-workspace</c> driving <see cref="DaemonServer"/> via a real
/// Unix-domain socket connection from <see cref="DaemonClient"/>.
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
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-add-remove-e2e-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempRoot);

        _socketPath
            = Path
                .Combine(
                    _tempRoot,
                    "daemon.sock");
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
                        Check: false,
                        Op: DaemonOp.AddWorkspace,
                        Path: null,
                        Workspace: null));

        Assert
            .Equal(
                DaemonStatus.Errored,
                daemonResponse.Status);

        Assert
            .Contains(
                "missing workspace",
                daemonResponse.Error ?? "");
    }

    private async Task<DaemonClient> StartPoolBackedServerAsync()
    {
        _workspaceSessionPool
            = new WorkspaceSessionPool();

        var workspaceSessionPool
            = _workspaceSessionPool;

        _daemonServer
            = new DaemonServer(
                formatDelegate: (path, check, hint, ct) =>
                    Task
                        .FromResult(
                            new DaemonFormatResult(
                                EndOfLine: null,
                                ErrorMessage: null,
                                FormattedText: null,
                                InsertFinalNewline: null,
                                Status: DaemonFormatStatus.NoChange,
                                Utf8Bom: null)),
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
                            WorkspaceRoot: Path
                                .GetFullPath(
                                    workspaceRoot));
                    },
                sessionRemove: workspaceSessionPool.Remove);

        _serverTask
            = _daemonServer
                .RunAsync(
                    _cancellationTokenSource.Token);

        await WaitForSocketAsync();

        return DaemonClient
            .FromExplicitPath(
                _socketPath);
    }

    private async Task WaitForSocketAsync()
    {
        // Server's bind happens early in RunAsync but is asynchronous; poll
        // until the socket file exists. 10 s upper bound matches the established
        // pattern in DaemonMultiWorkspaceE2ETests for CI tolerance.
        for (
            var i = 0;
            i < 500;
            i++)
        {
            if (File.Exists(_socketPath))
            {
                return;
            }

            await Task
                .Delay(
                    20);
        }

        throw new InvalidOperationException(
            $"Socket {_socketPath} did not appear within 10 seconds");
    }

    public async ValueTask DisposeAsync()
    {
        GC
            .SuppressFinalize(
                this);

        await _cancellationTokenSource
            .CancelAsync();

        if (_serverTask is not null)
        {
            try
            {
                await _serverTask
                    .WaitAsync(
                        TimeSpan
                            .FromSeconds(
                                5));
            }
            catch
            {
                // OCE on cancellation, TimeoutException on a stuck server —
                // teardown is best-effort either way.

            }
        }

        _daemonServer
            ?.Dispose();

        _workspaceSessionPool
            ?.Dispose();

        try
        {
            Directory
                .Delete(
                    _tempRoot,
                    recursive: true);
        }
        catch
        {
            // Best-effort.

        }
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
                        Check: false,
                        Op: DaemonOp.AddWorkspace,
                        Path: null,
                        Workspace: workspaceRoot));

        Assert
            .Equal(
                DaemonStatus.Ok,
                daemonResponse.Status);

        Assert
            .NotNull(
                daemonResponse.Sessions);

        Assert
            .Single(
                daemonResponse.Sessions);

        var workspaceSessionInfo
            = daemonResponse
                .Sessions[0];

        Assert
            .Equal(
                Path
                    .GetFullPath(
                        workspaceRoot),
                workspaceSessionInfo.WorkspaceRoot);

        Assert
            .NotNull(
                workspaceSessionInfo.LoadedAt);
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

        File
            .WriteAllText(
                Path
                    .Combine(
                        workspaceRoot,
                        "All.sln"),
                string.Empty);

        return workspaceRoot;
    }

    [Fact]
    public async Task AddWorkspaceOp_OnSingleWorkspaceServer_ReturnsErrored()
    {
        // Use the internal single-workspace ctor (no sessionAddEager delegate)
        // — InternalsVisibleTo is set on Csf.Daemon → Csf.Daemon.Tests.
        _daemonServer
            = new DaemonServer(
                formatDelegate: (path, check, hint, ct) =>
                    Task
                        .FromResult(
                            new DaemonFormatResult(
                                EndOfLine: null,
                                ErrorMessage: null,
                                FormattedText: null,
                                InsertFinalNewline: null,
                                Status: DaemonFormatStatus.NoChange,
                                Utf8Bom: null)),
                socketPath: _socketPath,
                workspaceRoot: _tempRoot);

        _serverTask
            = _daemonServer
                .RunAsync(
                    _cancellationTokenSource.Token);

        await WaitForSocketAsync();

        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    _socketPath);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Check: false,
                        Op: DaemonOp.AddWorkspace,
                        Path: null,
                        Workspace: "/some/path"));

        Assert
            .Equal(
                DaemonStatus.Errored,
                daemonResponse.Status);

        Assert
            .Contains(
                "not supported",
                daemonResponse.Error ?? "");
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
                        Check: false,
                        Op: DaemonOp.RemoveWorkspace,
                        Path: null,
                        Workspace: null));

        Assert
            .Equal(
                DaemonStatus.Errored,
                daemonResponse.Status);

        Assert
            .Contains(
                "missing workspace",
                daemonResponse.Error ?? "");
    }

    [Fact]
    public async Task RemoveWorkspaceOp_OnAbsentWorkspace_ReturnsOkUnaffected()
    {
        var daemonClient
            = await StartPoolBackedServerAsync();

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Check: false,
                        Op: DaemonOp.RemoveWorkspace,
                        Path: null,
                        Workspace: "/nonexistent"));

        Assert
            .Equal(
                DaemonStatus.Ok,
                daemonResponse.Status);

        Assert
            .False(
                daemonResponse.Deferred);

        Assert
            .NotNull(
                daemonResponse.Sessions);

        Assert
            .Empty(
                daemonResponse.Sessions);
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
                    Check: false,
                    Op: DaemonOp.AddWorkspace,
                    Path: null,
                    Workspace: workspaceRoot));

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Check: false,
                        Op: DaemonOp.RemoveWorkspace,
                        Path: null,
                        Workspace: workspaceRoot));

        Assert
            .Equal(
                DaemonStatus.Ok,
                daemonResponse.Status);

        Assert
            .False(
                daemonResponse.Deferred);

        Assert
            .NotNull(
                daemonResponse.Sessions);

        Assert
            .Single(
                daemonResponse.Sessions);

        Assert
            .Equal(
                Path
                    .GetFullPath(
                        workspaceRoot),
                daemonResponse.Sessions[0].WorkspaceRoot);
    }
}
