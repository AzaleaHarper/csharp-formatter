using System.Net.Sockets;

namespace Csf.Daemon.Transport;

/// <summary>
/// Server listener over a Unix domain socket. This is the daemon's original
/// transport, moved behind <see cref="IDaemonListener"/> unchanged: same
/// <see cref="Socket"/> + <see cref="UnixDomainSocketEndPoint"/>, same stale-socket
/// cleanup on <see cref="Start"/> and <see cref="Dispose"/>, same
/// <c>NetworkStream(ownsSocket: true)</c> per accepted connection.
/// </summary>
public sealed class UnixSocketDaemonListener
    : IDaemonListener
{
    private Socket? _socket;

    private readonly string _socketPath;

    /// <summary>
    /// Creates a listener bound (on <see cref="Start"/>) to <paramref name="socketPath"/>.
    /// </summary>
    public UnixSocketDaemonListener(
        string socketPath)
        => _socketPath = UnixSocketPathLimit.Check(socketPath);

    /// <inheritdoc/>
    public async Task<Stream> AcceptAsync(
        CancellationToken cancellationToken)
    {
        var socket
            = _socket
                ?? throw new InvalidOperationException(
                    "Start() must be called before AcceptAsync().");

        var connection
            = await socket
                .AcceptAsync(
                    cancellationToken);

        return new NetworkStream(
            connection,
            ownsSocket: true);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _socket
            ?.Dispose();

        _socket
            = null;

        CleanStaleSocket();
    }

    /// <inheritdoc/>
    public void Start()
    {
        CleanStaleSocket();

        _socket
            = new Socket(
                AddressFamily.Unix,
                SocketType.Stream,
                ProtocolType.Unspecified);

        _socket
            .Bind(
                new UnixDomainSocketEndPoint(
                    _socketPath));

        _socket
            .Listen();
    }

    private void CleanStaleSocket()
    {
        if (File.Exists(_socketPath))
        {
            File
                .Delete(
                    _socketPath);
        }
    }
}

/// <summary>
/// Client connector over a Unix domain socket. Mirrors the daemon's original client
/// connect path: <see cref="Socket"/> + <see cref="UnixDomainSocketEndPoint"/>,
/// returning a <c>NetworkStream(ownsSocket: true)</c> so disposing the stream closes
/// the socket. A connect to a missing socket throws <see cref="SocketException"/> —
/// the signal the client's auto-spawn path keys off (unchanged from before).
/// </summary>
public sealed class UnixSocketDaemonConnector
    : IDaemonConnector
{
    private readonly string _socketPath;

    /// <summary>
    /// Creates a connector targeting <paramref name="socketPath"/>.
    /// </summary>
    public UnixSocketDaemonConnector(
        string socketPath)
        => _socketPath = socketPath;

    /// <inheritdoc/>
    public async Task<Stream> ConnectAsync(
        CancellationToken cancellationToken)
    {
        Socket socket
            = new(
                AddressFamily.Unix,
                SocketType.Stream,
                ProtocolType.Unspecified);

        try
        {
            await socket
                .ConnectAsync(
                    new UnixDomainSocketEndPoint(
                        _socketPath),
                    cancellationToken);
        }
        catch
        {
            socket
                .Dispose();

            throw;
        }

        return new NetworkStream(
            socket,
            ownsSocket: true);
    }
}

/// <summary>
/// Factory producing the Unix-domain-socket listener and connector. The
/// <c>endpoint</c> string is the absolute socket path
/// (<see cref="GlobalSocketPath"/> / <see cref="SocketPath"/>).
/// </summary>
public sealed class UnixSocketDaemonTransportFactory
    : IDaemonTransportFactory
{
    /// <inheritdoc/>
    public IDaemonConnector CreateConnector(
        string endpoint)
        => new UnixSocketDaemonConnector(
            endpoint);

    /// <inheritdoc/>
    public IDaemonListener CreateListener(
        string endpoint)
        => new UnixSocketDaemonListener(
            endpoint);

    /// <inheritdoc/>
    // Unchanged Unix semantics: the socket file's presence is the readiness signal the
    // auto-spawn / stop paths have always polled. A stale socket (file present, no
    // listener) still reads as "listening" here — exactly as before — and the callers'
    // gone-timeout handles that case.
    public Task<bool> IsListeningAsync(
        string endpoint,
        CancellationToken cancellationToken)
        => Task
            .FromResult(
                File
                    .Exists(
                        endpoint));
}
