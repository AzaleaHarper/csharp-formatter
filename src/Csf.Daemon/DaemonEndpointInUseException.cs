namespace Csf.Daemon;

/// <summary>
/// Another daemon is serving the endpoint this one meant to bind. A server that loses the
/// race for an endpoint throws this from its start and exits quietly, leaving the winner
/// and its socket alone.
/// </summary>
public sealed class DaemonEndpointInUseException
    : InvalidOperationException
{
    public DaemonEndpointInUseException(
        string endpoint,
        Exception? innerException = null)
        : base(
            $"another csf daemon is serving '{endpoint}'",
            innerException)
        => Endpoint = endpoint;

    /// <summary>The endpoint another daemon serves.</summary>
    public string Endpoint { get; }
}
