using System.Text;
using Csf.Daemon;

namespace Csf.Cli;

/// <summary>
/// Maps console keys to TUI actions on <see cref="TuiState"/>, the daemon ops among them
/// through <see cref="DaemonClient"/> with a row in the event log.
/// </summary>
internal sealed class TuiKeyHandler
{
    private const string UnknownError
        = "(unknown error)";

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
        // Escape followed at once by a key reaches the console as one key with Alt (the
        // terminal's ESC-prefix convention). In the main view Escape quits, so that is what
        // the pair does; the key after it would have gone to a view that is closing.
        if (IsEscapePrefixed(
            keyInfo))
        {
            return false;
        }

        // Dispatched on KeyChar first: on a Unix terminal .NET delivers punctuation such as
        // `?` as Key=None with the character, so ConsoleKey.Oem2 would lose the help toggle.
        switch (keyInfo
            .KeyChar)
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
                return await HandleAddAsync(
                    cancellationToken);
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

        // Arrows and Escape have no printable KeyChar.
        switch (keyInfo
            .Key)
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

    // Returns false when the TUI is to quit: Escape followed at once by `q` in the dialog
    // cancels the dialog and quits, as the two keys pressed apart would.
    private async Task<bool> HandleAddAsync(
        CancellationToken cancellationToken)
    {
        _tuiState
            .OpenAddModal();

        _refreshDisplay();

        StringBuilder stringBuilder
            = new();

        var confirmed
            = false;

        ConsoleKeyInfo? keyAfterEscape
            = null;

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

            // Escape and a key together: the dialog closes and the key goes to the main
            // view, instead of the key being typed into the dialog.
            if (IsEscapePrefixed(
                consoleKeyInfo))
            {
                keyAfterEscape
                    = new ConsoleKeyInfo(
                        consoleKeyInfo
                            .KeyChar,
                        consoleKeyInfo
                            .Key,
                        shift: consoleKeyInfo
                            .Modifiers
                            .HasFlag(
                                ConsoleModifiers.Shift),
                        alt: false,
                        control: consoleKeyInfo
                            .Modifiers
                            .HasFlag(
                                ConsoleModifiers.Control));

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
                            stringBuilder
                                .ToString());

                    _refreshDisplay();
                }

                continue;
            }

            if (!char
                .IsControl(
                    consoleKeyInfo
                        .KeyChar))
            {
                stringBuilder
                    .Append(
                        consoleKeyInfo
                            .KeyChar);

                _tuiState
                    .SetAddModalInput(
                        stringBuilder
                            .ToString());

                _refreshDisplay();
            }
        }

        _tuiState
            .CloseAddModal();

        _refreshDisplay();

        if (keyAfterEscape is { } key)
        {
            return await HandleKeyAsync(
                key,
                cancellationToken);
        }

        if (!confirmed)
        {
            return true;
        }

        var typedRoot
            = stringBuilder
                .ToString();

        if (string
            .IsNullOrWhiteSpace(
                typedRoot))
        {
            return true;
        }

        // The daemon takes absolute paths: a typed one is relative to where the TUI runs.
        var workspaceRoot
            = Path
                .GetFullPath(
                    typedRoot);

        var daemonResponse
            = await _daemonClient
                .SendAsync(
                    DaemonRequest
                        .Control(
                            DaemonOp.AddWorkspace,
                            workspaceRoot),
                    cancellationToken);

        _tuiState
            .AddEvent(
                new TuiEventEntry(
                    Op: $"add-workspace {workspaceRoot}",
                    Status: daemonResponse
                        .Status,
                    Summary: BuildAddSummary(
                        daemonResponse),
                    Timestamp: DateTimeOffset.UtcNow));

        return true;
    }

    // Escape followed at once by a key: Alt set, a printable character.
    private static bool IsEscapePrefixed(
        ConsoleKeyInfo keyInfo)
        => keyInfo
            .Modifiers
            .HasFlag(
                ConsoleModifiers.Alt)
            && keyInfo.KeyChar != '\0'
            && !char
                .IsControl(
                    keyInfo
                        .KeyChar);

    private static string BuildAddSummary(
        DaemonResponse daemonResponse)
    {
        if (daemonResponse.Status == DaemonStatus.Errored)
        {
            return daemonResponse
                .Error
                ?? UnknownError;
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

    private Task HandleRemoveAsync(
        CancellationToken cancellationToken)
        => SendForSelectedWorkspaceAsync(
            DaemonOp.RemoveWorkspace,
            BuildRemoveSummary,
            cancellationToken);

    private static string BuildRemoveSummary(
        DaemonResponse daemonResponse)
    {
        if (daemonResponse.Status == DaemonStatus.Errored)
        {
            return daemonResponse
                .Error
                ?? UnknownError;
        }

        return $"deferred={daemonResponse.Deferred ?? false}";
    }

    private Task HandleReloadAsync(
        CancellationToken cancellationToken)
        => SendForSelectedWorkspaceAsync(
            DaemonOp.Reload,
            daemonResponse => daemonResponse.Error ?? "",
            cancellationToken);

    // Sends op for the selected session's workspace and logs the outcome under "op root";
    // with no session selected the event says so instead.
    private async Task SendForSelectedWorkspaceAsync(
        string op,
        Func<DaemonResponse, string> summarize,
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
                        Op: op,
                        Status: "skipped",
                        Summary: "no session selected",
                        Timestamp: DateTimeOffset.UtcNow));

            return;
        }

        var daemonResponse
            = await _daemonClient
                .SendAsync(
                    DaemonRequest
                        .Control(
                            op,
                            workspaceRoot),
                    cancellationToken);

        _tuiState
            .AddEvent(
                new TuiEventEntry(
                    Op: $"{op} {workspaceRoot}",
                    Status: daemonResponse
                        .Status,
                    Summary: summarize(
                        daemonResponse),
                    Timestamp: DateTimeOffset.UtcNow));
    }
}
