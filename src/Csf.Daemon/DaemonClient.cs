using System.Net.Sockets;

namespace Csf.Daemon;

/// <summary>
/// A thin client that connects to the daemon socket, sends a single request,
/// and reads a single response. Surfaces connect-failure cleanly as an errored
/// response rather than throwing so callers can handle degraded operation.
/// </summary>
public sealed class DaemonClient
{
    private string _socketPath;

    private DaemonClient()
    {
        _socketPath
            = string.Empty;
    }

    /// <summary>
    /// Initializes the client targeting the daemon for the given workspace root.
    /// The socket path is resolved via <see cref="SocketPath.For(string)"/>.
    /// </summary>
    public DaemonClient(
        string workspaceRoot)
    {
        _socketPath
            = SocketPath.For(
                workspaceRoot);
    }

    /// <summary>
    /// Returns a client that targets an explicit socket path instead of deriving
    /// one from a workspace root. Used by the multi-workspace daemon client
    /// (#207 M1) — the client targets <see cref="GlobalSocketPath.Resolve"/> —
    /// and by unit tests that bind a server to an arbitrary path.
    /// </summary>
    public static DaemonClient FromExplicitPath(
        string socketPath)
    {
        DaemonClient daemonClient
            = new();

        daemonClient
            ._socketPath
            = socketPath;

        return daemonClient;
    }

    /// <summary>
    /// Sends <paramref name="daemonRequest"/> to the daemon and returns the response.
    /// Returns an errored response (with an explanation in <c>Error</c>) when the
    /// connection fails, so callers can decide whether to fall back or report.
    /// </summary>
    public async Task<DaemonResponse> SendAsync(
        DaemonRequest daemonRequest,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await ConnectAndSendAsync(
                daemonRequest,
                cancellationToken);
        }
        catch (SocketException ex)
        {
            return ConnectFailedResponse(
                ex
                    .Message);
        }
        catch (Exception ex)
        {
            return ConnectFailedResponse(
                ex
                    .Message);
        }
    }

    private async Task<DaemonResponse> ConnectAndSendAsync(
        DaemonRequest daemonRequest,
        CancellationToken cancellationToken)
    {
        using Socket socket
            = new(
                AddressFamily.Unix,
                SocketType.Stream,
                ProtocolType.Unspecified);

        await socket
            .ConnectAsync(
                new UnixDomainSocketEndPoint(
                    _socketPath),
                cancellationToken);

        await using NetworkStream networkStream
            = new(
                socket,
                ownsSocket: false);

        using StreamReader reader
            = new(
                networkStream,
                leaveOpen: true);

        await using StreamWriter writer
            = new(
                networkStream,
                leaveOpen: true)
            {
                AutoFlush = true,
                NewLine = "\n",
            };

        await writer
            .WriteLineAsync(
                DaemonSerializer.SerializeRequest(
                    daemonRequest));

        var responseLine
            = await reader
                .ReadLineAsync(
                    cancellationToken);

        return DaemonSerializer.DeserializeResponse(responseLine) ?? MalformedResponseError(responseLine);
    }

    private static DaemonResponse ConnectFailedResponse(
        string message)
        => new(
            Deferred: null,
            EndOfLine: null,
            Error: $"daemon connect failed: {message}",
            Evictions: null,
            Files: null,
            Identity: null,
            InsertFinalNewline: null,
            LoadedAt: null,
            MaxSessions: null,
            Sessions: null,
            Status: DaemonStatus.Errored,
            Text: null,
            Utf8Bom: null,
            VerifyMismatches: null,
            VerifySampled: null,
            Workspace: null);

    private static DaemonResponse MalformedResponseError(
        string? responseLine)
        => new(
            Deferred: null,
            EndOfLine: null,
            Error: $"daemon returned malformed response: {responseLine}",
            Evictions: null,
            Files: null,
            Identity: null,
            InsertFinalNewline: null,
            LoadedAt: null,
            MaxSessions: null,
            Sessions: null,
            Status: DaemonStatus.Errored,
            Text: null,
            Utf8Bom: null,
            VerifyMismatches: null,
            VerifySampled: null,
            Workspace: null);
}
