using System.Threading.Channels;
using Csf.Daemon.Transport;

namespace Csf.Daemon;

/// <summary>
/// Runs csf's pipeline for an <c>op:"run"</c> request and returns its exit code. The run
/// writes to <paramref name="error"/> and <paramref name="output"/>, and each write reaches
/// the client as it is made. It calls <paramref name="started"/> once it has begun and may
/// write files; when it throws before that, its client is told that nothing was written.
/// </summary>
public delegate Task<int> DaemonRunHandler(
    TextWriter error,
    TextWriter output,
    DaemonRequest request,
    Action started,
    CancellationToken cancellationToken);

/// <summary>
/// The server behind the daemon's endpoint: accepts connections and dispatches their
/// requests. An <c>op:"run"</c> goes to the injected <see cref="DaemonRunHandler"/>, one at
/// a time; the admin ops (ping, reload, shutdown, add/remove/list workspaces) act on the
/// injected pool callbacks, which keep <see cref="WorkspaceSession"/>s warm across runs.
/// </summary>
public sealed class DaemonServer
    : IDisposable
{
    /// <summary>
    /// The most a request line may be, in characters (bytes, for the ASCII JSON on the wire).
    /// A longer line is answered <c>errored</c> and its connection closed before the rest of
    /// it is read, so a stray write into the socket cannot take the daemon's memory.
    /// </summary>
    internal const int MaxRequestLineLength
        = 64
        * 1024
        * 1024;

    private const int RequestReadChunk
        = 16 * 1024;

    // How long a client asked whether it still waits may take to say so, while the daemon
    // turns other runs away: as long as the client itself waits for the daemon.
    private static readonly TimeSpan GoTimeout
        = DaemonClient.DefaultResponseTimeout;

    private static readonly TimeSpan MinIdleCheck
        = TimeSpan.FromMilliseconds(100);

    private static readonly TimeSpan MaxIdleCheck
        = TimeSpan.FromSeconds(30);

    // The connections being served, so that stopping waits for them to end.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<
        Task,
        byte>
            _connections
                = new();

    // A connection's task has nobody awaiting it, so a handler that faulted would end
    // unseen; these counts let a test hold the handler to ending quietly.
    private int _connectionsEnded;

    private int _connectionsFaulted;

    // The build identity echoed on op:ping, an opaque token the host computed: a client
    // compares it to its own to catch a daemon left running after a csf rebuild.
    private readonly string _identity;

    // Null: the server runs until a shutdown request or cancellation.
    private readonly TimeSpan? _idleTimeout;

    // UTC ticks of the last accepted connection or run end, a long so the watchdog reads it
    // with Interlocked.Read: a DateTime is not atomic on every platform.
    private long _lastActivityTicksUtc;

    // Held while a run is served: the daemon serves one run at a time. A run already uses
    // every core, and it applies its client's environment and working directory to this
    // process for as long as it runs.
    private readonly SemaphoreSlim _runGate
        = new(
            1,
            1);

    private readonly DaemonRunHandler? _runHandler;

    // The pool callbacks, null on a server without a pool (the tests' single-workspace
    // mode): add-workspace and remove-workspace then answer errored, list-sessions an empty
    // array, reload nothing, and ping the request time as loadedAt with no pool fields.
    private readonly Func<string, WorkspaceSessionInfo>? _sessionAddEager;

    private readonly Func<PoolSnapshot?>? _sessionInfo;

    private readonly Action? _sessionInvalidate;

    private readonly Action<string>? _sessionInvalidateOne;

    private readonly Func<IReadOnlyList<WorkspaceSessionInfo>>? _sessionList;

    private readonly Func<string, RemoveOutcome>? _sessionRemove;

    private readonly CancellationTokenSource _shutdownSource
        = new();

    private readonly string _socketPath;

    // Why RunAsync returned, for the daemon's last log line: set by the path that stops the server
    // before it cancels, read once the loop has ended. Null while the server runs.
    private DaemonStopReason? _stopReason;

    private readonly IDaemonTransportFactory _transportFactory;

    private readonly string _workspaceRoot;

    /// <summary>A server without a pool, over one workspace root; for the tests.</summary>
    internal DaemonServer(
        string socketPath,
        string workspaceRoot,
        string identity = "",
        TimeSpan? idleTimeout = null,
        DaemonRunHandler? runHandler = null,
        IDaemonTransportFactory? transportFactory = null)
    {
        _identity
            = identity;

        _idleTimeout
            = idleTimeout;

        _runHandler
            = runHandler;

        _sessionAddEager
            = null;

        _sessionInfo
            = null;

        _sessionInvalidate
            = null;

        _sessionInvalidateOne
            = null;

        _sessionList
            = null;

        _sessionRemove
            = null;

        _socketPath
            = socketPath;

        _transportFactory
            = transportFactory ?? new UnixSocketDaemonTransportFactory();

        _workspaceRoot
            = Path.GetFullPath(workspaceRoot);
    }

    /// <summary>
    /// A server over a pool, bound to <paramref name="globalSocketPath"/>; the pool callbacks
    /// name their workspaces, so the server holds no workspace root of its own.
    /// <paramref name="identity"/> is the build identity echoed on <c>op:ping</c>.
    /// </summary>
    // `identity` is last, out of alphabetical order: after `globalSocketPath` it would give
    // this constructor the (string, string) prefix of the internal one and make every
    // `new DaemonServer(path, root)` ambiguous (CS0121).
    public DaemonServer(
        string globalSocketPath,
        TimeSpan? idleTimeout = null,
        DaemonRunHandler? runHandler = null,
        Func<string, WorkspaceSessionInfo>? sessionAddEager = null,
        Func<PoolSnapshot?>? sessionInfo = null,
        Action? sessionInvalidate = null,
        Action<string>? sessionInvalidateOne = null,
        Func<IReadOnlyList<WorkspaceSessionInfo>>? sessionList = null,
        Func<string, RemoveOutcome>? sessionRemove = null,
        IDaemonTransportFactory? transportFactory = null,
        string identity = "")
    {
        _identity
            = identity;

        _idleTimeout
            = idleTimeout;

        _runHandler
            = runHandler;

        _sessionAddEager
            = sessionAddEager;

        _sessionInfo
            = sessionInfo;

        _sessionInvalidate
            = sessionInvalidate;

        _sessionInvalidateOne
            = sessionInvalidateOne;

        _sessionList
            = sessionList;

        _sessionRemove
            = sessionRemove;

        _socketPath
            = globalSocketPath;

        _transportFactory
            = transportFactory ?? new UnixSocketDaemonTransportFactory();

        _workspaceRoot
            = string.Empty;
    }

    internal int ConnectionsEnded
        => Volatile.Read(ref _connectionsEnded);

    internal int ConnectionsFaulted
        => Volatile.Read(ref _connectionsFaulted);

    /// <summary>The endpoint this server binds: a socket path on Unix, a pipe name on Windows.</summary>
    public string SocketPath
        => _socketPath;

    /// <summary>Why <see cref="RunAsync"/> returned; null while the server runs.</summary>
    public DaemonStopReason? StopReason
        => _stopReason;

    /// <inheritdoc/>
    public void Dispose()
    {
        _runGate.Dispose();

        _shutdownSource.Dispose();
    }

    /// <summary>
    /// Serves the endpoint until a <c>shutdown</c> request, the idle timeout or
    /// <paramref name="cancellationToken"/> ends it.
    /// </summary>
    public async Task RunAsync(
        CancellationToken cancellationToken = default)
    {
        using var cancellationTokenSource
            = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _shutdownSource.Token);

        var linkedToken
            = cancellationTokenSource.Token;

        // A daemon nobody contacts idles out one idle timeout after its start.
        MarkActive();

        using var iDaemonListener
            = _transportFactory.CreateListener(_socketPath);

        iDaemonListener.Start();

        // The pid file is the server's to keep, whatever the transport: written once the
        // endpoint is held, removed once the last connection has ended, so a client facing
        // a daemon that accepts and never answers can name the process on either OS.
        DaemonPidFile.Write(_socketPath);

        var task
            = _idleTimeout is { } idleTimeout
            ? IdleWatchdogAsync(
                idleTimeout,
                linkedToken)
            : Task.CompletedTask;

        try
        {
            while (!linkedToken.IsCancellationRequested)
            {
                var stream
                    = await iDaemonListener.AcceptAsync(linkedToken);

                MarkActive();

                // Handed on before it is read: a request read in one go runs its work on the
                // thread that took it, and the loop would take no other connection until
                // that work yielded.
                var connection
                    = Task.Run(
                        () => HandleConnectionAsync(
                            stream,
                            linkedToken),
                        CancellationToken.None);

                _connections.TryAdd(
                    connection,
                    0);

                _
                    = connection.ContinueWith(
                        ConnectionEnded,
                        CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException)
        {
            // The shutdown: cancellation from outside, a shutdown request or the idle timeout.
        }
        finally
        {
            try
            {
                await task;
            }
            catch (OperationCanceledException)
            {
                // The watchdog's timer, cancelled by the same token.
            }

            // The connections in flight end before the daemon stops: a run in progress
            // finishes, or its client would be left with part of its files written, and its
            // last responses reach the client. No connection is accepted after the loop.
            await Task.WhenAll(_connections.Keys);

            DaemonPidFile.Delete(_socketPath);

            // Neither the watchdog nor a shutdown request stopped the loop: the token from outside did.
            _stopReason
                ??= DaemonStopReason.Cancelled;
        }
    }

    private async Task IdleWatchdogAsync(
        TimeSpan idleTimeout,
        CancellationToken token)
    {
        var checkInterval
            = IdleCheckInterval(idleTimeout);

        using PeriodicTimer periodicTimer
            = new(checkInterval);

        while (await periodicTimer.WaitForNextTickAsync(token))
        {
            var lastActivityTicks
                = System.Threading.Interlocked.Read(ref _lastActivityTicksUtc);

            var idleFor
                = DateTime.UtcNow
                - new DateTime(
                    lastActivityTicks,
                    DateTimeKind.Utc);

            // A run is activity for as long as it lasts, however long that is.
            if (idleFor >= idleTimeout
                && _runGate.CurrentCount > 0)
            {
                _stopReason
                    = DaemonStopReason.IdleTimeout;

                _shutdownSource.Cancel();

                return;
            }
        }
    }

    /// <summary>
    /// How often the idle check runs: a tenth of the idle timeout, so the daemon stops within
    /// about that of the configured time; at least <see cref="MinIdleCheck"/>, so a test's
    /// timeout of a second still gets a few ticks before the daemon claims idle; at most
    /// <see cref="MaxIdleCheck"/>, so a very long timeout cannot sleep past a real shutdown
    /// signal.
    /// </summary>
    private static TimeSpan IdleCheckInterval(
        TimeSpan idleTimeout)
        => IdlePeriods.TenthClamped(
            MaxIdleCheck,
            MinIdleCheck,
            idleTimeout);

    private async Task HandleConnectionAsync(
        Stream connection,
        CancellationToken cancellationToken)
    {
        await using var stream = connection;

        using StreamReader streamReader
            = new(
                stream,
                leaveOpen: true);

        try
        {
            await using StreamWriter streamWriter
                = new(
                    stream,
                    leaveOpen: true)
                {
                    AutoFlush = true,
                    NewLine = "\n",
                };

            await ServeAsync(
                streamReader,
                streamWriter,
                cancellationToken);
        }
        catch (Exception exception)
        when (exception is IOException or ObjectDisposedException)
        {
            // ServeAsync answers for its own failures; what reaches here is the writer's
            // closing flush, which throws a client's broken pipe a second time. The reply
            // it carried was already dropped, so the connection ends as quietly as the
            // write did, instead of faulting a task nobody awaits.
        }
    }

    // Reads the one request and answers it; a failure is answered errored, to a client
    // still there to read it.
    private async Task ServeAsync(
        StreamReader streamReader,
        StreamWriter streamWriter,
        CancellationToken cancellationToken)
    {
        try
        {
            var line
                = await ReadRequestLineAsync(
                    streamReader,
                    cancellationToken);

            var daemonRequest
                = DaemonSerializer.DeserializeRequest(line);

            // A run answers with a stream of responses rather than one.
            if (daemonRequest is
                {
                    Op: DaemonOp.Run,
                })
            {
                await HandleRunAsync(
                    daemonRequest,
                    streamReader,
                    streamWriter,
                    cancellationToken);

                return;
            }

            if (daemonRequest is
                {
                    Op: DaemonOp.AddWorkspace,
                })
            {
                await WriteResponseAsync(
                    await HandleAddWorkspaceAsync(
                        daemonRequest,
                        streamWriter),
                    streamWriter);

                return;
            }

            var daemonResponse
                = HandleRequest(daemonRequest);

            await streamWriter.WriteLineAsync(
                DaemonSerializer.SerializeResponse(daemonResponse));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            try
            {
                var errorResponse
                    = ErrorResponse(ex.Message);

                await streamWriter.WriteLineAsync(
                    DaemonSerializer.SerializeResponse(errorResponse));
            }
            catch
            {
                // The client is gone; there is nobody to tell.
            }
        }
    }

    // Serves a run: ready, and once the client has said that it still waits, started, then an
    // output response for each write the run makes, then ok with its exit code, or errored
    // when the run failed. A daemon already serving a run answers busy, and the client runs
    // csf in its own process. A run whose client goes away once it has begun still finishes,
    // as it would in the client's process: stopping part way could leave a change made in
    // some files and not in the others it needs.
    private async Task HandleRunAsync(
        DaemonRequest daemonRequest,
        StreamReader streamReader,
        StreamWriter streamWriter,
        CancellationToken cancellationToken)
    {
        if (_runHandler is null)
        {
            await WriteResponseAsync(
                ErrorResponse("run not supported by this server"),
                streamWriter);

            return;
        }

        if (!await _runGate.WaitAsync(
            TimeSpan.Zero,
            cancellationToken))
        {
            await WriteResponseAsync(
                StatusResponse(DaemonStatus.Busy),
                streamWriter);

            return;
        }

        var wanted
            = false;

        try
        {
            wanted
                = await IsStillWantedAsync(
                    streamReader,
                    streamWriter,
                    cancellationToken);
        }
        finally
        {
            if (!wanted)
            {
                _runGate.Release();
            }
        }

        if (!wanted)
        {
            return;
        }

        var channel
            = Channel.CreateUnbounded<DaemonResponse>(
                new UnboundedChannelOptions
                {
                    SingleReader = true,
                });

        DaemonRunStart start
            = new(channel.Writer);

        var delivery
            = DeliverAsync(
                channel.Reader,
                streamWriter);

        DaemonResponse closing;

        // The gate opens as soon as the run's work is done, before its last responses go out:
        // a client that starts its next run the moment this one ends finds the daemon free.
        try
        {
            using var error
                = TextWriter.Synchronized(
                    new DaemonRunStreamWriter(
                        channel.Writer,
                        start,
                        DaemonStreamName.Error));

            using var output
                = TextWriter.Synchronized(
                    new DaemonRunStreamWriter(
                        channel.Writer,
                        start,
                        DaemonStreamName.Output));

            var exitCode
                = await _runHandler(
                    error,
                    output,
                    daemonRequest,
                    start.Signal,
                    cancellationToken);

            start.Signal();

            closing
                = StatusResponse(DaemonStatus.Ok) with
                {
                    ExitCode = exitCode,
                };
        }
        catch (Exception exception)
        {
            await Console.Error
                .WriteLineAsync(
                    $"csf daemon: a run failed: {exception}".AsMemory(),
                    CancellationToken.None);

            closing
                = ErrorResponse($"the run failed: {exception.Message}");
        }
        finally
        {
            MarkActive();

            _runGate.Release();
        }

        channel
            .Writer
            .TryWrite(closing);

        channel
            .Writer
            .Complete();

        await delivery;
    }

    // Whether the client of a run still waits for it. A client gives up when the daemon does
    // not answer in time, is told that nothing was done and formats in its own process; the
    // request it left in the connection can be read long after, by a daemon that was held up,
    // and doing it then would write the same files from two processes. So the daemon asks,
    // and does the run only on the client's word: a closed connection, or none in time, is no.
    private static async Task<bool> IsStillWantedAsync(
        StreamReader streamReader,
        StreamWriter streamWriter,
        CancellationToken cancellationToken)
    {
        using var timeout
            = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        timeout.CancelAfter(GoTimeout);

        try
        {
            // The question itself has the same limit: a write to a client that does not read
            // waits once the transport's buffer is full, and a Windows pipe has none.
            await streamWriter.WriteLineAsync(
                DaemonSerializer.SerializeResponse(
                    StatusResponse(DaemonStatus.Ready))
                    .AsMemory(),
                timeout.Token);

            return DaemonSerializer.DeserializeRequest(
                await ReadRequestLineAsync(
                    streamReader,
                    timeout.Token)) is
            {
                Op: DaemonOp.Go,
            };
        }
        catch (Exception exception)
        when (exception is IOException
            or ObjectDisposedException
            or OperationCanceledException)
        {
            return false;
        }
    }

    // Reads the one request line, as StreamReader.ReadLineAsync would (null at an empty
    // stream, the last line with or without its newline, a \r before the newline dropped),
    // but gives up as soon as the line passes MaxRequestLineLength, before reading the rest.
    private static async Task<string?> ReadRequestLineAsync(
        StreamReader streamReader,
        CancellationToken cancellationToken)
    {
        System.Text.StringBuilder line
            = new();

        var buffer
            = new char[RequestReadChunk];

        while (true)
        {
            var read
                = await streamReader.ReadAsync(
                    buffer,
                    cancellationToken);

            if (read == 0)
            {
                return line.Length == 0
                    ? null
                    : line.ToString();
            }

            var chunk
                = buffer.AsSpan(
                    0,
                    read);

            var newline
                = chunk.IndexOf('\n');

            var taken
                = newline < 0
                ? chunk
                : chunk[..newline];

            if (line.Length + taken.Length
                > MaxRequestLineLength)
            {
                throw new InvalidOperationException(
                    $"request longer than {MaxRequestLineLength / (1024 * 1024)} MiB: the daemon takes one request line of at most that");
            }

            line.Append(taken);

            if (newline < 0)
            {
                continue;
            }

            if (line.Length > 0
                && line[^1] == '\r')
            {
                line.Length--;
            }

            return line.ToString();
        }
    }

    // Writes a run's responses to its client in the order the run made them. A client that
    // has gone away gets nothing more; the run goes on.
    private static async Task DeliverAsync(
        ChannelReader<DaemonResponse> responses,
        StreamWriter streamWriter)
    {
        var connected
            = true;

        await foreach (var response in responses.ReadAllAsync())
        {
            if (!connected)
            {
                continue;
            }

            try
            {
                await WriteResponseAsync(
                    response,
                    streamWriter);
            }
            catch (Exception exception)
            when (exception is IOException or ObjectDisposedException)
            {
                connected
                    = false;
            }
        }
    }

    private void MarkActive()
        => System.Threading.Interlocked.Exchange(
            ref _lastActivityTicksUtc,
            DateTime.UtcNow
                .Ticks);

    // A load can outlast the client's wait for a first answer, so an add that will load says
    // it has started first, and the client then waits for the answer as it waits out a run.
    // The load runs on a thread of its own: it does not yield, and would hold a pool thread
    // for as long as it takes.
    private async Task<DaemonResponse> HandleAddWorkspaceAsync(
        DaemonRequest daemonRequest,
        StreamWriter streamWriter)
    {
        if (AddWorkspaceRefusal(daemonRequest) is { } refusal)
        {
            return refusal;
        }

        await WriteResponseAsync(
            StatusResponse(DaemonStatus.Started),
            streamWriter);

        return await Task.Factory
            .StartNew(
                () => AddWorkspace(
                    _sessionAddEager!,
                    daemonRequest.Workspace!),
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
    }

    private DaemonResponse? AddWorkspaceRefusal(
        DaemonRequest daemonRequest)
    {
        if (string.IsNullOrEmpty(daemonRequest.Workspace))
        {
            return ErrorResponse("add-workspace request missing workspace");
        }

        if (RelativePathError(daemonRequest.Workspace) is { } relativePathError)
        {
            return relativePathError;
        }

        return _sessionAddEager is null
            ? ErrorResponse(
                "add-workspace not supported by this server (single-workspace test mode)")
            : null;
    }

    private static async Task WriteResponseAsync(
        DaemonResponse daemonResponse,
        StreamWriter streamWriter)
        => await streamWriter.WriteLineAsync(
            DaemonSerializer.SerializeResponse(daemonResponse));

    private static DaemonResponse AddWorkspace(
        Func<string, WorkspaceSessionInfo> sessionAddEager,
        string workspaceRoot)
    {
        try
        {
            var workspaceSessionInfo
                = sessionAddEager(workspaceRoot);

            return DaemonResponse.OfStatus(DaemonStatus.Ok) with
            {
                Sessions
                    =
                    [
                        workspaceSessionInfo,
                    ],
            };
        }
        catch (Exception exception)
        {
            return ErrorResponse(exception.Message);
        }
    }

    private DaemonResponse HandleRequest(
        DaemonRequest? daemonRequest)
    {
        if (daemonRequest is null)
        {
            return ErrorResponse(
                "malformed request: could not deserialize JSON");
        }

        return daemonRequest.Op switch
        {
            DaemonOp.ListSessions => HandleListSessions(),
            DaemonOp.Ping => HandlePing(),
            DaemonOp.Reload => HandleReload(daemonRequest),
            DaemonOp.RemoveWorkspace => HandleRemoveWorkspace(daemonRequest),
            DaemonOp.Shutdown => HandleShutdown(),
            _ => ErrorResponse($"unknown op: {daemonRequest.Op}"),
        };
    }

    private DaemonResponse HandleListSessions()
    {
        var sessions
            = _sessionList?.Invoke() ?? Array.Empty<WorkspaceSessionInfo>();

        return DaemonResponse.OfStatus(DaemonStatus.Ok) with
        {
            MemoryBytes = ManagedMemoryBytes(),
            Sessions = sessions.ToArray(),
        };
    }

    private DaemonResponse HandlePing()
    {
        var poolSnapshot
            = _sessionInfo?.Invoke();

        return new DaemonResponse(
            Deferred: null,
            Error: null,
            Evictions: poolSnapshot?.Evictions,
            Files: poolSnapshot?.TotalTrackedFiles,
            Identity: _identity,
            LoadedAt: poolSnapshot is not null
                ? poolSnapshot.OldestLoadedAt
                : DateTimeOffset.UtcNow
                    .ToString("o"),
            MaxSessions: poolSnapshot?.MaxSessions,
            Sessions: null,
            Status: DaemonStatus.Ok,
            Text: null,
            Workspace: _workspaceRoot)
        {
            MemoryBytes = ManagedMemoryBytes(),
        };
    }

    // The managed heap as it is, without a collection: a cheap number for what the warm
    // sessions cost, not a measurement.
    private static long ManagedMemoryBytes()
        => GC.GetTotalMemory(forceFullCollection: false);

    private DaemonResponse HandleReload(
        DaemonRequest daemonRequest)
    {
        if (RelativePathError(daemonRequest.Workspace) is { } relativePathError)
        {
            return relativePathError;
        }

        if (daemonRequest.Workspace is { } workspaceHint)
        {
            _sessionInvalidateOne?.Invoke(workspaceHint);
        }
        else
        {
            _sessionInvalidate?.Invoke();
        }

        return StatusResponse(DaemonStatus.Ok);
    }

    private DaemonResponse HandleRemoveWorkspace(
        DaemonRequest daemonRequest)
    {
        if (string.IsNullOrEmpty(daemonRequest.Workspace))
        {
            return ErrorResponse("remove-workspace request missing workspace");
        }

        if (RelativePathError(daemonRequest.Workspace) is { } relativePathError)
        {
            return relativePathError;
        }

        if (_sessionRemove is null)
        {
            return ErrorResponse(
                "remove-workspace not supported by this server (single-workspace test mode)");
        }

        var removeOutcome
            = _sessionRemove(daemonRequest.Workspace);

        // Nothing was loaded for the path: the request removed nothing, and the client says so.
        if (!removeOutcome.Affected)
        {
            return ErrorResponse(
                $"no warm session for workspace {daemonRequest.Workspace}");
        }

        var sessions
            = removeOutcome.SessionInfo is null
            ? Array.Empty<WorkspaceSessionInfo>()
            : [
                removeOutcome.SessionInfo,
            ];

        return new DaemonResponse(
            Deferred: removeOutcome.Deferred,
            Error: null,
            Evictions: null,
            Files: null,
            Identity: null,
            LoadedAt: null,
            MaxSessions: null,
            Sessions: sessions,
            Status: DaemonStatus.Ok,
            Text: null,
            Workspace: null);
    }

    // The daemon serves clients in any folder, and stands in none of theirs: a relative path
    // would name a folder of the daemon's choosing, so a client sends absolute ones.
    private static DaemonResponse? RelativePathError(
        string? path)
        => path is null
        || Path.IsPathFullyQualified(path)
        ? null
        : ErrorResponse($"the daemon takes absolute paths only, not '{path}'");

    private static DaemonResponse ErrorResponse(
        string message)
        => DaemonResponse.Errored(message);

    private DaemonResponse HandleShutdown()
    {
        _stopReason
            = DaemonStopReason.ShutdownRequested;

        _shutdownSource.Cancel();

        return StatusResponse(DaemonStatus.Ok);
    }

    private static DaemonResponse StatusResponse(
        string status)
        => DaemonResponse.OfStatus(status);

    // The fault is counted before the end, so a reader that saw the connection end sees it.
    private void ConnectionEnded(
        Task served)
    {
        _connections.TryRemove(
            served,
            out _);

        if (served.IsFaulted)
        {
            Interlocked.Increment(ref _connectionsFaulted);
        }

        Interlocked.Increment(ref _connectionsEnded);
    }
}
