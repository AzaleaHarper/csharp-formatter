using Csf.Daemon;

namespace Csf.Cli;

/// <summary>
/// Composition root for <c>csf daemon --status</c> (#207 M3 slice 3, IDLE column
/// added in M4 slice 2). Connects to the global daemon socket (auto-spawning a
/// daemon when one is not already listening), sends <see cref="DaemonOp.ListSessions"/>,
/// and writes a tab-separated table — or, when <c>emitJson</c> is set, the raw
/// protocol response — to stdout. Returns <c>0</c> on success; <c>1</c> when the
/// daemon cannot be reached, when auto-spawn fails, or when the daemon reports an
/// error response.
/// </summary>
public static class DaemonStatusCommand
{
    public static async Task<int> RunAsync(
        bool emitJson,
        CancellationToken cancellationToken)
    {
        DaemonClient daemonClient;

        try
        {
            daemonClient
                = await DaemonAutoSpawn.TryConnectOrSpawnAsync(
                    cancellationToken: cancellationToken,
                    csfExecutablePath: ResolveSelfExecutablePath());
        }
        catch (InvalidOperationException ex)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"csf: daemon not running and auto-spawn failed: {ex
                        .Message}");

            return 1;
        }

        DaemonRequest daemonRequest
            = new(
                Check: false,
                Op: DaemonOp.ListSessions,
                Path: null,
                Workspace: null);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    daemonRequest,
                    cancellationToken);

        if (DaemonReturnedError(daemonResponse))
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"csf: daemon error: {daemonResponse
                        .Error ?? "(no error message)"}");

            return 1;
        }

        if (emitJson)
        {
            WriteJsonResponse(
                daemonResponse);
        }
        else
        {
            WriteSessionTable(
                daemonResponse);
        }

        return 0;
    }

    // Predicate for control-flow extraction (rule 2). An empty pool returns
    // status=ok with sessions=[], which is the happy "no warm sessions" path —
    // we only fail when the daemon itself signals errored.
    private static bool DaemonReturnedError(
        DaemonResponse daemonResponse)
        => daemonResponse.Status == DaemonStatus.Errored;

    // Environment.ProcessPath is the absolute path of the currently running
    // executable (e.g. ~/.dotnet/tools/csf or the AOT-published csf binary).
    // When csf is invoked as `csf daemon --status`, spawning the same binary
    // with `daemon` produces a daemon that matches the caller's version — no
    // PATH lookup, no version drift between client and server.
    private static string ResolveSelfExecutablePath()
        => Environment
            .ProcessPath
            ?? throw new InvalidOperationException(
                "Could not resolve the running csf executable path (Environment.ProcessPath is null).");

    private static void WriteJsonResponse(
        DaemonResponse daemonResponse)
        => Console
            .Out
            .WriteLine(
                DaemonSerializer.SerializeResponse(
                    daemonResponse));

    private static void WriteSessionTable(
        DaemonResponse daemonResponse)
    {
        var sessions
            = daemonResponse.Sessions ?? [];

        if (sessions.Length == 0)
        {
            Console
                .Out
                .WriteLine(
                    "(no warm sessions)");

            return;
        }

        // Column widths chosen to fit a typical terminal: workspace path
        // gets 38 chars, loadedAt gets 28 (ISO-8601 with millis is 24), the
        // int columns are right-aligned for scan-ability, and IDLE shows
        // "Nm Ns" since the most-recent session acquisition (#207 M4 slice 2).
        Console
            .Out
            .WriteLine(
                "WORKSPACE                              LOADED                       FILES   LEASES   IDLE        MARKED");

        foreach (var workspaceSessionInfo in sessions)
        {
            WriteSessionRow(
                workspaceSessionInfo);
        }
    }

    // Renders LastAcquiredAt (ISO-8601 wire string) as elapsed "Nm Ns" since now.
    // Returns "-" when the wire field is missing or unparseable; clamps negative
    // deltas (clock skew) to zero rather than printing a confusing negative value.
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

        return $"{(int)idle.TotalMinutes}m {idle.Seconds}s";
    }

    private static void WriteSessionRow(
        WorkspaceSessionInfo workspaceSessionInfo)
        => Console
            .Out
            .WriteLine(
                $"{workspaceSessionInfo.WorkspaceRoot,-38} "
                + $"{workspaceSessionInfo.LoadedAt ?? "",-28} "
                + $"{workspaceSessionInfo.TrackedFileCount,7}  "
                + $"{workspaceSessionInfo.LeaseCount,7}   "
                + $"{FormatIdle(workspaceSessionInfo.LastAcquiredAt),-10}  "
                + $"{(workspaceSessionInfo.MarkedForEviction ? "marked" : "")}");
}
