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
/// The result returned by the format delegate the server calls per request.
/// Kept in <c>Csf.Daemon</c> so the server has no dependency on <c>Csf.Cli</c>.
/// <see cref="EndOfLine"/> is <c>"crlf"</c> when the file's resolved
/// <c>end_of_line</c> is CRLF, null otherwise (LF is the default).
/// <see cref="InsertFinalNewline"/> mirrors <c>insert_final_newline</c>; null means
/// the default (true). <see cref="Utf8Bom"/> mirrors <c>charset = utf-8-bom</c>; null
/// means false. These fields are forwarded to <see cref="DaemonResponse"/> so the
/// client can choose the correct writer without re-resolving .editorconfig.
/// </summary>
public sealed record DaemonFormatResult(
    string? EndOfLine,
    string? ErrorMessage,
    string? FormattedText,
    bool? InsertFinalNewline,
    DaemonFormatStatus Status,
    bool? Utf8Bom);

/// <summary>
/// Status of a format operation, as seen by the daemon server.
/// </summary>
public enum DaemonFormatStatus
{
    Changed,
    Errored,
    NoChange,
}

/// <summary>
/// Unix domain socket server that accepts format requests and dispatches them.
/// Phase 2 holds a warm <see cref="WorkspaceSession"/> across requests and reloads only
/// when tracked files change (mtime-based invalidation). Each <c>op:"format"</c> request
/// invokes the injected <see cref="_formatDelegate"/>.
/// The daemon is a pure <c>path → formatted-text</c> service; all disk I/O
/// (writing the result) stays on the client side.
/// </summary>
public sealed class DaemonServer
    : IDisposable
{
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

    /// <summary>
    /// Delegate called to format a single file. Receives the absolute path,
    /// <paramref name="checkOnly"/> flag, and an optional <c>workspaceHint</c> from
    /// the request (used by multi-workspace delegates to route a request to the right
    /// <see cref="WorkspaceSession"/>; ignored by single-workspace delegates); returns
    /// a <see cref="DaemonFormatResult"/>. The server calls this per request; the
    /// delegate must be thread-safe (Phase 1: one connection at a time via the
    /// stateless path; Phase 4 adds concurrency).
    /// </summary>
    private readonly Func<
        string,
        bool,
        string?,
        CancellationToken,
        Task<DaemonFormatResult>>
            _formatDelegate;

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
    /// session so the next format request reloads the workspace. Null in Phase 1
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

    /// <summary>
    /// Produces the <see cref="IDaemonListener"/> the accept loop binds. Defaults to
    /// <see cref="UnixSocketDaemonTransportFactory"/> (the original Unix-socket
    /// behavior); production OS-selects and tests inject the named-pipe factory to
    /// exercise the Windows transport on this host. The server is transport-agnostic —
    /// it only ever sees the bidirectional <see cref="Stream"/> a connection yields.
    /// </summary>
    private readonly IDaemonTransportFactory _transportFactory;

    /// <summary>
    /// Optional delegate that supplies the current verify-mode counters for the
    /// <c>ping</c> response: the count of files sampled and the count of mismatches
    /// detected so far during this daemon's lifetime. Null when verify mode is disabled
    /// (counters are omitted from the wire, preserving protocol back-compat with
    /// pre-verify-mode clients). Wired to <see cref="VerifyStats"/> by the host.
    /// </summary>
    private readonly Func<(long Sampled, long Mismatches)>? _verifyInfo;

    private readonly string _workspaceRoot;

    /// <summary>
    /// For unit testing: initializes a server bound to an explicit socket path
    /// AND a single per-workspace root. This test ctor pre-dates the multi-workspace
    /// daemon and continues to back per-workspace tests; the public multi-workspace
    /// ctor (below) is for production composition.
    /// </summary>
    internal DaemonServer(
        Func<string, bool, string?, CancellationToken, Task<DaemonFormatResult>> formatDelegate,
        string socketPath,
        string workspaceRoot,
        string identity = "",
        TimeSpan? idleTimeout = null,
        DaemonRunHandler? runHandler = null,
        IDaemonTransportFactory? transportFactory = null,
        Func<(long Sampled, long Mismatches)>? verifyInfo = null)
    {
        _formatDelegate
            = formatDelegate;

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

        _verifyInfo
            = verifyInfo;

        _workspaceRoot
            = Path
                .GetFullPath(
                    workspaceRoot);
    }

    /// <summary>
    /// Multi-workspace ctor (#207 M1): binds <paramref name="globalSocketPath"/>
    /// directly as the listening socket. Per-workspace routing happens inside
    /// <paramref name="formatDelegate"/>, so the server itself holds no per-workspace
    /// root. <paramref name="identity"/> is the opaque build-identity string echoed on
    /// <c>op:ping</c> (the host computes it; the server never interprets it).
    /// <paramref name="sessionInfo"/> is an optional delegate that returns the
    /// pool's aggregate session info for the <c>ping</c> response.
    /// <paramref name="sessionInvalidate"/> is an optional callback the daemon
    /// invokes on <c>op:reload</c> — typically <c>WorkspaceSessionPool.InvalidateAll</c>.
    /// </summary>
    // `identity` is deliberately the LAST parameter, not in its alphabetical slot after
    // `globalSocketPath`: a leading `string identity` would give this ctor a
    // (Func, string, string) prefix identical to the internal test ctor
    // (formatDelegate, socketPath, workspaceRoot) and make every
    // `new DaemonServer(delegate, path, root)` call ambiguous (CS0121). Keeping it after
    // the TimeSpan? breaks the string-string collision. Per the alphabetize rule's own
    // exception, ordering yields to "would break callers".
    public DaemonServer(
        Func<string, bool, string?, CancellationToken, Task<DaemonFormatResult>> formatDelegate,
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
        Func<(long Sampled, long Mismatches)>? verifyInfo = null,
        string identity = "")
    {
        _formatDelegate
            = formatDelegate;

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

        _verifyInfo
            = verifyInfo;

        // Multi-workspace mode holds no single workspace root — per-request routing
        // happens inside formatDelegate via the request's workspaceHint. The ping
        // response's `Workspace` field is therefore empty in multi-workspace mode.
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
        // releases the pipe — the server no longer touches the filesystem directly.
        using var iDaemonListener
            = _transportFactory
                .CreateListener(
                    _socketPath);

        iDaemonListener
            .Start();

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
        }
    }

    private async Task IdleWatchdogAsync(
        TimeSpan idleTimeout,
        CancellationToken token)
    {
        // Check often enough to fire within ~10% of the configured idleTimeout —
        // with a floor of 100ms so short test-timeouts (≤1s) still get a few ticks
        // before claiming idle. The ceiling at 30s keeps very long timeouts from
        // sleeping past a real shutdown signal.
        var checkInterval
            = TimeSpan
                .FromMilliseconds(
                    Math
                        .Clamp(
                            idleTimeout.TotalMilliseconds / 10,
                            100,
                            30_000));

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
                _shutdownSource
                    .Cancel();

                return;
            }
        }
    }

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
                = await streamReader
                    .ReadLineAsync(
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
                = await HandleRequestAsync(
                    daemonRequest,
                    cancellationToken);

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

    // A response that carries its status and nothing else.
    private static DaemonResponse StatusResponse(
        string status)
        => new(
            Deferred: null,
            EndOfLine: null,
            Error: null,
            Evictions: null,
            Files: null,
            Identity: null,
            InsertFinalNewline: null,
            LoadedAt: null,
            MaxSessions: null,
            Sessions: null,
            Status: status,
            Text: null,
            Utf8Bom: null,
            VerifyMismatches: null,
            VerifySampled: null,
            Workspace: null);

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

    private async Task<DaemonResponse> HandleRequestAsync(
        DaemonRequest? daemonRequest,
        CancellationToken cancellationToken)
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
            DaemonOp.Format => await HandleFormatAsync(
                daemonRequest,
                cancellationToken),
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

            return new DaemonResponse(
                Deferred: null,
                EndOfLine: null,
                Error: null,
                Evictions: null,
                Files: null,
                Identity: null,
                InsertFinalNewline: null,
                LoadedAt: null,
                MaxSessions: null,
                Sessions: [
                    workspaceSessionInfo
                ],
                Status: DaemonStatus.Ok,
                Text: null,
                Utf8Bom: null,
                VerifyMismatches: null,
                VerifySampled: null,
                Workspace: null);
        }
        catch (Exception exception)
        {
            return ErrorResponse(
                exception.Message);
        }
    }

    private async Task<DaemonResponse> HandleFormatAsync(
        DaemonRequest daemonRequest,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(daemonRequest.Path))
        {
            return ErrorResponse(
                "format request missing path");
        }

        if ((RelativePathError(
                daemonRequest.Path)
                ?? RelativePathError(
                    daemonRequest.Workspace)) is { } relativePathError)
        {
            return relativePathError;
        }

        var absolutePath
            = Path
                .GetFullPath(
                    daemonRequest.Path);

        var daemonFormatResult
            = await _formatDelegate(
                absolutePath,
                daemonRequest.Check,
                daemonRequest.Workspace,
                cancellationToken);

        return daemonFormatResult
            .Status switch
        {
            DaemonFormatStatus.Changed => FormatResponse(
                daemonFormatResult,
                DaemonStatus.Changed),
            DaemonFormatStatus.Errored => ErrorResponse(
                daemonFormatResult.ErrorMessage ?? "format error"),
            DaemonFormatStatus.NoChange => FormatResponse(
                daemonFormatResult,
                DaemonStatus.NoChange),
            _ => ErrorResponse(
                $"unexpected format status: {daemonFormatResult
                    .Status}"),
        };
    }

    private static DaemonResponse FormatResponse(
        DaemonFormatResult daemonFormatResult,
        string status)
        => new(
            Deferred: null,
            EndOfLine: daemonFormatResult.EndOfLine,
            Error: null,
            Evictions: null,
            Files: null,
            Identity: null,
            InsertFinalNewline: daemonFormatResult.InsertFinalNewline,
            LoadedAt: null,
            MaxSessions: null,
            Sessions: null,
            Status: status,
            Text: daemonFormatResult.FormattedText,
            Utf8Bom: daemonFormatResult.Utf8Bom,
            VerifyMismatches: null,
            VerifySampled: null,
            Workspace: null);

    private DaemonResponse HandleListSessions()
    {
        var sessions
            = _sessionList
                ?.Invoke()
                ?? Array.Empty<WorkspaceSessionInfo>();

        return new DaemonResponse(
            Deferred: null,
            EndOfLine: null,
            Error: null,
            Evictions: null,
            Files: null,
            Identity: null,
            InsertFinalNewline: null,
            LoadedAt: null,
            MaxSessions: null,
            Sessions: sessions.ToArray(),
            Status: DaemonStatus.Ok,
            Text: null,
            Utf8Bom: null,
            VerifyMismatches: null,
            VerifySampled: null,
            Workspace: null);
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

        // Capture the verify counters in a single snapshot — calling _verifyInfo
        // twice would race against in-flight VerifyStats.Increment* writers and
        // could report inconsistent (Sampled, Mismatches) pairs to the client.
        var verifySnapshot
            = _verifyInfo
                ?.Invoke();

        return new DaemonResponse(
            Deferred: null,
            EndOfLine: null,
            Error: null,
            Evictions: poolSnapshot
                ?.Evictions,
            Files: poolSnapshot
                ?.TotalTrackedFiles,
            Identity: _identity,
            InsertFinalNewline: null,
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
            Utf8Bom: null,
            VerifyMismatches: verifySnapshot
                ?.Mismatches,
            VerifySampled: verifySnapshot
                ?.Sampled,
            Workspace: _workspaceRoot);
    }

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

        return new(
            Deferred: null,
            EndOfLine: null,
            Error: null,
            Evictions: null,
            Files: null,
            Identity: null,
            InsertFinalNewline: null,
            LoadedAt: null,
            MaxSessions: null,
            Sessions: null,
            Status: DaemonStatus.Ok,
            Text: null,
            Utf8Bom: null,
            VerifyMismatches: null,
            VerifySampled: null,
            Workspace: null);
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
            EndOfLine: null,
            Error: null,
            Evictions: null,
            Files: null,
            Identity: null,
            InsertFinalNewline: null,
            LoadedAt: null,
            MaxSessions: null,
            Sessions: sessions,
            Status: DaemonStatus.Ok,
            Text: null,
            Utf8Bom: null,
            VerifyMismatches: null,
            VerifySampled: null,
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
        => new(
            Deferred: null,
            EndOfLine: null,
            Error: message,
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

    private DaemonResponse HandleShutdown()
    {
        _shutdownSource
            .Cancel();

        return new DaemonResponse(
            Deferred: null,
            EndOfLine: null,
            Error: null,
            Evictions: null,
            Files: null,
            Identity: null,
            InsertFinalNewline: null,
            LoadedAt: null,
            MaxSessions: null,
            Sessions: null,
            Status: DaemonStatus.Ok,
            Text: null,
            Utf8Bom: null,
            VerifyMismatches: null,
            VerifySampled: null,
            Workspace: null);
    }
}
