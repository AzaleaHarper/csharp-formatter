using System.Net.Sockets;

namespace Csf.Daemon;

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
    /// Delegate called to format a single file. Receives the absolute path and
    /// <paramref name="checkOnly"/> flag; returns a <see cref="DaemonFormatResult"/>.
    /// The server calls this per request; the delegate must be thread-safe (Phase 1:
    /// one connection at a time via the stateless path; Phase 4 adds concurrency).
    /// </summary>
    private readonly Func<string, bool, CancellationToken, Task<DaemonFormatResult>> _formatDelegate;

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
    /// Optional delegate that supplies session metadata for the <c>ping</c> response:
    /// the ISO-8601 workspace load time and the tracked-file count. Null in Phase 1
    /// (stateless server — reports the request time as <c>loadedAt</c> and no file count).
    /// Phase 2 wires this to <see cref="WorkspaceSession"/> so clients can tell how
    /// fresh the warm session is.
    /// </summary>
    private readonly Func<(string? LoadedAt, int? Files)>? _sessionInfo;

    private readonly CancellationTokenSource _shutdownSource
        = new();

    private readonly string _socketPath;

    private readonly string _workspaceRoot;

    /// <summary>
    /// Initializes a server bound to the socket path derived from
    /// <paramref name="workspaceRoot"/> using the provided format delegate.
    /// <paramref name="sessionInfo"/> is an optional delegate that returns the session's
    /// load time and tracked-file count for the <c>ping</c> response; pass null to use
    /// the stateless (Phase 1) behavior. <paramref name="sessionInvalidate"/> is an
    /// optional callback that drops the warm session on <c>op:reload</c>; pass null
    /// when there is no warm session to invalidate.
    /// </summary>
    public DaemonServer(
        Func<string, bool, CancellationToken, Task<DaemonFormatResult>> formatDelegate,
        string workspaceRoot,
        Func<(string? LoadedAt, int? Files)>? sessionInfo = null,
        Action? sessionInvalidate = null)
    {
        _formatDelegate
            = formatDelegate;

        _sessionInfo
            = sessionInfo;

        _sessionInvalidate
            = sessionInvalidate;

        _workspaceRoot
            = Path.GetFullPath(
                workspaceRoot);

        _socketPath
            = Csf
                .Daemon
                .SocketPath
                .For(
                    _workspaceRoot);
    }

    /// <summary>
    /// For unit testing: initializes a server bound to an explicit socket path
    /// instead of deriving it from a workspace root.
    /// </summary>
    internal DaemonServer(
        Func<string, bool, CancellationToken, Task<DaemonFormatResult>> formatDelegate,
        string socketPath,
        string workspaceRoot)
    {
        _formatDelegate
            = formatDelegate;

        _sessionInfo
            = null;

        _sessionInvalidate
            = null;

        _socketPath
            = socketPath;

        _workspaceRoot
            = Path.GetFullPath(
                workspaceRoot);
    }

    /// <summary>
    /// The absolute path of the Unix domain socket this server is bound to.
    /// </summary>
    public string SocketPath
        => _socketPath;

    /// <inheritdoc/>
    public void Dispose()
        => _shutdownSource
            .Dispose();

    /// <summary>
    /// Starts the accept loop. Returns only when a <c>shutdown</c> request is
    /// received or <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    public async Task RunAsync(
        CancellationToken cancellationToken = default)
    {
        using var linkedSource
            = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _shutdownSource
                    .Token);

        var linkedToken
            = linkedSource
                .Token;

        CleanStaleSocket();

        using Socket socket
            = new(
                AddressFamily.Unix,
                SocketType.Stream,
                ProtocolType.Unspecified);

        socket
            .Bind(
                new UnixDomainSocketEndPoint(
                    _socketPath));

        socket
            .Listen();

        try
        {
            while (!linkedToken
                .IsCancellationRequested)
            {
                var connection
                    = await socket
                        .AcceptAsync(
                            linkedToken);

                _
                    = HandleConnectionAsync(
                        connection,
                        linkedToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.

        }
        finally
        {
            CleanStaleSocket();
        }
    }

    private void CleanStaleSocket()
    {
        if (File.Exists(_socketPath))
        {
            File.Delete(
                _socketPath);
        }
    }

    private static DaemonResponse ErrorResponse(
        string message)
        => new(
            EndOfLine: null,
            Error: message,
            Files: null,
            InsertFinalNewline: null,
            LoadedAt: null,
            Status: DaemonStatus.Errored,
            Text: null,
            Utf8Bom: null,
            Workspace: null);

    private static DaemonResponse FormatResponse(
        string status,
        DaemonFormatResult daemonFormatResult)
        => new(
            EndOfLine: daemonFormatResult
                .EndOfLine,
            Error: null,
            Files: null,
            InsertFinalNewline: daemonFormatResult
                .InsertFinalNewline,
            LoadedAt: null,
            Status: status,
            Text: daemonFormatResult
                .FormattedText,
            Utf8Bom: daemonFormatResult
                .Utf8Bom,
            Workspace: null);

    private async Task HandleConnectionAsync(
        Socket connection,
        CancellationToken cancellationToken)
    {
        await using NetworkStream networkStream
            = new(
                connection,
                ownsSocket: true);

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

        try
        {
            var line
                = await reader
                    .ReadLineAsync(
                        cancellationToken);

            var daemonRequest
                = DaemonSerializer.DeserializeRequest(
                    line);

            var daemonResponse
                = await HandleRequestAsync(
                    daemonRequest,
                    cancellationToken);

            await writer
                .WriteLineAsync(
                    DaemonSerializer.SerializeResponse(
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
                        ex
                            .Message);

                await writer
                    .WriteLineAsync(
                        DaemonSerializer.SerializeResponse(
                            errorResponse));
            }
            catch
            {
                // Best-effort: if we can't write the error, silently drop it.

            }
        }
    }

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
            DaemonOp.Format => await HandleFormatAsync(
                daemonRequest,
                cancellationToken),
            DaemonOp.Ping => HandlePing(),
            DaemonOp.Reload => HandleReload(),
            DaemonOp.Shutdown => HandleShutdown(),
            _ => ErrorResponse(
                $"unknown op: {daemonRequest
                    .Op}"),
        };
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

        var absolutePath
            = Path.GetFullPath(
                daemonRequest
                    .Path);

        var daemonFormatResult
            = await _formatDelegate(
                absolutePath,
                daemonRequest
                    .Check,
                cancellationToken);

        return daemonFormatResult
            .Status switch
        {
            DaemonFormatStatus.Changed => FormatResponse(
                DaemonStatus.Changed,
                daemonFormatResult),
            DaemonFormatStatus.Errored => ErrorResponse(
                daemonFormatResult.ErrorMessage ?? "format error"),
            DaemonFormatStatus.NoChange => FormatResponse(
                DaemonStatus.NoChange,
                daemonFormatResult),
            _ => ErrorResponse(
                $"unexpected format status: {daemonFormatResult
                    .Status}"),
        };
    }

    private DaemonResponse HandlePing()
    {
        var (
            sessionLoadedAt,
            sessionFiles)
            = _sessionInfo is not null
                ? _sessionInfo()
                : (DateTimeOffset.UtcNow.ToString("o"), (int?)null);

        return new DaemonResponse(
            EndOfLine: null,
            Error: null,
            Files: sessionFiles,
            InsertFinalNewline: null,
            LoadedAt: sessionLoadedAt,
            Status: DaemonStatus.Ok,
            Text: null,
            Utf8Bom: null,
            Workspace: _workspaceRoot);
    }

    private DaemonResponse HandleReload()
    {
        _sessionInvalidate?.Invoke();

        return new(
            EndOfLine: null,
            Error: null,
            Files: null,
            InsertFinalNewline: null,
            LoadedAt: null,
            Status: DaemonStatus.Ok,
            Text: null,
            Utf8Bom: null,
            Workspace: null);
    }

    private DaemonResponse HandleShutdown()
    {
        _shutdownSource
            .Cancel();

        return new DaemonResponse(
            EndOfLine: null,
            Error: null,
            Files: null,
            InsertFinalNewline: null,
            LoadedAt: null,
            Status: DaemonStatus.Ok,
            Text: null,
            Utf8Bom: null,
            Workspace: null);
    }
}
