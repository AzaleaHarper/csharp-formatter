namespace Csf.Daemon;

/// <summary>
/// Another daemon is serving the endpoint this one meant to bind. A server that loses the
/// race for an endpoint throws this from its start; the process exits quietly, leaving the
/// winner alone, where it would once have unlinked the winner's socket and lived on
/// unreachable.
/// </summary>
public sealed class DaemonEndpointInUseException
    : InvalidOperationException
{
    /// <summary>Creates the exception for <paramref name="endpoint"/>.</summary>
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
