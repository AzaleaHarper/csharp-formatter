using System.Text;
using Csf.Daemon;

namespace Csf.Cli;

/// <summary>
/// Maps console keys to TUI actions. Each action mutates <see cref="TuiState"/>
/// and (for ops) round-trips through <see cref="DaemonClient"/>, appending a
/// row to the event log. Returns <c>false</c> on quit.
/// </summary>
internal sealed class TuiKeyHandler
{
    private readonly DaemonClient _daemonClient;

    private readonly IKeyReader _keyReader;

    private readonly Action _refreshDisplay;

    private readonly TuiState _tuiState;

    public TuiKeyHandler(
        DaemonClient daemonClient,
        IKeyReader keyReader,
        Action refreshDisplay,
        TuiState tuiState)
    {
        _daemonClient
            = daemonClient;

        _keyReader
            = keyReader;

        _refreshDisplay
            = refreshDisplay;

        _tuiState
            = tuiState;
    }

    public async Task<bool> HandleKeyAsync(
        ConsoleKeyInfo keyInfo,
        CancellationToken cancellationToken)
    {
        // KeyChar-first dispatch so vim-style keys + `?` work uniformly on
        // every terminal. .NET's PTY path delivers Oem-class punctuation
        // (notably `?`) as Key=None + KeyChar=0x3F — relying on
        // ConsoleKey.Oem2 hides the help-toggle on the majority of *nix
        // terminals.
        switch (keyInfo.KeyChar)
        {
            case '?':
            {
                _tuiState
                    .ToggleHelp();

                return true;
            }
            case 'G':
            {
                _tuiState
                    .SelectLast();

                return true;
            }
            case 'a':
            {
                await HandleAddAsync(
                    cancellationToken);

                return true;
            }
            case 'd':
            {
                await HandleRemoveAsync(
                    cancellationToken);

                return true;
            }
            case 'g':
            {
                _tuiState
                    .SelectFirst();

                return true;
            }
            case 'j':
            {
                _tuiState
                    .SelectDown();

                return true;
            }
            case 'k':
            {
                _tuiState
                    .SelectUp();

                return true;
            }
            case 'q':
            {
                return false;
            }
            case 'r':
            {
                await HandleReloadAsync(
                    cancellationToken);

                return true;
            }
        }

        // Special keys (arrows, Escape) have no printable KeyChar and must
        // be dispatched off ConsoleKey.
        switch (keyInfo.Key)
        {
            case ConsoleKey.DownArrow:
            {
                _tuiState
                    .SelectDown();

                return true;
            }
            case ConsoleKey.Escape:
            {
                return false;
            }
            case ConsoleKey.UpArrow:
            {
                _tuiState
                    .SelectUp();

                return true;
            }
            default:
            {
                return true;
            }
        }
    }

    private async Task HandleAddAsync(
        CancellationToken cancellationToken)
    {
        _tuiState
            .OpenAddModal();

        _refreshDisplay();

        StringBuilder stringBuilder
            = new();

        var confirmed
            = false;

        while (!cancellationToken
            .IsCancellationRequested)
        {
            var consoleKeyInfo
                = await _keyReader
                    .ReadKeyAsync(
                        cancellationToken);

            if (consoleKeyInfo.Key == ConsoleKey.Enter)
            {
                confirmed
                    = true;

                break;
            }

            if (consoleKeyInfo.Key == ConsoleKey.Escape)
            {
                break;
            }

            if (consoleKeyInfo.Key == ConsoleKey.Backspace)
            {
                if (stringBuilder.Length > 0)
                {
                    stringBuilder
                        .Length--;

                    _tuiState
                        .SetAddModalInput(
                            stringBuilder.ToString());

                    _refreshDisplay();
                }

                continue;
            }

            if (!char
                .IsControl(
                    consoleKeyInfo.KeyChar))
            {
                stringBuilder
                    .Append(
                        consoleKeyInfo.KeyChar);

                _tuiState
                    .SetAddModalInput(
                        stringBuilder.ToString());

                _refreshDisplay();
            }
        }

        _tuiState
            .CloseAddModal();

        _refreshDisplay();

        if (!confirmed)
        {
            return;
        }

        var typedRoot
            = stringBuilder
                .ToString();

        if (string.IsNullOrWhiteSpace(typedRoot))
        {
            return;
        }

        // The daemon takes absolute paths: a typed one is relative to where the TUI runs.
        var workspaceRoot
            = Path
                .GetFullPath(
                    typedRoot);

        var daemonResponse
            = await _daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Check: false,
                        Op: DaemonOp.AddWorkspace,
                        Path: null,
                        Workspace: workspaceRoot),
                    cancellationToken);

        _tuiState
            .AddEvent(
                new TuiEventEntry(
                    Op: $"add-workspace {workspaceRoot}",
                    Status: daemonResponse.Status,
                    Summary: BuildAddSummary(
                        daemonResponse),
                    Timestamp: DateTimeOffset.UtcNow));
    }

    private static string BuildAddSummary(
        DaemonResponse daemonResponse)
    {
        if (daemonResponse.Status == DaemonStatus.Errored)
        {
            return daemonResponse
                .Error
                ?? "(unknown error)";
        }

        var sessions
            = daemonResponse
                .Sessions;

        if (sessions is null
            || sessions.Length == 0)
        {
            return "";
        }

        return $"loadedAt={sessions[0]
            .LoadedAt}";
    }

    private async Task HandleRemoveAsync(
        CancellationToken cancellationToken)
    {
        var workspaceRoot
            = _tuiState
                .TryGetSelectedWorkspaceRoot();

        if (workspaceRoot is null)
        {
            _tuiState
                .AddEvent(
                    new TuiEventEntry(
                        Op: "remove-workspace",
                        Status: "skipped",
                        Summary: "no session selected",
                        Timestamp: DateTimeOffset.UtcNow));

            return;
        }

        var daemonResponse
            = await _daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Check: false,
                        Op: DaemonOp.RemoveWorkspace,
                        Path: null,
                        Workspace: workspaceRoot),
                    cancellationToken);

        _tuiState
            .AddEvent(
                new TuiEventEntry(
                    Op: $"remove-workspace {workspaceRoot}",
                    Status: daemonResponse.Status,
                    Summary: BuildRemoveSummary(
                        daemonResponse),
                    Timestamp: DateTimeOffset.UtcNow));
    }

    private static string BuildRemoveSummary(
        DaemonResponse daemonResponse)
    {
        if (daemonResponse.Status == DaemonStatus.Errored)
        {
            return daemonResponse
                .Error
                ?? "(unknown error)";
        }

        return $"deferred={daemonResponse.Deferred ?? false}";
    }

    private async Task HandleReloadAsync(
        CancellationToken cancellationToken)
    {
        var workspaceRoot
            = _tuiState
                .TryGetSelectedWorkspaceRoot();

        if (workspaceRoot is null)
        {
            _tuiState
                .AddEvent(
                    new TuiEventEntry(
                        Op: "reload",
                        Status: "skipped",
                        Summary: "no session selected",
                        Timestamp: DateTimeOffset.UtcNow));

            return;
        }

        var daemonResponse
            = await _daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Check: false,
                        Op: DaemonOp.Reload,
                        Path: null,
                        Workspace: workspaceRoot),
                    cancellationToken);

        _tuiState
            .AddEvent(
                new TuiEventEntry(
                    Op: $"reload {workspaceRoot}",
                    Status: daemonResponse.Status,
                    Summary: daemonResponse.Error ?? "",
                    Timestamp: DateTimeOffset.UtcNow));
    }
}
