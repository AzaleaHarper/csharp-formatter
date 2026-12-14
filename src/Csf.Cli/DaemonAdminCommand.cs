using Csf.Daemon;

namespace Csf.Cli;

/// <summary>
/// Composition root for <c>csf daemon --add-workspace &lt;root&gt;</c> and
/// <c>csf daemon --remove-workspace &lt;root&gt;</c>. Connects to the global
/// daemon socket (auto-spawning when needed), sends the matching op, and prints
/// either a single-row table (default) or the raw protocol response
/// (<c>--json</c>) to stdout. Returns <c>0</c> on success, <c>1</c> on errored
/// response or unreachable daemon.
/// </summary>
public static class DaemonAdminCommand
{
    // The daemon takes absolute paths: it serves clients in any folder.
    public static Task<int> AddWorkspaceAsync(
        bool emitJson,
        string workspaceRoot,
        CancellationToken cancellationToken)
        => RunAdminOpAsync(
            cancellationToken: cancellationToken,
            emitJson: emitJson,
            op: DaemonOp.AddWorkspace,
            successTextLine: $"csf daemon: added workspace {Path.GetFullPath(workspaceRoot)}",
            workspaceRoot: Path
                .GetFullPath(
                    workspaceRoot));

    public static Task<int> RemoveWorkspaceAsync(
        bool emitJson,
        string workspaceRoot,
        CancellationToken cancellationToken)
        => RunAdminOpAsync(
            cancellationToken: cancellationToken,
            emitJson: emitJson,
            op: DaemonOp.RemoveWorkspace,
            successTextLine: $"csf daemon: removed workspace {Path.GetFullPath(workspaceRoot)}",
            workspaceRoot: Path
                .GetFullPath(
                    workspaceRoot));

    private static async Task<int> RunAdminOpAsync(
        bool emitJson,
        string op,
        string successTextLine,
        string workspaceRoot,
        CancellationToken cancellationToken)
    {
        DaemonClient daemonClient;

        try
        {
            daemonClient
                = await DaemonAutoSpawn
                    .TryConnectOrSpawnAsync(
                        cancellationToken: cancellationToken,
                        csfExecutablePath: DaemonAutoSpawn.ResolveSelfExecutablePath());
        }
        catch (InvalidOperationException exception)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"csf: daemon not running and auto-spawn failed: {exception
                        .Message}",
                    cancellationToken);

            return 1;
        }

        DaemonRequest daemonRequest
            = new(
                Check: false,
                Op: op,
                Path: null,
                Workspace: workspaceRoot);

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
                    $"csf: daemon error: {daemonResponse.Error ?? "(no error message)"}",
                    cancellationToken);

            return 1;
        }

        if (emitJson)
        {
            Console
                .Out
                .WriteLine(
                    DaemonSerializer
                        .SerializeResponse(
                            daemonResponse));

            return 0;
        }

        PrintTextResponse(
            daemonResponse,
            successTextLine);

        return 0;
    }

    private static bool DaemonReturnedError(
        DaemonResponse daemonResponse)
        => daemonResponse.Status == DaemonStatus.Errored;

    private static void PrintTextResponse(
        DaemonResponse daemonResponse,
        string successTextLine)
    {
        if (daemonResponse
                .Deferred is true)
        {
            Console
                .Out
                .WriteLine(
                    $"{successTextLine} (marked for eviction; will dispose when in-flight requests release)");
        }
        else
        {
            Console
                .Out
                .WriteLine(
                    successTextLine);
        }

        var sessions
            = daemonResponse
                .Sessions
                ?? Array.Empty<WorkspaceSessionInfo>();

        if (sessions.Length == 0)
        {
            return;
        }

        Console
            .Out
            .WriteLine(
                DaemonSessionTablePrinter.Header);

        foreach (var workspaceSessionInfo in sessions)
        {
            DaemonSessionTablePrinter
                .PrintRow(
                    Console.Out,
                    workspaceSessionInfo);
        }
    }
}
