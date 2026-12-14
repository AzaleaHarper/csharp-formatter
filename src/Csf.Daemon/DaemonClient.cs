using Csf.Daemon.Transport;

namespace Csf.Daemon;

/// <summary>
/// A thin client that connects to the daemon endpoint, sends a single request,
/// and reads a single response. Surfaces connect-failure cleanly as an errored
/// response rather than throwing so callers can handle degraded operation.
/// The connection is obtained from an injectable <see cref="IDaemonConnector"/>,
/// so the same client drives either the Unix-socket or the named-pipe transport.
/// </summary>
public sealed class DaemonClient
{
    private string _socketPath;

    private IDaemonTransportFactory _transportFactory;

    private DaemonClient()
    {
        _socketPath
            = string.Empty;

        _transportFactory
            = new UnixSocketDaemonTransportFactory();
    }

    /// <summary>
    /// Returns a client that targets an explicit endpoint instead of deriving one
    /// from a workspace root. Used by the multi-workspace daemon client (#207 M1) —
    /// the client targets <see cref="GlobalSocketPath.Resolve"/> — and by unit tests
    /// that bind a server to an arbitrary endpoint. <paramref name="transportFactory"/>
    /// is optional; the default Unix-socket factory preserves the original behavior,
    /// while tests pass the named-pipe factory to drive the Windows transport.
    /// </summary>
    public static DaemonClient FromExplicitPath(
        string socketPath,
        IDaemonTransportFactory? transportFactory = null)
    {
        DaemonClient daemonClient
            = new();

        daemonClient
            ._socketPath
            = socketPath;

        daemonClient
            ._transportFactory
            = transportFactory
                ?? new UnixSocketDaemonTransportFactory();

        return daemonClient;
    }

    /// <summary>
    /// Sends an <c>op:"run"</c> request and writes what the run writes to
    /// <paramref name="error"/> and <paramref name="output"/> as it arrives. The result says
    /// how the run ended: <see cref="DaemonRunOutcome.Completed"/> with its exit code, or
    /// <see cref="DaemonRunOutcome.Busy"/> or <see cref="DaemonRunOutcome.NotStarted"/>
    /// when nothing of it was done, or <see cref="DaemonRunOutcome.Interrupted"/> when the
    /// daemon took it on and stopped before it ended.
    /// </summary>
    public async Task<DaemonRunResult> RunAsync(
        DaemonRequest daemonRequest,
        TextWriter error,
        TextWriter output,
        CancellationToken cancellationToken = default)
    {
        var started
            = false;

        try
        {
            var iDaemonConnector
                = _transportFactory
                    .CreateConnector(
                        _socketPath);

            await using var stream
                = await iDaemonConnector
                    .ConnectAsync(
                        cancellationToken);

            using StreamReader streamReader
                = new(
                    stream,
                    leaveOpen: true);

            await using StreamWriter streamWriter
                = new(
                    stream,
                    leaveOpen: true)
                {
                    AutoFlush = true,
                    NewLine = "\n",
                };

            await streamWriter
                .WriteLineAsync(
                    DaemonSerializer
                        .SerializeRequest(
                            daemonRequest));

            while (await streamReader
                    .ReadLineAsync(
                        cancellationToken) is { } line)
            {
                var response
                    = DaemonSerializer
                        .DeserializeResponse(
                            line);

                switch (response?.Status)
                {
                    case DaemonStatus.Started:
                    {
                        started
                            = true;

                        break;
                    }
                    // Output and the exit code come only after `started`; either one means
                    // that the run has begun, should a server send it first all the same.
                    case DaemonStatus.Output:
                    {
                        started
                            = true;

                        await (response.Stream == DaemonStreamName.Error
                            ? error
                            : output)
                            .WriteAsync(
                                response
                                    .Text
                                    .AsMemory(),
                                cancellationToken);

                        break;
                    }
                    case DaemonStatus.Ok when response.ExitCode is { } exitCode:
                    {
                        return new DaemonRunResult(
                            Error: null,
                            ExitCode: exitCode,
                            Outcome: DaemonRunOutcome.Completed);
                    }
                    case DaemonStatus.Busy when !started:
                    {
                        return new DaemonRunResult(
                            Error: null,
                            ExitCode: 0,
                            Outcome: DaemonRunOutcome.Busy);
                    }
                    case DaemonStatus.Errored:
                    {
                        return Unfinished(
                            response.Error,
                            started);
                    }
                    default:
                    {
                        return Unfinished(
                            $"daemon returned an unexpected response: {line}",
                            started);
                    }
                }
            }

            return Unfinished(
                "the daemon closed the connection",
                started);
        }
        catch (Exception exception)
        when (exception is not OperationCanceledException)
        {
            return Unfinished(
                exception.Message,
                started);
        }
    }

    private static DaemonRunResult Unfinished(
        string? error,
        bool started)
        => new(
            Error: error,
            ExitCode: 0,
            Outcome: started
                ? DaemonRunOutcome.Interrupted
                : DaemonRunOutcome.NotStarted);

    /// <summary>
    /// Sends <paramref name="daemonRequest"/> to the daemon and returns the response.
    /// Returns an errored response (with an explanation in <c>Error</c>) when the
    /// connection fails, so callers can decide whether to fall back or report. A
    /// failed connect — a Unix <see cref="System.Net.Sockets.SocketException"/> or a
    /// named-pipe <see cref="TimeoutException"/> — both surface as the same errored
    /// response, which is the transport-agnostic "no daemon" signal the auto-spawn
    /// path keys off.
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
        catch (Exception ex)
        {
            // Every failure — a connect refusal (Unix SocketException / named-pipe
            // TimeoutException), a mid-flight cancellation, or a malformed read —
            // becomes an errored response rather than propagating. DaemonAutoSpawn
            // relies on this: it re-checks the token itself before spawning so a
            // cancelled ping does not leave an orphaned daemon.
            return ConnectFailedResponse(
                ex.Message);
        }
    }

    private async Task<DaemonResponse> ConnectAndSendAsync(
        DaemonRequest daemonRequest,
        CancellationToken cancellationToken)
    {
        var iDaemonConnector
            = _transportFactory
                .CreateConnector(
                    _socketPath);

        await using var stream
            = await iDaemonConnector
                .ConnectAsync(
                    cancellationToken);

        using StreamReader streamReader
            = new(
                stream,
                leaveOpen: true);

        await using StreamWriter streamWriter
            = new(
                stream,
                leaveOpen: true)
            {
                AutoFlush = true,
                NewLine = "\n",
            };

        await streamWriter
            .WriteLineAsync(
                DaemonSerializer
                    .SerializeRequest(
                        daemonRequest));

        var responseLine
            = await streamReader
                .ReadLineAsync(
                    cancellationToken);

        return DaemonSerializer
            .DeserializeResponse(
                responseLine)
            ?? MalformedResponseError(
                responseLine);
    }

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
}
