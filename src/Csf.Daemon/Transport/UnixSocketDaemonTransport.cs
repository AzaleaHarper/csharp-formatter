using System.Net.Sockets;

namespace Csf.Daemon.Transport;

/// <summary>
/// Server listener over a Unix domain socket: <see cref="Socket"/> +
/// <see cref="UnixDomainSocketEndPoint"/>, a <c>NetworkStream(ownsSocket: true)</c> per
/// accepted connection. <see cref="Start"/> takes the endpoint only when no daemon answers on
/// it: a socket file nobody answers on was left by a daemon that died and is unlinked; one
/// somebody answers on belongs to a running daemon and is left alone, and the start fails
/// with <see cref="DaemonEndpointInUseException"/>. The probe, the unlink and the bind happen
/// under the endpoint's bind lock (<see cref="EndpointLock"/>), so two daemons starting at
/// once cannot each unlink the other's socket. <see cref="Dispose"/> unlinks the socket file
/// only when this listener bound it.
/// </summary>
public sealed class UnixSocketDaemonListener
    : IDaemonListener
{
    private static readonly TimeSpan BindLockWait
        = TimeSpan
            .FromSeconds(
                5);

    private bool _isBound;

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

        // Only the socket this listener bound is its own to unlink: a listener that lost the
        // endpoint to another daemon must leave that daemon's socket in place.
        if (!_isBound)
        {
            return;
        }

        _isBound
            = false;

        DeleteSocketFile();

        DaemonPidFile
            .Delete(
                _socketPath);
    }

    /// <summary>
    /// Whether a daemon accepts connections on the socket at <paramref name="socketPath"/>.
    /// A connect to a Unix socket ends at once: accepted by a listener, or refused when the
    /// file has no listener behind it (the daemon died) or does not exist.
    /// </summary>
    public static bool SomeoneAnswers(
        string socketPath)
    {
        using Socket probe
            = new(
                AddressFamily.Unix,
                SocketType.Stream,
                ProtocolType.Unspecified);

        try
        {
            probe
                .Connect(
                    new UnixDomainSocketEndPoint(
                        socketPath));

            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    /// <inheritdoc/>
    /// <exception cref="DaemonEndpointInUseException">Another daemon answers on the endpoint.</exception>
    public void Start()
    {
        using var bindLock
            = EndpointLock
                .Acquire(
                    EndpointLock
                        .BindLockPath(
                            _socketPath),
                    BindLockWait);

        if (File.Exists(_socketPath))
        {
            if (SomeoneAnswers(_socketPath))
            {
                throw new DaemonEndpointInUseException(
                    _socketPath);
            }

            DeleteSocketFile();
        }

        Socket socket
            = new(
                AddressFamily.Unix,
                SocketType.Stream,
                ProtocolType.Unspecified);

        try
        {
            socket
                .Bind(
                    new UnixDomainSocketEndPoint(
                        _socketPath));

            socket
                .Listen();
        }
        catch (SocketException socketException)
        {
            socket
                .Dispose();

            if (socketException
                .SocketErrorCode
                == SocketError.AddressAlreadyInUse)
            {
                throw new DaemonEndpointInUseException(
                    _socketPath,
                    socketException);
            }

            throw;
        }

        _socket
            = socket;

        _isBound
            = true;

        DaemonPidFile
            .Write(
                _socketPath);
    }

    private void DeleteSocketFile()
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
