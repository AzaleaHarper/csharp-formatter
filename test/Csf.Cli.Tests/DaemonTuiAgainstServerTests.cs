using Csf.Daemon;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The TUI's add dialog against a real <see cref="DaemonServer"/> on a socket of its own,
/// in this process: what the daemon receives, and what the TUI shows when the daemon
/// refuses.
/// </summary>
public sealed class DaemonTuiAgainstServerTests
    : IAsyncLifetime,
    IDisposable
{
    private readonly CancellationTokenSource _cancellationTokenSource
        = new();

    private readonly List<string> _receivedRoots
        = new();

    private readonly string _runtimeDir;

    private Task? _serverTask;

    private readonly string _socketPath;

    public DaemonTuiAgainstServerTests()
    {
        _runtimeDir
            = PtyTuiTestHelpers
                .CreateShortRuntimeDir(
                    "csf-tui-sv");

        _socketPath
            = Path
                .Combine(
                    _runtimeDir,
                    "d.sock");
    }

    [Fact]
    public async Task AddDialog_SendsTheTypedPathMadeAbsoluteInTheTuisFolder()
    {
        var daemonClient
            = await StartServerAsync(
                addFails: false);

        TuiState tuiState
            = new();

        await Handler(
            daemonClient,
            "rel/ws",
            tuiState)
            .HandleKeyAsync(
                KeyA(),
                CancellationToken.None);

        Assert
            .Equal(
                [
                    Path
                        .GetFullPath(
                            "rel/ws")
                ],
                _receivedRoots);

        Assert
            .Equal(
                DaemonStatus.Ok,
                Assert
                    .Single(
                        tuiState
                            .Snapshot()
                            .EventLog)
                    .Status);
    }

    [Fact]
    public async Task AddDialog_WhenTheDaemonRefuses_LogsTheErrorAndListsNoSession_TwiceOver()
    {
        var daemonClient
            = await StartServerAsync(
                addFails: true);

        TuiState tuiState
            = new();

        for (
            var attempt = 0;
            attempt < 2;
            attempt++)
        {
            await Handler(
                daemonClient,
                "/no/such/ws",
                tuiState)
                .HandleKeyAsync(
                    KeyA(),
                    CancellationToken.None);

            // The poll tick: the daemon's own list is what the table shows.
            var listResponse
                = await daemonClient
                    .SendAsync(
                        new DaemonRequest(
                            Check: false,
                            Op: DaemonOp.ListSessions,
                            Path: null,
                            Workspace: null));

            tuiState
                .UpdateFromList(
                    listResponse.Sessions);
        }

        var snapshot
            = tuiState
                .Snapshot();

        Assert
            .Equal(
                2,
                snapshot
                    .EventLog
                    .Count);

        Assert
            .All(
                snapshot.EventLog,
                entry =>
                    {
                        Assert
                            .Equal(
                                DaemonStatus.Errored,
                                entry.Status);

                        Assert
                            .Contains(
                                "no project here",
                                entry.Summary);
                    });

        Assert
            .Empty(
                snapshot.Sessions);
    }

    private async Task<DaemonClient> StartServerAsync(
        bool addFails)
    {
        DaemonServer daemonServer
            = new(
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
                        if (addFails)
                        {
                            throw new InvalidOperationException(
                                $"no project here: {workspaceRoot}");
                        }

                        _receivedRoots
                            .Add(
                                workspaceRoot);

                        return new WorkspaceSessionInfo(
                            LastAcquiredAt: null,
                            LeaseCount: 0,
                            LoadedAt: DateTimeOffset
                                .UtcNow
                                .ToString(
                                    "o"),
                            MarkedForEviction: false,
                            TrackedFileCount: 0,
                            WorkspaceRoot: workspaceRoot);
                    },
                sessionList: () =>
                    _receivedRoots
                        .Select(
                            root =>
                                new WorkspaceSessionInfo(
                                    LastAcquiredAt: null,
                                    LeaseCount: 0,
                                    LoadedAt: null,
                                    MarkedForEviction: false,
                                    TrackedFileCount: 0,
                                    WorkspaceRoot: root))
                        .ToList());

        _serverTask
            = daemonServer
                .RunAsync(
                    _cancellationTokenSource.Token);

        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    _socketPath);

        for (
            var i = 0;
            i < 200;
            i++)
        {
            var pingResponse
                = await daemonClient
                    .SendAsync(
                        new DaemonRequest(
                            Check: false,
                            Op: DaemonOp.Ping,
                            Path: null,
                            Workspace: null));

            if (pingResponse.Status != DaemonStatus.Errored)
            {
                return daemonClient;
            }

            await Task
                .Delay(
                    25);
        }

        throw new InvalidOperationException(
            "the test server did not answer within 5 s");
    }

    // A handler whose next keys type `path` into the dialog and confirm it.
    private static TuiKeyHandler Handler(
        DaemonClient daemonClient,
        string path,
        TuiState tuiState)
        => new(
            daemonClient,
            new TypedKeys(
                path),
            () =>
                {
                },
            tuiState);

    private static ConsoleKeyInfo KeyA()
        => new(
            'a',
            ConsoleKey.A,
            alt: false,
            control: false,
            shift: false);

    // xunit calls DisposeAsync (the server's stop) first, then Dispose.
    public void Dispose()
        => _cancellationTokenSource
            .Dispose();

    public async Task DisposeAsync()
    {
        await _cancellationTokenSource
            .CancelAsync();

        if (_serverTask is not null)
        {
            try
            {
                await _serverTask;
            }
            catch (OperationCanceledException)
            {
                // The server stopped on request.
            }
        }

        try
        {
            Directory
                .Delete(
                    _runtimeDir,
                    recursive: true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    public Task InitializeAsync()
        => Task.CompletedTask;

    // The dialog's keys: the path's characters, then Enter.
    private sealed class TypedKeys
        : IKeyReader
    {
        private readonly Queue<ConsoleKeyInfo> _keys;

        public TypedKeys(
            string path)
        {
            _keys
                = new Queue<ConsoleKeyInfo>(
                    path
                        .Select(
                            character =>
                                new ConsoleKeyInfo(
                                    character,
                                    default,
                                    alt: false,
                                    control: false,
                                    shift: false)));

            _keys
                .Enqueue(
                    new ConsoleKeyInfo(
                        '\r',
                        ConsoleKey.Enter,
                        alt: false,
                        control: false,
                        shift: false));
        }

        public Task<ConsoleKeyInfo> ReadKeyAsync(
            CancellationToken cancellationToken)
            => Task
                .FromResult(
                    _keys.Dequeue());
    }
}
