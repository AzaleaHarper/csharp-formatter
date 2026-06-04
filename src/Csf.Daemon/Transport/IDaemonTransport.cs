namespace Csf.Daemon.Transport;

/// <summary>
/// Server side of a daemon transport: binds an OS endpoint and accepts client
/// connections as bidirectional <see cref="Stream"/>s. The protocol layer
/// (<see cref="DaemonSerializer"/> request/response framing) is OS-agnostic and
/// flows over whatever <see cref="Stream"/> <see cref="AcceptAsync"/> returns —
/// a Unix-socket <c>NetworkStream</c> or a <c>NamedPipeServerStream</c>.
/// <see cref="IDisposable.Dispose"/> releases the endpoint (unlinks the Unix
/// socket file; for named pipes there is nothing on disk to remove).
/// </summary>
public interface IDaemonListener
    : IDisposable
{
    /// <summary>
    /// Accepts one client connection and returns it as a bidirectional
    /// <see cref="Stream"/>. The caller owns the returned stream and disposes it
    /// when the connection is done. Throws <see cref="OperationCanceledException"/>
    /// when <paramref name="cancellationToken"/> fires.
    /// </summary>
    Task<Stream> AcceptAsync(
        CancellationToken cancellationToken);

    /// <summary>
    /// Binds/listens on the endpoint (Unix: bind + listen the socket; named pipe:
    /// create the first server instance). Must be called once before the first
    /// <see cref="AcceptAsync"/>.
    /// </summary>
    void Start();
}

/// <summary>
/// Client side of a daemon transport: connects to the daemon's OS endpoint and
/// returns a bidirectional <see cref="Stream"/> for the protocol round-trip.
/// </summary>
public interface IDaemonConnector
{
    /// <summary>
    /// Connects to the daemon and returns the connection as a bidirectional
    /// <see cref="Stream"/>. The caller owns and disposes the returned stream.
    /// When no daemon is listening, the implementation throws the transport's
    /// native "not listening" exception (Unix: <see cref="System.Net.Sockets.SocketException"/>;
    /// named pipe: <see cref="TimeoutException"/>) so the client's auto-spawn path
    /// — which keys off a failed connect — is preserved across transports.
    /// </summary>
    Task<Stream> ConnectAsync(
        CancellationToken cancellationToken);
}

/// <summary>
/// Pairs an endpoint identity with its OS-specific listener and connector. Injected
/// into <see cref="DaemonServer"/> and <see cref="DaemonClient"/> so production can
/// OS-select (Unix socket vs. named pipe) while tests force a single transport on
/// this host (the named-pipe transport runs over Unix domain sockets on Linux, so
/// the "Windows" path is exercised here).
/// </summary>
public interface IDaemonTransportFactory
{
    /// <summary>
    /// Creates a client connector for <paramref name="endpoint"/> (a Unix socket
    /// path or a named-pipe name, per the factory's OS).
    /// </summary>
    IDaemonConnector CreateConnector(
        string endpoint);

    /// <summary>
    /// Creates a server listener for <paramref name="endpoint"/> (a Unix socket
    /// path or a named-pipe name, per the factory's OS).
    /// </summary>
    IDaemonListener CreateListener(
        string endpoint);

    /// <summary>
    /// Transport-agnostic liveness probe: returns <c>true</c> when a daemon appears to
    /// be reachable at <paramref name="endpoint"/>. This replaces the Unix-only
    /// <c>File.Exists(socketPath)</c> readiness poll in the auto-spawn / stop paths so
    /// they work on any transport. The Unix implementation keeps the original
    /// file-existence semantics (a stale socket file still reads as "present", which the
    /// callers already tolerate); the named-pipe implementation attempts a short connect,
    /// since a pipe has no on-disk presence.
    /// </summary>
    Task<bool> IsListeningAsync(
        string endpoint,
        CancellationToken cancellationToken);
}
