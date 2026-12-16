using Spectre.Console;
using Spectre.Console.Rendering;
using SpectreLayout = Spectre.Console.Layout;

namespace Csf.Cli;

/// <summary>
/// Pure projection of <see cref="TuiSnapshot"/> into a Spectre.Console
/// <see cref="SpectreLayout"/>. No I/O, no mutation. The renderer never reads
/// or writes <see cref="TuiState"/> directly — callers pass an immutable
/// snapshot.
/// </summary>
internal static class TuiRenderer
{
    // The event log takes what the header and key-hint lines and the sessions table (at
    // least SessionsRows: its header, the rule under it and four sessions) leave, up to
    // its full size.
    private const int EventLogRows
        = 12;

    /// <summary>
    /// The fewest rows that show the header, the sessions table with a few rows, a
    /// three-row event log and the key hints.
    /// </summary>
    public const int MinimumHeight
        = 11;

    private const int SessionsRows
        = 6;

    /// <summary>
    /// Lays the screen out for a terminal <paramref name="height"/> rows tall. The event log
    /// shrinks first (12 rows down to 3), so the header and the sessions table stay on
    /// screen down to <see cref="MinimumHeight"/> rows; a smaller terminal gets one line
    /// saying what it needs instead of a clipped layout without header or table.
    /// </summary>
    public static SpectreLayout BuildLayout(
        TuiSnapshot snapshot,
        int height)
    {
        if (height < MinimumHeight)
        {
            return new SpectreLayout(
                "Root")
                .Update(
                    new Markup(
                        TuiTheme
                            .Themed(
                                TuiTheme.Warning,
                                $"csf tui: the terminal has {height} rows, {MinimumHeight} are needed. [[q]] quits.")));
        }

        var eventLogRows
            = Math
                .Clamp(
                    height - 2 - SessionsRows,
                    3,
                    EventLogRows);

        var layout
            = new SpectreLayout(
                "Root")
                .SplitRows(
                    new SpectreLayout(
                        "Header")
                        .Size(
                            1),
                    new SpectreLayout(
                        "Body")
                        .SplitRows(
                            new SpectreLayout(
                                "Sessions"),
                            new SpectreLayout(
                                "EventLog")
                                .Size(
                                    eventLogRows)),
                    new SpectreLayout(
                        "Keys")
                        .Size(
                            1));

        layout["Header"]
            .Update(
                BuildHeader(
                    snapshot));

        layout["Sessions"]
            .Update(
                snapshot
                    .AddModalVisible
                    ? (IRenderable)BuildAddModalPanel(
                        snapshot)
                    : (IRenderable)BuildSessionsTable(
                        snapshot));

        layout["EventLog"]
            .Update(
                BuildEventLogPanel(
                    snapshot));

        layout["Keys"]
            .Update(
                BuildKeyHints(
                    snapshot));

        return layout;
    }

