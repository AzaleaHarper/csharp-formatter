using Csf.Daemon;
using Spectre.Console;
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
    public static SpectreLayout BuildLayout(
        TuiSnapshot snapshot)
    {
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
                                    12)),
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
                BuildSessionsTable(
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
                "[red]csf daemon — DISCONNECTED, retrying…[/]");
        }

        var sessionCount
            = snapshot
                .Sessions
                .Count;

        List<string> headerParts
            = new()
            {
                "csf daemon",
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
            headerParts
                .Add(
                    $"verify {snapshot.VerifyMismatches ?? 0}/{verifySampled}");
        }

        return new Markup(
            string.Join(
                " · ",
                headerParts));
    }

    private static Table BuildSessionsTable(
        TuiSnapshot snapshot)
    {
        var table
            = new Table()
                .Border(
                    TableBorder.Minimal)
                .Expand();

        table
            .AddColumn(
                " ");

        table
            .AddColumn(
                "Workspace");

        table
            .AddColumn(
                "Loaded");

        table
            .AddColumn(
                "Files");

        table
            .AddColumn(
                "Leases");

        table
            .AddColumn(
                "Idle");

        table
            .AddColumn(
                "Marked");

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

            var selectionMarker
                = i == snapshot.SelectionIndex
                    ? ">"
                    : " ";

            table
                .AddRow(
                    selectionMarker,
                    workspaceSessionInfo
                        .WorkspaceRoot,
                    workspaceSessionInfo.LoadedAt ?? "",
                    workspaceSessionInfo
                        .TrackedFileCount
                        .ToString(),
                    workspaceSessionInfo
                        .LeaseCount
                        .ToString(),
                    FormatIdle(
                        workspaceSessionInfo
                            .LastAcquiredAt),
                    workspaceSessionInfo
                        .MarkedForEviction
                        ? "marked"
                        : "");
        }

        return table;
    }

    private static Panel BuildEventLogPanel(
        TuiSnapshot snapshot)
    {
        if (snapshot.EventLog.Count == 0)
        {
            return new Panel(
                new Markup(
                    "[grey](no events yet)[/]"))
                .Header(
                    "Event log");
        }

        var lines
            = snapshot
                .EventLog
                .Reverse()
                .Select(entry => $"{entry.Timestamp.ToLocalTime():HH:mm:ss}  {entry.Op, -22} {entry.Status, -8} {entry.Summary}");

        return new Panel(
            new Markup(
                Markup.Escape(
                    string.Join(
                        "\n",
                        lines))))
            .Header(
                "Event log");
    }

    private static Markup BuildKeyHints(
        TuiSnapshot snapshot)
    {
        if (snapshot.HelpVisible)
        {
            return new Markup(
                """[grey]j/k select · g/G top/bot · a add · d remove · r reload · ? toggle help · q quit[/]""");
        }

        return new Markup(
            """[grey][[j/k]]select [[a]]add [[d]]remove [[r]]reload [[g/G]]top/bot [[?]]help [[q]]quit[/]""");
    }

    private static string FormatIdle(
        string? lastAcquiredAt)
    {
        if (lastAcquiredAt is null
            || !DateTimeOffset.TryParse(lastAcquiredAt, out var lastAcquired))
        {
            return "-";
        }

        var idle
            = DateTimeOffset.UtcNow - lastAcquired;

        if (idle < TimeSpan.Zero)
        {
            idle
                = TimeSpan.Zero;
        }

        return $"{(int)idle
            .TotalMinutes}m {idle
            .Seconds}s";
    }
}
