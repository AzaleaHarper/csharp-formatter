using Csf.Daemon.Transport;

namespace Csf.Daemon;

/// <summary>
/// Sends one request to the daemon over a connection from the injected transport and reads
/// the answer. A failed connect comes back as an errored response rather than an exception,
/// so a caller can fall back to running csf itself.
/// </summary>
public sealed class DaemonClient
{
    /// <summary>
    /// How long a client waits for the daemon to accept its connection and to send its
    /// first response, so a daemon that accepts and never answers cannot block every
    /// client, <c>--stop</c> included.
    /// </summary>
    public static readonly TimeSpan DefaultResponseTimeout
        = TimeSpan.FromSeconds(10);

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
    /// A client for the endpoint <paramref name="socketPath"/> names, over
    /// <paramref name="transportFactory"/> (Unix sockets when null).
    /// </summary>
    public static DaemonClient FromExplicitPath(
        string socketPath,
        TimeSpan? responseTimeout = null,
        IDaemonTransportFactory? transportFactory = null)
    {
        DaemonClient daemonClient
            = new();

        daemonClient._socketPath
            = socketPath;

        daemonClient._transportFactory
            = transportFactory ?? new UnixSocketDaemonTransportFactory();

        daemonClient._responseTimeout
            = responseTimeout ?? DefaultResponseTimeout;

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
        // Told that this client still waits, the daemon will do the run: from then on the
        // client waits for it as long as it takes.
        var agreed
            = false;

        var started
            = false;

        try
        {
            await using var stream
                = await ConnectAsync(cancellationToken);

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

            await WriteRequestAsync(
                daemonRequest,
                streamWriter,
                cancellationToken);

            // The first response is awaited for the response timeout; what follows it comes
            // for as long as the run takes.
            while (await ReadResponseLineAsync(
                agreed || started,
                streamReader,
                cancellationToken) is { } line)
            {
                var response
                    = DaemonSerializer.DeserializeResponse(line);

                switch (response?.Status)
                {
                    case DaemonStatus.Ready when !agreed && !started:
                    {
                        await WriteRequestAsync(
                            DaemonRequest.Control(DaemonOp.Go),
                            streamWriter,
                            cancellationToken);

                        agreed
                            = true;

                        break;
                    }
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
                    case DaemonStatus.Ok
                        when response.ExitCode is { } exitCode:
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
    /// Sends <paramref name="daemonRequest"/> and returns the response; an errored one when
    /// the connect fails, whichever exception the transport throws for it, which is the
    /// "no daemon" signal the auto-spawn acts on.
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
                DaemonResponse.Errored(responseTimedOutException.Message),
                TimedOut: true,
                Unreachable: false);
        }
        catch (Exception ex)
        {
            // A cancellation ends here too; DaemonAutoSpawn checks its token again before
            // spawning, so a cancelled ping does not leave an orphaned daemon.
            return new DaemonContact(
                DaemonResponse.Errored($"daemon connect failed: {ex.Message}"),
                TimedOut: false,
                Unreachable: true);
        }
    }

    private async Task<DaemonResponse> ConnectAndSendAsync(
        DaemonRequest daemonRequest,
        CancellationToken cancellationToken)
    {
        await using var stream
            = await ConnectAsync(cancellationToken);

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

        await WriteRequestAsync(
            daemonRequest,
            streamWriter,
            cancellationToken);

        var responseLine
            = await ReadFirstLineAsync(
                streamReader,
                cancellationToken);

        var daemonResponse
            = DaemonSerializer.DeserializeResponse(responseLine)
            ?? MalformedResponseError(responseLine);

        // A daemon that has started on a long request (an add-workspace's load) answers when it
        // ends: the response timeout bounds the wait for a daemon to answer at all, not for its
        // work, so the wait for the answer has no bound beyond the caller's own.
        if (daemonResponse.Status != DaemonStatus.Started)
        {
            return daemonResponse;
        }

        var answerLine
            = await streamReader.ReadLineAsync(cancellationToken);

        return answerLine is null
            ? DaemonResponse.Errored(
                $"the daemon at '{_socketPath}' stopped before it answered")
            : DaemonSerializer.DeserializeResponse(answerLine)
                ?? MalformedResponseError(answerLine);
    }

    // The connect, bounded by the response timeout.
    private async Task<Stream> ConnectAsync(
        CancellationToken cancellationToken)
    {
        using var timeout
            = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        timeout.CancelAfter(_responseTimeout);

        try
        {
            return await _transportFactory
                .CreateConnector(_socketPath)
                .ConnectAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        when (!cancellationToken.IsCancellationRequested)
        {
            throw new ResponseTimedOutException(DidNotAnswer());
        }
    }

    // The daemon's first line, bounded by the response timeout: a daemon that accepted the
    // connection but never writes is one that does not answer.
    private async Task<string?> ReadFirstLineAsync(
        StreamReader streamReader,
        CancellationToken cancellationToken)
    {
        using var timeout
            = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        timeout.CancelAfter(_responseTimeout);

        try
        {
            return await streamReader.ReadLineAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        when (!cancellationToken.IsCancellationRequested)
        {
            throw new ResponseTimedOutException(DidNotAnswer());
        }
    }

    private async Task<string?> ReadResponseLineAsync(
        bool answered,
        StreamReader streamReader,
        CancellationToken cancellationToken)
        => answered
        ? await streamReader.ReadLineAsync(cancellationToken)
        : await ReadFirstLineAsync(
            streamReader,
            cancellationToken);

    // The request, bounded by the response timeout: a write waits for a daemon that does not
    // read once the transport's buffer is full, and a Windows pipe has none.
    private async Task WriteRequestAsync(
        DaemonRequest daemonRequest,
        StreamWriter streamWriter,
        CancellationToken cancellationToken)
    {
        using var timeout
            = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        timeout.CancelAfter(_responseTimeout);

        try
        {
            await streamWriter.WriteLineAsync(
                DaemonSerializer.SerializeRequest(daemonRequest)
                    .AsMemory(),
                timeout.Token);
        }
        catch (OperationCanceledException)
        when (!cancellationToken.IsCancellationRequested)
        {
            throw new ResponseTimedOutException(DidNotAnswer());
        }
    }

    // The client's own timeout, apart from a transport's TimeoutException (a named pipe
    // reports a missing pipe that way), which is a connect failure.
    private sealed class ResponseTimedOutException(
        string message)
        : Exception(message);

    private string DidNotAnswer()
        => $"the daemon at '{_socketPath}' did not answer within {Describe(_responseTimeout)}";

    private static string Describe(
        TimeSpan timeSpan)
        => timeSpan.TotalSeconds >= 1
        ? $"{timeSpan.TotalSeconds:F0}s"
        : $"{timeSpan.TotalMilliseconds:F0}ms";

    private static DaemonResponse MalformedResponseError(
        string? responseLine)
        => DaemonResponse.Errored(
            $"daemon returned malformed response: {responseLine}");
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