    private static Markup BuildHeader(
        TuiSnapshot snapshot)
    {
        if (snapshot.Disconnected)
        {
            return new Markup(
                TuiTheme
                    .Themed(
                        TuiTheme.Error,
                        "csf daemon — DISCONNECTED, retrying…"));
        }

        var sessionCount
            = snapshot
                .Sessions
                .Count;

        List<string> headerParts
            = new()
            {
                TuiTheme
                    .Themed(
                        TuiTheme.Accent,
                        "csf daemon"),
                $"{sessionCount} sessions",
            };

        if (snapshot
                .Evictions is { } evictions)
        {
            headerParts
                .Add(
                    $"{evictions} evictions");
        }

        if (snapshot.VerifySampled is { } verifySampled
            && verifySampled > 0)
        {
            var verifyMismatches
                = snapshot
                    .VerifyMismatches
                    ?? 0;

            var color
                = verifyMismatches > 0
                    ? TuiTheme.Warning
                    : TuiTheme.Dim;

            headerParts
                .Add(
                    TuiTheme
                        .Themed(
                            color,
                            $"verify {verifyMismatches}/{verifySampled}"));
        }

        return new Markup(
            string
                .Join(
                    $" {TuiTheme
                        .Themed(
                            TuiTheme.Dim,
                            "·")} ",
                    headerParts));
    }

    private static Panel BuildAddModalPanel(
        TuiSnapshot snapshot)
    {
        var prompt
            = $"{TuiTheme
                .Themed(
                    TuiTheme.Foreground,
                    "Workspace root:")}";

        var inputLine
            = $"{TuiTheme
                .Themed(
                    TuiTheme.Highlight,
                    Markup
                        .Escape(
                            snapshot.AddModalInput))}{TuiTheme
                .Themed(
                    TuiTheme.Accent,
                    "█")}";

        var hint
            = TuiTheme
                .Themed(
                    TuiTheme.Dim,
                    "[[Enter]] add  [[Esc]] cancel");

        Markup markup
            = new(
                $"{prompt}\n{inputLine}\n\n{hint}");

        return new Panel(
            markup)
            .Header(
                "Add workspace")
            .BorderColor(
                TuiTheme.TableBorder);
    }

    private static Table BuildSessionsTable(
        TuiSnapshot snapshot)
    {
        var table
            = new Table()
                .Border(
                    TableBorder.Minimal)
                .BorderColor(
                    TuiTheme.TableBorder)
                .Expand();

        table
            .AddColumn(
                " ");

        table
            .AddColumn(
                TuiTheme
                    .Themed(
                        TuiTheme.TableHeader,
                        "Workspace"));

        table
            .AddColumn(
                TuiTheme
                    .Themed(
                        TuiTheme.TableHeader,
                        "Loaded"));

        table
            .AddColumn(
                TuiTheme
                    .Themed(
                        TuiTheme.TableHeader,
                        "Files"));

        table
            .AddColumn(
                TuiTheme
                    .Themed(
                        TuiTheme.TableHeader,
                        "Leases"));

        table
            .AddColumn(
                TuiTheme
                    .Themed(
                        TuiTheme.TableHeader,
                        "Idle"));

        table
            .AddColumn(
                TuiTheme
                    .Themed(
                        TuiTheme.TableHeader,
                        "Marked"));

        if (snapshot.Sessions.Count == 0)
        {
            table
                .AddRow(
                    "",
                    "(no warm sessions)",
                    "",
                    "",
                    "",
                    "",
                    "");

            return table;
        }

        for (
            var i = 0;
            i < snapshot.Sessions.Count;
            i++)
        {
            var workspaceSessionInfo
                = snapshot
                    .Sessions[i];

            var isSelected
                = i == snapshot.SelectionIndex;

            var selectionMarker
                = isSelected
                    ? TuiTheme
                        .Themed(
                            TuiTheme.Accent,
                            ">")
                    : " ";

            var workspaceCell
                = isSelected
                    ? TuiTheme
                        .Themed(
                            TuiTheme.Highlight,
                            Markup
                                .Escape(
                                    workspaceSessionInfo.WorkspaceRoot))
                    : Markup
                        .Escape(
                            workspaceSessionInfo.WorkspaceRoot);

            var markedCell
                = workspaceSessionInfo
                    .MarkedForEviction
                    ? TuiTheme
                        .Themed(
                            TuiTheme.Marker,
                            "marked")
                    : "";

            table
                .AddRow(
                    selectionMarker,
                    workspaceCell,
                    Markup
                        .Escape(
                            workspaceSessionInfo.LoadedAt ?? ""),
                    workspaceSessionInfo
                        .TrackedFileCount
                        .ToString(),
                    workspaceSessionInfo
                        .LeaseCount
                        .ToString(),
                    FormatIdle(
                        workspaceSessionInfo.LastAcquiredAt),
                    markedCell);
        }

        return table;
    }

    private static string FormatIdle(
        string? lastAcquiredAt)
    {
        if (lastAcquiredAt is null
            || !DateTimeOffset
                .TryParse(
                    lastAcquiredAt,
                    out var lastAcquired))
        {
            return "-";
        }

        var timeSpan
            = DateTimeOffset.UtcNow - lastAcquired;

        if (timeSpan < TimeSpan.Zero)
        {
            timeSpan
                = TimeSpan.Zero;
        }

        return $"{(int)timeSpan
            .TotalMinutes}m {timeSpan
            .Seconds}s";
    }

    private static Panel BuildEventLogPanel(
        TuiSnapshot snapshot)
    {
        if (snapshot.EventLog.Count == 0)
        {
            return new Panel(
                new Markup(
                    TuiTheme
                        .Themed(
                            TuiTheme.Dim,
                            "(no events yet)")))
                .Header(
                    "Event log");
        }

        var lines
            = snapshot
                .EventLog
                .Reverse()
                .Select(
                    BuildEventLogLine);

        return new Panel(
            new Markup(
                string
                    .Join(
                        "\n",
                        lines)))
            .Header(
                "Event log");
    }

    private static string BuildEventLogLine(
        TuiEventEntry entry)
    {
        var timestamp
            = TuiTheme
                .Themed(
                    TuiTheme.Dim,
                    entry
                        .Timestamp
                        .ToLocalTime()
                        .ToString(
                            "HH:mm:ss"));

        var op
            = Markup
                .Escape(
                    entry
                        .Op
                        .PadRight(
                            22));

        var color
            = StatusColor(
                entry.Status);

        var status
            = TuiTheme
                .Themed(
                    color,
                    Markup
                        .Escape(
                            entry
                                .Status
                                .PadRight(
                                    8)));

        var summary
            = Markup
                .Escape(
                    entry.Summary);

        return $"{timestamp}  {op} {status} {summary}";
    }

    private static Color StatusColor(
        string status)
        => status switch
        {
            "errored" => TuiTheme.Error,
            "ok" => TuiTheme.Success,
            "skipped" => TuiTheme.Warning,
            _ => TuiTheme.Dim,
        };

    private static Markup BuildKeyHints(
        TuiSnapshot snapshot)
    {
        if (snapshot.HelpVisible)
        {
            return new Markup(
                TuiTheme
                    .Themed(
                        TuiTheme.Dim,
                        """j/k select · g/G top/bot · a add · d remove · r reload · ? toggle help · q quit"""));
        }

        return new Markup(
            TuiTheme
                .Themed(
                    TuiTheme.Dim,
                    """[[j/k]]select [[a]]add [[d]]remove [[r]]reload [[g/G]]top/bot [[?]]help [[q]]quit"""));
    }
}
