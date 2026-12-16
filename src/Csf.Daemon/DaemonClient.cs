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
    /// <summary>
    /// How long a client waits for the daemon to accept its connection and to send its
    /// first response. A daemon that accepts and never answers once blocked every client,
    /// <c>--stop</c> included; now the wait ends and the client says so.
    /// </summary>
    public static readonly TimeSpan DefaultResponseTimeout
        = TimeSpan
            .FromSeconds(
                10);

    private TimeSpan _responseTimeout
        = DefaultResponseTimeout;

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
        TimeSpan? responseTimeout = null,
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

        daemonClient
            ._responseTimeout
            = responseTimeout
                ?? DefaultResponseTimeout;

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
            await using var stream
                = await ConnectAsync(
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

            // The first response is awaited for the response timeout; once the run has
            // begun, its output comes for as long as the run takes.
            while (await ReadResponseLineAsync(
                    started,
                    streamReader,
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
        => (await ContactAsync(
            daemonRequest,
            cancellationToken))
            .Response;

    /// <summary>
    /// <see cref="SendAsync"/>, telling apart a daemon that did not answer in time
    /// (<see cref="DaemonContact.TimedOut"/>) from one that could not be reached: the
    /// first is a daemon to report, the second an endpoint to take.
    /// </summary>
    public async Task<DaemonContact> ContactAsync(
        DaemonRequest daemonRequest,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return new DaemonContact(
                await ConnectAndSendAsync(
                    daemonRequest,
                    cancellationToken),
                TimedOut: false,
                Unreachable: false);
        }
        catch (ResponseTimedOutException responseTimedOutException)
        {
            return new DaemonContact(
                ErroredResponse(
                    responseTimedOutException.Message),
                TimedOut: true,
                Unreachable: false);
        }
        catch (Exception ex)
        {
            // Every other failure — a connect refusal (Unix SocketException / named-pipe
            // TimeoutException), a mid-flight cancellation, or a malformed read —
            // becomes an errored response rather than propagating. DaemonAutoSpawn
            // relies on this: it re-checks the token itself before spawning so a
            // cancelled ping does not leave an orphaned daemon.
            return new DaemonContact(
                ErroredResponse(
                    $"daemon connect failed: {ex.Message}"),
                TimedOut: false,
                Unreachable: true);
        }
    }

    private async Task<DaemonResponse> ConnectAndSendAsync(
        DaemonRequest daemonRequest,
        CancellationToken cancellationToken)
    {
        await using var stream
            = await ConnectAsync(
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
            = await ReadFirstLineAsync(
                streamReader,
                cancellationToken);

        return DaemonSerializer
            .DeserializeResponse(
                responseLine)
            ?? MalformedResponseError(
                responseLine);
    }

    // The connect, bounded by the response timeout.
    private async Task<Stream> ConnectAsync(
        CancellationToken cancellationToken)
    {
        using var timeout
            = CancellationTokenSource
                .CreateLinkedTokenSource(
                    cancellationToken);

        timeout
            .CancelAfter(
                _responseTimeout);

        try
        {
            return await _transportFactory
                .CreateConnector(
                    _socketPath)
                .ConnectAsync(
                    timeout.Token);
        }
        catch (OperationCanceledException)
        when (!cancellationToken.IsCancellationRequested)
        {
            throw new ResponseTimedOutException(
                DidNotAnswer());
        }
    }

    // The daemon's first line, bounded by the response timeout: a daemon that accepted the
    // connection but never writes is one that does not answer.
    private async Task<string?> ReadFirstLineAsync(
        StreamReader streamReader,
        CancellationToken cancellationToken)
    {
        using var timeout
            = CancellationTokenSource
                .CreateLinkedTokenSource(
                    cancellationToken);

        timeout
            .CancelAfter(
                _responseTimeout);

        try
        {
            return await streamReader
                .ReadLineAsync(
                    timeout.Token);
        }
        catch (OperationCanceledException)
        when (!cancellationToken.IsCancellationRequested)
        {
            throw new ResponseTimedOutException(
                DidNotAnswer());
        }
    }

    private async Task<string?> ReadResponseLineAsync(
        bool started,
        StreamReader streamReader,
        CancellationToken cancellationToken)
        => started
            ? await streamReader
                .ReadLineAsync(
                    cancellationToken)
            : await ReadFirstLineAsync(
                streamReader,
                cancellationToken);

    // The client's own timeout, apart from a transport's TimeoutException (a named pipe
    // reports a missing pipe that way), which is a connect failure.
    private sealed class ResponseTimedOutException(
        string message)
        : Exception(
            message);

    private string DidNotAnswer()
        => $"the daemon at '{_socketPath}' did not answer within {Describe(_responseTimeout)}";

    private static string Describe(
        TimeSpan timeSpan)
        => timeSpan.TotalSeconds >= 1
            ? $"{timeSpan.TotalSeconds:F0}s"
            : $"{timeSpan.TotalMilliseconds:F0}ms";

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

    private static DaemonResponse ErroredResponse(
        string error)
        => new(
            Deferred: null,
            EndOfLine: null,
            Error: error,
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

/// <summary>
/// What came of a request: the daemon's <see cref="Response"/> (an errored one when it could
/// not be reached), whether the daemon took the connection and then did not answer within
/// the client's response timeout (<see cref="TimedOut"/>), and whether no connection could
/// be made at all (<see cref="Unreachable"/>: no daemon, or a socket file nobody answers on).
/// </summary>
public sealed record DaemonContact(
    DaemonResponse Response,
    bool TimedOut,
    bool Unreachable);
