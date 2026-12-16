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
    /// The most a request line may be, in characters: 64 MiB, which is bytes for the ASCII
    /// JSON on the wire. A run request for 7,500 files is about 500 KB. A longer line is
    /// answered <c>errored</c> and its connection closed before the rest of it is read, so a
    /// stray write into the socket cannot take the daemon's memory.
    /// </summary>
    internal const int MaxRequestLineLength
        = 64
            * 1024
            * 1024;

    private const int RequestReadChunk
        = 16 * 1024;

    private static readonly TimeSpan MinIdleCheck
        = TimeSpan
            .FromMilliseconds(
                100);

    private static readonly TimeSpan MaxIdleCheck
        = TimeSpan
            .FromSeconds(
                30);

    /// <summary>
    /// The opaque build-identity string this daemon advertises on its <c>op:ping</c>
    /// response. The server is identity-agnostic — it stores the value the host computed
    /// (<see cref="DaemonResponse.Identity"/>) and echoes it back, never interpreting it.
    /// A client compares it to its own identity to detect a daemon serving stale
    /// formatting rules after a csf rebuild. Empty in test ctors that do not exercise the
    /// handshake.
    /// </summary>
    // The connections being served, so that stopping waits for them to end.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<
        Task,
        byte>
            _connections
                = new();

    private readonly string _identity;

    /// <summary>
    /// When non-null, the server cancels its own <see cref="_shutdownSource"/> after
    /// this much wall-clock time has elapsed since the last accepted connection or
    /// the start of the server. The default null disables idle-shutdown — the server
    /// runs until an explicit shutdown request or cancellation. Slice of issue #154
    /// (Daemon Phase 3): clients running short-lived sessions stop leaking long-lived
    /// daemon processes.
    /// </summary>
    private readonly TimeSpan? _idleTimeout;

    // Ticks-since-epoch of the last accepted connection (or RunAsync start). Stored
    // as `long` so the watchdog can read it via Interlocked.Read without contention
    // against the accept loop's Interlocked.Exchange writes — DateTime is not
    // atomic across all platforms.
    private long _lastActivityTicksUtc;

    // Held while a run is served: the daemon serves one run at a time. A run already uses
    // every core, and it applies its client's environment and working directory to this
    // process for as long as it runs.
    private readonly SemaphoreSlim _runGate
        = new(
            1,
            1);

    private readonly DaemonRunHandler? _runHandler;

    /// <summary>
    /// Optional delegate invoked when <c>op:add-workspace</c> arrives. Eagerly loads
    /// the named workspace and returns the wire-shape info for the response. Null
    /// when the server is not pool-backed (single-workspace test mode); in that case
    /// <c>op:add-workspace</c> returns <c>errored</c>.
    /// </summary>
    private readonly Func<string, WorkspaceSessionInfo>? _sessionAddEager;

    /// <summary>
    /// Optional delegate that returns the pool's aggregate <see cref="PoolSnapshot"/>
    /// for the <c>ping</c> response: oldest <c>LoadedAt</c>, total tracked files,
    /// lifetime evictions, and the pool cap. Null in Phase 1 (stateless server — the
    /// server reports the request time as <c>loadedAt</c> and omits the pool fields).
    /// Phase 2 wires this to <see cref="WorkspaceSessionPool.Snapshot"/> so clients
    /// can read pool freshness + memory pressure (#207 M2).
    /// </summary>
    private readonly Func<PoolSnapshot?>? _sessionInfo;

    /// <summary>
    /// Optional callback invoked when <c>op:reload</c> arrives, used to drop the warm
    /// session so its next use reloads the workspace. Null in Phase 1
    /// (stateless server — reload is a no-op acknowledgement). Phase 2 wires this to
    /// <see cref="WorkspaceSession.Invalidate"/> so clients have an escape hatch for
    /// sibling-source changes the mtime tracker does not see (issue #154 covers
    /// sibling tracking in Phase 3; this hatch unblocks users until then).
    /// </summary>
    private readonly Action? _sessionInvalidate;

    /// <summary>
    /// Optional callback invoked when <c>op:reload</c> arrives with a non-null
    /// <see cref="DaemonRequest.Workspace"/>, used to drop only that one warm
    /// workspace session instead of the whole pool (#207 M2 §2.3). Null when the
    /// server is not pool-backed; in that case targeted reload falls back to the
    /// pool-wide <see cref="_sessionInvalidate"/>. Production composition wires
    /// this to <see cref="WorkspaceSessionPool.Invalidate"/>.
    /// </summary>
    private readonly Action<string>? _sessionInvalidateOne;

    /// <summary>
    /// Optional delegate that returns per-workspace snapshots for the
    /// <c>op:list-sessions</c> response (#207 M3 §2.2). Null when the server is not
    /// pool-backed; in that case <c>op:list-sessions</c> returns an empty array.
    /// Production composition wires this to <see cref="WorkspaceSessionPool.SnapshotSessions"/>
    /// projected to <see cref="WorkspaceSessionInfo"/> at the wire boundary.
    /// </summary>
    private readonly Func<IReadOnlyList<WorkspaceSessionInfo>>? _sessionList;

    /// <summary>
    /// Optional delegate invoked when <c>op:remove-workspace</c> arrives. Removes the
    /// named workspace from the pool (synchronous when idle, deferred when leased).
    /// Null when the server is not pool-backed; in that case <c>op:remove-workspace</c>
    /// returns <c>errored</c>.
    /// </summary>
    private readonly Func<string, RemoveOutcome>? _sessionRemove;

    private readonly CancellationTokenSource _shutdownSource
        = new();

    private readonly string _socketPath;

    // Why RunAsync returned, for the daemon's last log line: set by the path that stops the server
    // before it cancels, read once the loop has ended. Null while the server runs.
    private DaemonStopReason? _stopReason;

    /// <summary>
    /// Produces the <see cref="IDaemonListener"/> the accept loop binds. Defaults to
    /// <see cref="UnixSocketDaemonTransportFactory"/> (the original Unix-socket
    /// behavior); production OS-selects and tests inject the named-pipe factory to
    /// exercise the Windows transport on this host. The server is transport-agnostic —
    /// it only ever sees the bidirectional <see cref="Stream"/> a connection yields.
    /// </summary>
    private readonly IDaemonTransportFactory _transportFactory;

    private readonly string _workspaceRoot;

    /// <summary>
    /// For unit testing: initializes a server bound to an explicit socket path
    /// AND a single per-workspace root. This test ctor pre-dates the multi-workspace
    /// daemon and continues to back per-workspace tests; the public multi-workspace
    /// ctor (below) is for production composition.
    /// </summary>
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
            = transportFactory
                ?? new UnixSocketDaemonTransportFactory();

        _workspaceRoot
            = Path
                .GetFullPath(
                    workspaceRoot);
    }

    /// <summary>
    /// Multi-workspace ctor (#207 M1): binds <paramref name="globalSocketPath"/>
    /// directly as the listening socket. The pool callbacks name their workspaces, so
    /// the server itself holds no per-workspace root. <paramref name="identity"/> is the
    /// opaque build-identity string echoed on
    /// <c>op:ping</c> (the host computes it; the server never interprets it).
    /// <paramref name="sessionInfo"/> is an optional delegate that returns the
    /// pool's aggregate session info for the <c>ping</c> response.
    /// <paramref name="sessionInvalidate"/> is an optional callback the daemon
    /// invokes on <c>op:reload</c> — typically <c>WorkspaceSessionPool.InvalidateAll</c>.
    /// </summary>
    // `identity` is deliberately the LAST parameter, not in its alphabetical slot after
    // `globalSocketPath`: a leading `string identity` would give this ctor a
    // (string, string) prefix identical to the internal test ctor
    // (socketPath, workspaceRoot) and make every `new DaemonServer(path, root)` call
    // ambiguous (CS0121). Keeping it after the TimeSpan? breaks the string-string
    // collision. Per the alphabetize rule's own exception, ordering yields to "would
    // break callers".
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
            = transportFactory
                ?? new UnixSocketDaemonTransportFactory();

        // Multi-workspace mode holds no single workspace root: each request names its
        // own. The ping response's `Workspace` field is therefore empty in this mode.
        _workspaceRoot
            = string.Empty;
    }

    /// <summary>
    /// The endpoint identity this server is bound to — a Unix domain socket path on
    /// Unix, a named-pipe name on Windows. The OS-specific meaning lives in the
    /// transport; the server treats it as an opaque endpoint string.
    /// </summary>
    public string SocketPath
        => _socketPath;

    /// <summary>
    /// Why <see cref="RunAsync"/> returned; null while the server runs.
    /// </summary>
    public DaemonStopReason? StopReason
        => _stopReason;

    /// <inheritdoc/>
    public void Dispose()
    {
        _runGate
            .Dispose();

        _shutdownSource
            .Dispose();
    }

    /// <summary>
    /// Starts the accept loop. Returns only when a <c>shutdown</c> request is
    /// received or <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    public async Task RunAsync(
        CancellationToken cancellationToken = default)
    {
        using var cancellationTokenSource
            = CancellationTokenSource
                .CreateLinkedTokenSource(
                    cancellationToken,
                    _shutdownSource.Token);

        var linkedToken
            = cancellationTokenSource
                .Token;

        // Seed last-activity to "now" so the idle watchdog measures from server start,
        // not from epoch — an idle-only daemon shuts down after one idleTimeout window.
        MarkActive();

        // The listener owns the OS endpoint: Unix-socket bind/listen (and stale-file
        // cleanup) or named-pipe instance creation. Dispose unlinks the socket file /
        // releases the pipe; the pid file beside the endpoint is the server's own.
        using var iDaemonListener
            = _transportFactory
                .CreateListener(
                    _socketPath);

        iDaemonListener
            .Start();

        // The pid file is the server's to keep, whatever the transport: written once the
        // endpoint is held, removed once the last connection has ended, so a client facing
        // a daemon that accepts and never answers can name the process on either OS.
        DaemonPidFile
            .Write(
                _socketPath);

        // Idle watchdog runs alongside the accept loop. It cancels _shutdownSource
        // when (now - lastActivity) > idleTimeout, which unblocks AcceptAsync via the
        // linked token and returns control to this method's catch/finally. Detached
        // by design — the linked token also fires it on external cancel so it cleans
        // up with us.
        var task
            = _idleTimeout is { } idleTimeout
                ? IdleWatchdogAsync(
                    idleTimeout,
                    linkedToken)
                : Task.CompletedTask;

        try
        {
            while (!linkedToken
                .IsCancellationRequested)
            {
                var stream
                    = await iDaemonListener
                        .AcceptAsync(
                            linkedToken);

                MarkActive();

                var connection
                    = HandleConnectionAsync(
                        stream,
                        linkedToken);

                _connections
                    .TryAdd(
                        connection,
                        0);

                _
                    = connection
                        .ContinueWith(
                            served => _connections.TryRemove(served, out _),
                            CancellationToken.None,
                            TaskContinuationOptions.ExecuteSynchronously,
                            TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown — either external cancellation, a shutdown op, or
            // an idle timeout firing through the watchdog.
        }
        finally
        {
            // Give the watchdog a chance to observe linkedToken's cancellation and
            // return cleanly; swallow the OCE it throws on PeriodicTimer.WaitForNextTickAsync.
            try
            {
                await task;
            }
            catch (OperationCanceledException)
            {
                // Expected when watchdog is racing the shutdown.
            }

            // The connections in flight end before the daemon stops: a run in progress
            // finishes, or its client would be left with part of its files written, and its
            // last responses reach the client. No connection is accepted after the loop.
            await Task
                .WhenAll(
                    _connections.Keys);

            DaemonPidFile
                .Delete(
                    _socketPath);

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
            = IdleCheckInterval(
                idleTimeout);

        using PeriodicTimer periodicTimer
            = new(
                checkInterval);

        while (await periodicTimer.WaitForNextTickAsync(token))
        {
            var lastActivityTicks
                = System
                    .Threading
                    .Interlocked
                    .Read(
                        ref _lastActivityTicksUtc);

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

                _shutdownSource
                    .Cancel();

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
        => IdlePeriods
            .TenthClamped(
                MaxIdleCheck,
                MinIdleCheck,
                idleTimeout);

    private async Task HandleConnectionAsync(
        Stream connection,
        CancellationToken cancellationToken)
    {
        await using var stream
            = connection;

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

        try
        {
            var line
                = await ReadRequestLineAsync(
                    streamReader,
                    cancellationToken);

            var daemonRequest
                = DaemonSerializer
                    .DeserializeRequest(
                        line);

            // A run answers with a stream of responses rather than one.
            if (daemonRequest is
                {
                    Op: DaemonOp.Run
                })
            {
                await HandleRunAsync(
                    daemonRequest,
                    streamWriter,
                    cancellationToken);

                return;
            }

            var daemonResponse
                = HandleRequest(
                    daemonRequest);

            await streamWriter
                .WriteLineAsync(
                    DaemonSerializer
                        .SerializeResponse(
                            daemonResponse));
        }
        catch (OperationCanceledException)
        {
            // Connection cancelled — nothing to do.
        }
        catch (Exception ex)
        {
            try
            {
                var errorResponse
                    = ErrorResponse(
                        ex.Message);

                await streamWriter
                    .WriteLineAsync(
                        DaemonSerializer
                            .SerializeResponse(
                                errorResponse));
            }
            catch
            {
                // Best-effort: if we can't write the error, silently drop it.
            }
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
                = await streamReader
                    .ReadAsync(
                        buffer,
                        cancellationToken);

            if (read == 0)
            {
                return line.Length == 0
                    ? null
                    : line
                        .ToString();
            }

            var chunk
                = buffer
                    .AsSpan(
                        0,
                        read);

            var newline
                = chunk
                    .IndexOf(
                        '\n');

            var taken
                = newline < 0
                    ? chunk
                    : chunk[..newline];

            if (line.Length + taken.Length > MaxRequestLineLength)
            {
                throw new InvalidOperationException(
                    $"request longer than {MaxRequestLineLength / (1024 * 1024)} MiB: the daemon takes one request line of at most that");
            }

            line
                .Append(
                    taken);

            if (newline < 0)
            {
                continue;
            }

            if (line.Length > 0
                && line[^1] == '\r')
            {
                line
                    .Length--;
            }

            return line
                .ToString();
        }
    }

    // Serves a run: started, then an output response for each write the run makes, then ok
    // with its exit code, or errored when the run failed. A daemon already serving a run
    // answers busy, and the client runs csf in its own process. A run whose client goes away
    // still finishes, as it would in the client's process: stopping part way could leave a
    // change made in some files and not in the others it needs.
    private async Task HandleRunAsync(
        DaemonRequest daemonRequest,
        StreamWriter streamWriter,
        CancellationToken cancellationToken)
    {
        if (_runHandler is null)
        {
            await WriteResponseAsync(
                ErrorResponse(
                    "run not supported by this server"),
                streamWriter);

            return;
        }

        if (!await _runGate
            .WaitAsync(
                TimeSpan.Zero,
                cancellationToken))
        {
            await WriteResponseAsync(
                StatusResponse(
                    DaemonStatus.Busy),
                streamWriter);

            return;
        }

        var channel
            = Channel
                .CreateUnbounded<DaemonResponse>(
                    new UnboundedChannelOptions
                    {
                        SingleReader = true,
                    });

        DaemonRunStart start
            = new(
                channel.Writer);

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
                = TextWriter
                    .Synchronized(
                        new DaemonRunStreamWriter(
                            channel.Writer,
                            start,
                            DaemonStreamName.Error));

            using var output
                = TextWriter
                    .Synchronized(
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

            start
                .Signal();

            closing
                = StatusResponse(
                    DaemonStatus.Ok) with
                {
                    ExitCode = exitCode
                };
        }
        catch (Exception exception)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"csf daemon: a run failed: {exception}".AsMemory(),
                    CancellationToken.None);

            closing
                = ErrorResponse(
                    $"the run failed: {exception.Message}");
        }
        finally
        {
            MarkActive();

            _runGate
                .Release();
        }

        channel
            .Writer
            .TryWrite(
                closing);

        channel
            .Writer
            .Complete();

        await delivery;
    }

    // Writes a run's responses to its client in the order the run made them. A client that
    // has gone away gets nothing more; the run goes on.
    private static async Task DeliverAsync(
        ChannelReader<DaemonResponse> responses,
        StreamWriter streamWriter)
    {
        var connected
            = true;

        await foreach (var response in responses
                .ReadAllAsync())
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

    private static async Task WriteResponseAsync(
        DaemonResponse daemonResponse,
        StreamWriter streamWriter)
        => await streamWriter
            .WriteLineAsync(
                DaemonSerializer
                    .SerializeResponse(
                        daemonResponse));

    private void MarkActive()
        => System
            .Threading
            .Interlocked
            .Exchange(
                ref _lastActivityTicksUtc,
                DateTime
                    .UtcNow
                    .Ticks);

    private DaemonResponse HandleRequest(
        DaemonRequest? daemonRequest)
    {
        if (daemonRequest is null)
        {
            return ErrorResponse(
                "malformed request: could not deserialize JSON");
        }

        return daemonRequest
            .Op switch
        {
            DaemonOp.AddWorkspace => HandleAddWorkspace(
                daemonRequest),
            DaemonOp.ListSessions => HandleListSessions(),
            DaemonOp.Ping => HandlePing(),
            DaemonOp.Reload => HandleReload(
                daemonRequest),
            DaemonOp.RemoveWorkspace => HandleRemoveWorkspace(
                daemonRequest),
            DaemonOp.Shutdown => HandleShutdown(),
            _ => ErrorResponse(
                $"unknown op: {daemonRequest
                    .Op}"),
        };
    }

    private DaemonResponse HandleAddWorkspace(
        DaemonRequest daemonRequest)
    {
        if (string.IsNullOrEmpty(daemonRequest.Workspace))
        {
            return ErrorResponse(
                "add-workspace request missing workspace");
        }

        if (RelativePathError(
                daemonRequest.Workspace) is { } relativePathError)
        {
            return relativePathError;
        }

        if (_sessionAddEager is null)
        {
            return ErrorResponse(
                "add-workspace not supported by this server (single-workspace test mode)");
        }

        try
        {
            var workspaceSessionInfo
                = _sessionAddEager(
                    daemonRequest.Workspace);

            return DaemonResponse
                .OfStatus(
                    DaemonStatus.Ok) with
            {
                Sessions =
                [
                    workspaceSessionInfo
                ]
            };
        }
        catch (Exception exception)
        {
            return ErrorResponse(
                exception.Message);
        }
    }

    private DaemonResponse HandleListSessions()
    {
        var sessions
            = _sessionList
                ?.Invoke()
                ?? Array.Empty<WorkspaceSessionInfo>();

        return DaemonResponse
            .OfStatus(
                DaemonStatus.Ok) with
        {
            MemoryBytes
                = ManagedMemoryBytes(),
            Sessions = sessions.ToArray(),
        };
    }

    private DaemonResponse HandlePing()
    {
        // Pool-backed mode: snapshot the pool to report oldest LoadedAt, tracked
        // files, lifetime evictions, and the cap. Stateless mode (no _sessionInfo):
        // report request-time as loadedAt and omit pool fields so older clients
        // still see a populated LoadedAt.
        var poolSnapshot
            = _sessionInfo
                ?.Invoke();

        return new DaemonResponse(
            Deferred: null,
            Error: null,
            Evictions: poolSnapshot
                ?.Evictions,
            Files: poolSnapshot
                ?.TotalTrackedFiles,
            Identity: _identity,
            LoadedAt: poolSnapshot is not null
                ? poolSnapshot
                    .OldestLoadedAt
                : DateTimeOffset
                    .UtcNow
                    .ToString(
                        "o"),
            MaxSessions: poolSnapshot
                ?.MaxSessions,
            Sessions: null,
            Status: DaemonStatus.Ok,
            Text: null,
            Workspace: _workspaceRoot)
        {
            MemoryBytes
                = ManagedMemoryBytes(),
        };
    }

    // The managed heap as it is, without a collection: a cheap number for what the warm
    // sessions cost, not a measurement.
    private static long ManagedMemoryBytes()
        => GC
            .GetTotalMemory(
                forceFullCollection: false);

    private DaemonResponse HandleReload(
        DaemonRequest daemonRequest)
    {
        if (RelativePathError(
                daemonRequest.Workspace) is { } relativePathError)
        {
            return relativePathError;
        }

        if (daemonRequest
                .Workspace is { } workspaceHint)
        {
            _sessionInvalidateOne
                ?.Invoke(
                    workspaceHint);
        }
        else
        {
            _sessionInvalidate
                ?.Invoke();
        }

        return StatusResponse(
            DaemonStatus.Ok);
    }

    private DaemonResponse HandleRemoveWorkspace(
        DaemonRequest daemonRequest)
    {
        if (string.IsNullOrEmpty(daemonRequest.Workspace))
        {
            return ErrorResponse(
                "remove-workspace request missing workspace");
        }

        if (RelativePathError(
                daemonRequest.Workspace) is { } relativePathError)
        {
            return relativePathError;
        }

        if (_sessionRemove is null)
        {
            return ErrorResponse(
                "remove-workspace not supported by this server (single-workspace test mode)");
        }

        var removeOutcome
            = _sessionRemove(
                daemonRequest.Workspace);

        // Nothing was loaded for the path: the request removed nothing, and the client says so
        // (audit DM12, 2026-12-13: `--remove-workspace` of a folder never added said "removed").
        if (!removeOutcome
            .Affected)
        {
            return ErrorResponse(
                $"no warm session for workspace {daemonRequest.Workspace}");
        }

        var sessions
            = removeOutcome
                .SessionInfo is null
                ? Array.Empty<WorkspaceSessionInfo>()
                : [
                    removeOutcome
                        .SessionInfo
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
            || Path
                .IsPathFullyQualified(
                    path)
            ? null
            : ErrorResponse(
                $"the daemon takes absolute paths only, not '{path}'");

    private static DaemonResponse ErrorResponse(
        string message)
        => DaemonResponse
            .Errored(
                message);

    private DaemonResponse HandleShutdown()
    {
        _stopReason
            = DaemonStopReason.ShutdownRequested;

        _shutdownSource
            .Cancel();

        return StatusResponse(
            DaemonStatus.Ok);
    }

    // A response that carries its status and nothing else.
    private static DaemonResponse StatusResponse(
        string status)
        => DaemonResponse
            .OfStatus(
                status);
}
