using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Csf.Daemon.Transport;

/// <summary>
/// Server listener over a named pipe, the Windows transport; .NET implements a named pipe
/// over a Unix domain socket on Linux, so it runs and is tested there too. Each
/// <see cref="AcceptAsync"/> waits for one client on the pending instance and creates the
/// next as soon as that client connects, so concurrent clients each get an instance and one
/// always holds the pipe name. A pipe is a kernel object, not a file: <see cref="Dispose"/>
/// has nothing to unlink and releases the pending instance only.
/// </summary>
public sealed class NamedPipeDaemonListener
    : IDaemonListener
{
    // The instance the next client connects to. On Unix all instances of a name share one
    // listening socket, closed with the last of them: without a pending instance, a handler
    // that finished before the accept loop came back would close it and reset a client that
    // had just connected.
    private NamedPipeServerStream? _pendingInstance;

    private readonly string _pipeName;

    /// <summary>Listens on the bare pipe name; clients connect to <c>\\.\pipe\{pipeName}</c>.</summary>
    public NamedPipeDaemonListener(
        string pipeName)
        => _pipeName = pipeName;

    /// <inheritdoc/>
    public async Task<Stream> AcceptAsync(
        CancellationToken cancellationToken)
    {
        var namedPipeServerStream
            = _pendingInstance
                ??= CreateInstance();

        try
        {
            await namedPipeServerStream
                .WaitForConnectionAsync(
                    cancellationToken);
        }
        catch
        {
            await namedPipeServerStream
                .DisposeAsync();

            _pendingInstance
                = null;

            throw;
        }

        // The next instance exists before this one reaches its handler, which may finish
        // the request and dispose it before the loop calls AcceptAsync again.
        try
        {
            _pendingInstance
                = CreateInstance();
        }
        catch
        {
            // The client that just connected is still served; the next AcceptAsync
            // creates the instance again and reports a lasting failure there.
            _pendingInstance
                = null;
        }

        return namedPipeServerStream;
    }

    /// <inheritdoc/>
    public void Dispose()
        => _pendingInstance
            ?.Dispose();

    /// <inheritdoc/>
    /// <remarks>
    /// The first instance claims the pipe name (on Unix it binds the listening socket),
    /// so a client can connect as soon as the daemon starts, before its accept loop runs,
    /// as with the Unix transport's eager bind.
    /// </remarks>
    public void Start()
        => _pendingInstance ??= CreateInstance();

    private NamedPipeServerStream CreateInstance()
    {
        // PipeOptions.Asynchronous, or WaitForConnectionAsync blocks a thread;
        // MaxAllowedServerInstances, so concurrent clients are served in parallel.
        if (!OperatingSystem.IsWindows())
        {
            return new NamedPipeServerStream(
                _pipeName,
                PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous);
        }

        return CreateWindowsInstance();
    }

    // Full control for the current user only, as the Unix socket's 0600 mode gives. Its own
    // method because PipeSecurity is a Windows-only API.
    [SupportedOSPlatform("windows")]
    private NamedPipeServerStream CreateWindowsInstance()
    {
        PipeSecurity pipeSecurity
            = new();

        var securityIdentifier
            = WindowsIdentity
                .GetCurrent()
                .User
                ?? throw new InvalidOperationException(
                    "Could not resolve the current Windows user SID for the daemon pipe ACL.");

        pipeSecurity
            .AddAccessRule(
                new PipeAccessRule(
                    securityIdentifier,
                    PipeAccessRights.FullControl,
                    AccessControlType.Allow));

        return NamedPipeServerStreamAcl
            .Create(
                _pipeName,
                PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,
                inBufferSize: 0,
                outBufferSize: 0,
                pipeSecurity);
    }
}

/// <summary>
/// Client connector over a named pipe. A connect that times out throws
/// <see cref="TimeoutException"/>, this transport's "no daemon" signal, which
/// <see cref="DaemonClient.SendAsync"/> turns into an errored response for the auto-spawn.
/// </summary>
public sealed class NamedPipeDaemonConnector
    : IDaemonConnector
{
    // Short, so "no daemon" is known quickly; long enough to ride out the window in which
    // a just-spawned daemon has created its first instance but not yet waited on it.
    private static readonly TimeSpan ConnectTimeout
        = TimeSpan
            .FromMilliseconds(
                500);

    private readonly string _pipeName;

    public NamedPipeDaemonConnector(
        string pipeName)
        => _pipeName = pipeName;

    /// <inheritdoc/>
    public async Task<Stream> ConnectAsync(
        CancellationToken cancellationToken)
    {
        NamedPipeClientStream namedPipeClientStream
            = new(
                ".",
                _pipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous);

        try
        {
            await namedPipeClientStream
                .ConnectAsync(
                    (int)ConnectTimeout
                        .TotalMilliseconds,
                    cancellationToken);
        }
        catch
        {
            await namedPipeClientStream
                .DisposeAsync();

            throw;
        }

        return namedPipeClientStream;
    }
}

/// <summary>
/// The named-pipe listener and connector; the endpoint is the bare pipe name
/// (<see cref="GlobalEndpoint.WindowsPipeName"/>).
/// </summary>
public sealed class NamedPipeDaemonTransportFactory
    : IDaemonTransportFactory
{
    /// <inheritdoc/>
    public IDaemonConnector CreateConnector(
        string endpoint)
        => new NamedPipeDaemonConnector(
            endpoint);

    /// <inheritdoc/>
    public IDaemonListener CreateListener(
        string endpoint)
        => new NamedPipeDaemonListener(
            endpoint);

    /// <inheritdoc/>
    public Task<bool> IsListeningAsync(
        string endpoint,
        CancellationToken cancellationToken)
        => DaemonEndpointProbe
            .IsListeningAsync(
                CreateConnector(
                    endpoint),
                cancellationToken);
}
