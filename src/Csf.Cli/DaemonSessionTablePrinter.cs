using Csf.Daemon;

namespace Csf.Cli;

/// <summary>
/// Shared formatter for the per-session table that both
/// <see cref="DaemonStatusCommand"/> and <see cref="DaemonAdminCommand"/> emit.
/// Holds the column header, the per-row writer, and the elapsed-idle formatter.
/// </summary>
public static class DaemonSessionTablePrinter
{
    // Built with the row's own widths and gaps so a label always starts where its column
    // does; a hand-spaced literal had IDLE and MARKED two columns left of their fields.
    public static readonly string Header
        = $"{"WORKSPACE", -38} {"LOADED", -28} {"FILES", -7}  {"LEASES", -7}   {"IDLE", -10}  MARKED";

    /// <summary>
    /// Writes one session row to <paramref name="textWriter"/>. Used directly by
    /// <see cref="DaemonAdminCommand"/>'s single-row responses for add/remove.
    /// </summary>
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

    // Renders LastAcquiredAt (ISO-8601 wire string) as elapsed "Nm Ns" since now.
    // Returns "-" when the wire field is missing or unparseable; clamps negative
    // deltas (clock skew) to zero rather than printing a confusing negative value.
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

    /// <summary>
    /// Writes the header then one row per session to <paramref name="textWriter"/>.
    /// Emits <c>(no warm sessions)</c> when the input is empty.
    /// </summary>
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
