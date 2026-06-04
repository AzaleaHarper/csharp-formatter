namespace Csf.Daemon.Transport;

/// <summary>
/// Production transport selection: the OS-appropriate
/// <see cref="IDaemonTransportFactory"/> — named pipes on Windows, Unix domain
/// sockets everywhere else. Paired with <see cref="GlobalEndpoint.Current"/>, which
/// selects the matching endpoint identity by the same <see cref="OperatingSystem.IsWindows"/>
/// check, so the transport and the endpoint string always agree. Tests bypass this
/// and inject a specific factory directly to force a transport on this host.
/// </summary>
public static class DaemonTransport
{
    /// <summary>
    /// The transport factory for the current OS.
    /// </summary>
    public static IDaemonTransportFactory Default
        => OperatingSystem.IsWindows()
            ? new NamedPipeDaemonTransportFactory()
            : new UnixSocketDaemonTransportFactory();
}
