using Csf.Daemon;
using Csf.Daemon.Transport;

namespace Csf.Cli;

/// <summary>
/// <c>csf daemon --status</c>: the running daemon's workspace sessions. It starts no daemon:
/// a status that spawned one reported a daemon running whenever it was asked, and left that
/// daemon behind. With no daemon it says so and exits 0; <c>--json</c> prints an empty
/// session list, so a script reads the same shape either way. The table ends with the path
/// of the server's log file, where an auto-started server writes what it says outside a run.
/// </summary>
public static class DaemonStatusCommand
{
    public static async Task<int> RunAsync(
        bool emitJson,
        CancellationToken cancellationToken,
        string? socketPath = null)
    {
        var endpoint
            = socketPath
                ?? GlobalEndpoint.Current;

        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    socketPath: endpoint,
                    transportFactory: DaemonTransport.Default);

        var daemonRequest
            = DaemonRequest
                .Control(
                    DaemonOp.ListSessions);

        var contact
            = await daemonClient
                .ContactAsync(
                    daemonRequest,
                    cancellationToken);

        if (contact
            .TimedOut)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"csf: daemon unavailable: {DaemonUnresponsive.Describe(endpoint, contact.Response.Error)}",
                    cancellationToken);

            return 1;
        }

        if (contact
            .Unreachable)
        {
            await Console
                .Error
                .WriteLineAsync(
                    "csf daemon: no daemon running",
                    cancellationToken);

            if (emitJson)
            {
                WriteJsonResponse(
                    NoSessionsResponse());
            }

            return 0;
        }

        var daemonResponse
            = contact
                .Response;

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
            WriteJsonResponse(
                daemonResponse);
        }
        else
        {
            DaemonSessionTablePrinter
                .PrintTable(
                    daemonResponse
                        .Sessions
                        ?? Array.Empty<WorkspaceSessionInfo>(),
                    Console.Out);

            // A session holds a solution's compilations: the heap says what they cost.
            if (daemonResponse
                    .MemoryBytes is { } memoryBytes)
            {
                Console
                    .Out
                    .WriteLine(
                        $"managed memory: {memoryBytes / (1024 * 1024)} MiB");
            }

            Console
                .Out
                .WriteLine();

            Console
                .Out
                .WriteLine(
                    $"log: {DaemonLogFile.PathFor(endpoint)}");
        }

        return 0;
    }

    private static void WriteJsonResponse(
        DaemonResponse daemonResponse)
        => Console
            .Out
            .WriteLine(
                DaemonSerializer
                    .SerializeResponse(
                        daemonResponse));

    // What a daemon with no sessions answers, for --json with no daemon at all.
    private static DaemonResponse NoSessionsResponse()
        => new(
            Deferred: null,
            Error: null,
            Evictions: null,
            Files: null,
            Identity: null,
            LoadedAt: null,
            MaxSessions: null,
            Sessions: Array.Empty<WorkspaceSessionInfo>(),
            Status: DaemonStatus.Ok,
            Text: null,
            Workspace: null);

    // An empty pool returns status=ok with sessions=[], the happy "no warm sessions" path;
    // only the daemon's own errored status is a failure.
    private static bool DaemonReturnedError(
        DaemonResponse daemonResponse)
        => daemonResponse.Status == DaemonStatus.Errored;
}
