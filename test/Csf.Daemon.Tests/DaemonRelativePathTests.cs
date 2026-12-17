using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// The daemon serves clients in any folder and stands in none of theirs, so a relative path
/// in a request names no folder the client meant. Each op that takes one refuses it, before it
/// reaches a session.
/// </summary>
public sealed class DaemonRelativePathTests
    : IAsyncDisposable
{
    private readonly List<string> _calls
        = [];

    private readonly string _folder
        = Directory
            .CreateTempSubdirectory(
                "csf-relative-")
            .FullName;

    private DaemonServer? _server;

    private Task? _serving;

    private readonly CancellationTokenSource _stop
        = new();

    [Theory]
    [InlineData(DaemonOp.AddWorkspace)]
    [InlineData(DaemonOp.Reload)]
    [InlineData(DaemonOp.RemoveWorkspace)]
    public async Task A_Relative_Workspace_Is_Refused(
        string op)
    {
        var response
            = await Client()
                .SendAsync(
                    new DaemonRequest(
                        Op: op,
                        Workspace: "proj"));

        Assert
            .Equal(
                (
                    DaemonStatus.Errored,
                    "the daemon takes absolute paths only, not 'proj'"),
                (
                    response
                        .Status,
                    response
                        .Error));

        Assert
            .Empty(
                _calls);
    }

    [Fact]
    public async Task An_Absolute_Workspace_Reaches_Its_Session()
    {
        var root
            = Path
                .Combine(
                    _folder,
                    "proj");

        var response
            = await Client()
                .SendAsync(
                    new DaemonRequest(
                        Op: DaemonOp.AddWorkspace,
                        Workspace: root));

        Assert
            .Equal(
                DaemonStatus.Ok,
                response
                    .Status);

        Assert
            .Equal(
                [
                    $"add {root}"
                ],
                _calls);
    }

    // A daemon whose sessions only record what reaches them.
    private DaemonClient Client()
    {
        var socketPath
            = Path
                .Combine(
                    _folder,
                    "global.sock");

        _server
            = new DaemonServer(
                globalSocketPath: socketPath,
                sessionAddEager: root =>
                    {
                        lock (_calls)
                        {
                            _calls
                                .Add(
                                    $"add {root}");
                        }

                        return new WorkspaceSessionInfo(
                            LastAcquiredAt: null,
                            LeaseCount: 0,
                            LoadedAt: null,
                            MarkedForEviction: false,
                            TrackedFileCount: 0,
                            WorkspaceRoot: root);
                    },
                sessionInvalidate: () =>
                    {
                        lock (_calls)
                        {
                            _calls
                                .Add(
                                    "reload all");
                        }
                    },
                sessionInvalidateOne: root =>
                    {
                        lock (_calls)
                        {
                            _calls
                                .Add(
                                    $"reload {root}");
                        }
                    },
                sessionRemove: root =>
                    {
                        lock (_calls)
                        {
                            _calls
                                .Add(
                                    $"remove {root}");
                        }

                        return new RemoveOutcome(
                            Affected: false,
                            Deferred: false,
                            SessionInfo: null);
                    });

        _serving
            = _server
                .RunAsync(
                    _stop
                        .Token);

        return DaemonClient
            .FromExplicitPath(
                socketPath);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop
            .CancelAsync();

        if (_serving is not null)
        {
            try
            {
                await _serving
                    .WaitAsync(
                        TimeSpan
                            .FromSeconds(
                                30));
            }
            catch (OperationCanceledException)
            {
                // Stopped.
            }
        }

        _server
            ?.Dispose();

        _stop
            .Dispose();

        Directory
            .Delete(
                _folder,
                recursive: true);
    }
}
