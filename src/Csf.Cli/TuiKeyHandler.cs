using Csf.Daemon;
using Spectre.Console;

namespace Csf.Cli;

/// <summary>
/// Maps console keys to TUI actions. Each action mutates <see cref="TuiState"/>
/// and (for ops) round-trips through <see cref="DaemonClient"/>, appending a
/// row to the event log. Returns <c>false</c> on quit.
/// </summary>
internal sealed class TuiKeyHandler
{
    private readonly DaemonClient _daemonClient;

    private readonly TuiState _tuiState;

    public TuiKeyHandler(
        DaemonClient daemonClient,
        TuiState tuiState)
    {
        _daemonClient
            = daemonClient;

        _tuiState
            = tuiState;
    }

    public async Task<bool> HandleKeyAsync(
        ConsoleKeyInfo keyInfo,
        CancellationToken cancellationToken)
    {
        switch (keyInfo.Key)
        {
            case ConsoleKey.A:
            {
                await HandleAddAsync(
                    cancellationToken);

                return true;
            }
            case ConsoleKey.D:
            {
                await HandleRemoveAsync(
                    cancellationToken);

                return true;
            }
            case ConsoleKey.DownArrow:
            case ConsoleKey.J:
            {
                _tuiState
                    .SelectDown();

                return true;
            }
            case ConsoleKey.Escape:
            case ConsoleKey.Q:
            {
                return false;
            }
            case ConsoleKey.G:
            {
                if (keyInfo.Modifiers
                    .HasFlag(
                        ConsoleModifiers.Shift))
                {
                    _tuiState
                        .SelectLast();
                }
                else
                {
                    _tuiState
                        .SelectFirst();
                }

                return true;
            }
            case ConsoleKey.K:
            case ConsoleKey.UpArrow:
            {
                _tuiState
                    .SelectUp();

                return true;
            }
            case ConsoleKey.Oem2:
            {
                _tuiState
                    .ToggleHelp();

                return true;
            }
            case ConsoleKey.R:
            {
                await HandleReloadAsync(
                    cancellationToken);

                return true;
            }
            default:
            {
                return true;
            }
        }
    }

    private static string BuildAddSummary(
        DaemonResponse daemonResponse)
    {
        if (daemonResponse.Status == DaemonStatus.Errored)
        {
            return daemonResponse.Error ?? "(unknown error)";
        }

        var sessions
            = daemonResponse
                .Sessions;

        if (sessions is null
            || sessions.Length == 0)
        {
            return "";
        }

        return $"loadedAt={sessions[0].LoadedAt}";
    }

    private static string BuildRemoveSummary(
        DaemonResponse daemonResponse)
    {
        if (daemonResponse.Status == DaemonStatus.Errored)
        {
            return daemonResponse.Error ?? "(unknown error)";
        }

        return $"deferred={daemonResponse.Deferred ?? false}";
    }

    private async Task HandleAddAsync(
        CancellationToken cancellationToken)
    {
        var workspaceRoot
            = AnsiConsole.Ask<string>(
                "Workspace root:");

        if (string.IsNullOrWhiteSpace(workspaceRoot))
        {
            return;
        }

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
}
