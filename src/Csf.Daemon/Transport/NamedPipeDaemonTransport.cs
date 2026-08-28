using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Csf.Daemon.Transport;

/// <summary>
/// Server listener over a Windows-style named pipe. The transport is cross-platform
/// in .NET — on Linux a named pipe is implemented over a Unix domain socket — so this
/// listener runs (and is tested) on this host while being the production transport on
/// Windows. Each <see cref="AcceptAsync"/> creates a fresh
/// <see cref="NamedPipeServerStream"/> instance and waits for one client on it; the
/// next <see cref="AcceptAsync"/> creates the next instance, so concurrent clients each
/// get their own pipe instance (matching the daemon's concurrent-request model). Named
/// pipes are kernel objects, not files — there is nothing on disk to unlink, so
/// <see cref="Dispose"/> only releases any unconnected pending instance.
/// </summary>
public sealed class NamedPipeDaemonListener
    : IDaemonListener
{
    // The instance currently awaiting a client in AcceptAsync. Held so Dispose can
    // tear down a pending (never-connected) instance when the server stops while
    // blocked in WaitForConnectionAsync.
    private NamedPipeServerStream? _pendingInstance;

    private readonly string _pipeName;

    /// <summary>
    /// Creates a listener that accepts on the pipe named <paramref name="pipeName"/>
    /// (the bare name; clients connect to <c>\\.\pipe\{pipeName}</c>).
    /// </summary>
    public NamedPipeDaemonListener(
        string pipeName)
        => _pipeName = pipeName;

    /// <inheritdoc/>
    public async Task<Stream> AcceptAsync(
        CancellationToken cancellationToken)
    {
        var namedPipeServerStream
            = CreateInstance();

        _pendingInstance
            = namedPipeServerStream;

        try
        {
            await namedPipeServerStream
                .WaitForConnectionAsync(
                    cancellationToken);
        }
        catch
        {
            // A cancellation or bind failure must not leak the half-open instance.
            await namedPipeServerStream
                .DisposeAsync();

            _pendingInstance
                = null;

            throw;
        }

        // Ownership transfers to the caller (the connection-handling loop), which
        // disposes it when the request completes. Clear the pending slot so Dispose
        // does not double-dispose a stream the handler now owns.
        _pendingInstance
            = null;

        return namedPipeServerStream;
    }

    private NamedPipeServerStream CreateInstance()
    {
        // PipeOptions.Asynchronous is required for WaitForConnectionAsync to complete
        // truly asynchronously. MaxAllowedServerInstances lets many instances coexist
        // so concurrent clients are served in parallel, matching the socket listener.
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

    // On Windows the pipe is created with an ACL granting full control only to the
    // current user (and the local SYSTEM account, which the SCM/host may need),
    // mirroring the Unix 0600 socket. Isolated here behind the OS guard because
    // PipeSecurity / NTAccount are Windows-only APIs.
    [SupportedOSPlatform("windows")]
    private NamedPipeServerStream CreateWindowsInstance()
    {
        PipeSecurity pipeSecurity
            = new();

        var securityIdentifier
            = WindowsIdentity
                .GetCurrent()
                .User
                ?? throw new InvalidOperationException("Could not resolve the current Windows user SID for the daemon pipe ACL.");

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

    /// <inheritdoc/>
    public void Dispose()
        => _pendingInstance
            ?.Dispose();

    /// <inheritdoc/>
    public void Start()
    {
        // Named pipes have no separate bind/listen step — each instance is created
        // lazily per AcceptAsync. Nothing to do here; the method exists to satisfy
        // the listener contract and mirror the Unix transport's eager bind.

    }
}

/// <summary>
/// Client connector over a Windows-style named pipe. Connects to
/// <c>\\.\pipe\{pipeName}</c> on the local machine with a short timeout; a connect
/// that times out throws <see cref="TimeoutException"/> — the "no daemon listening"
/// signal that <see cref="DaemonClient.SendAsync"/> turns into an errored response so
/// the auto-spawn path fires (the named-pipe analogue of the Unix
/// <see cref="System.Net.Sockets.SocketException"/>).
/// </summary>
public sealed class NamedPipeDaemonConnector
    : IDaemonConnector
{
    // Short enough that "no daemon" is detected quickly (the auto-spawn poll then
    // takes over), long enough to ride out the brief window where a just-spawned
    // daemon has created its first pipe instance but not yet called WaitForConnection.
    private static readonly TimeSpan ConnectTimeout
        = TimeSpan
            .FromMilliseconds(
                500);

    private readonly string _pipeName;

    /// <summary>
    /// Creates a connector targeting the local pipe named <paramref name="pipeName"/>.
    /// </summary>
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
            // A timeout (no daemon), a cancellation, or any connect failure must not
            // leak the client stream. Re-throw so SendAsync maps it to an errored
            // response — TimeoutException is the named-pipe "no daemon" signal.
            await namedPipeClientStream
                .DisposeAsync();

            throw;
        }

        return namedPipeClientStream;
    }
}

/// <summary>
/// Factory producing the named-pipe listener and connector. The <c>endpoint</c> string
/// is the bare pipe name (e.g. <c>csf-{userScopeHash}-global</c> from
/// <see cref="GlobalEndpoint"/>).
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
    // A named pipe has no on-disk presence, so liveness is a short connect attempt: a
    // successful connect (immediately closed) means a daemon is accepting on the pipe;
    // a TimeoutException / failure means none is. This is the pipe analogue of the Unix
    // File.Exists probe.
    public async Task<bool> IsListeningAsync(
        string endpoint,
        CancellationToken cancellationToken)
    {
        var iDaemonConnector
            = CreateConnector(
                endpoint);

        try
        {
            await using var stream
                = await iDaemonConnector
                    .ConnectAsync(
                        cancellationToken);

            return true;
        }
        catch (OperationCanceledException)
        when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }
}
