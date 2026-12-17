namespace Csf.Daemon.Transport;

/// <summary>
/// The transport for this OS: named pipes on Windows, Unix domain sockets elsewhere, chosen
/// by the same test as <see cref="GlobalEndpoint.Current"/> so the endpoint string and its
/// transport agree.
/// </summary>
public static class DaemonTransport
{
    /// <summary>The transport factory for the current OS.</summary>
    public static IDaemonTransportFactory Default
        => OperatingSystem.IsWindows()
            ? new NamedPipeDaemonTransportFactory()
            : new UnixSocketDaemonTransportFactory();
}
