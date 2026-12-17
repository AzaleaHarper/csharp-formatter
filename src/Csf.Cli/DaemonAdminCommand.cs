using Csf.Daemon;

namespace Csf.Cli;

/// <summary>
/// <c>csf daemon --add-workspace &lt;root&gt;</c> and <c>--remove-workspace &lt;root&gt;</c>:
/// the matching op against the global daemon, spawned when needed, answered as a one-row
/// table or the raw response (<c>--json</c>).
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
        if (await DaemonAutoSpawn
                .ConnectReportingAsync(
                    cancellationToken) is not { } daemonClient)
        {
            return 1;
        }

        DaemonRequest daemonRequest
            = new(
                Op: op,
                Workspace: workspaceRoot);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    daemonRequest,
                    cancellationToken);

        if (DaemonReturnedError(
            daemonResponse))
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
