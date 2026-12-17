using Csf.Daemon;

namespace Csf.Cli;

/// <summary>
/// The per-session table <see cref="DaemonStatusCommand"/> and
/// <see cref="DaemonAdminCommand"/> print.
/// </summary>
public static class DaemonSessionTablePrinter
{
    // Built with the row's own widths and gaps so a label always starts where its column
    // does; a hand-spaced literal had IDLE and MARKED two columns left of their fields.
    public static readonly string Header
        = $"{"WORKSPACE", -38} {"LOADED", -28} {"FILES", -7}  {"LEASES", -7}   {"IDLE", -10}  MARKED";

    public static void PrintRow(
        TextWriter textWriter,
        WorkspaceSessionInfo workspaceSessionInfo)
        => textWriter
            .WriteLine(
                $"{workspaceSessionInfo.WorkspaceRoot, -38} "
                    + $"{workspaceSessionInfo.LoadedAt ?? "", -28} "
                    + $"{workspaceSessionInfo.TrackedFileCount, 7}  "
                    + $"{workspaceSessionInfo.LeaseCount, 7}   "
                    + $"{FormatIdle(workspaceSessionInfo.LastAcquiredAt), -10}  "
                    + $"{(workspaceSessionInfo.MarkedForEviction ? "marked" : "")}");

    // Idle time as "Nm Ns" since LastAcquiredAt; "-" when the field is missing or
    // unparseable, and zero rather than negative under clock skew.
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

    /// <summary>The header and one row per session, or <c>(no warm sessions)</c>.</summary>
    public static void PrintTable(
        IReadOnlyList<WorkspaceSessionInfo> sessions,
        TextWriter textWriter)
    {
        if (sessions.Count == 0)
        {
            textWriter
                .WriteLine(
                    "(no warm sessions)");

            return;
        }

        textWriter
            .WriteLine(
                Header);

        foreach (var workspaceSessionInfo in sessions)
        {
            PrintRow(
                textWriter,
                workspaceSessionInfo);
        }
    }
}
