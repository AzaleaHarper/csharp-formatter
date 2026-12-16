namespace Csf.Daemon;

/// <summary>
/// Why <see cref="DaemonServer.RunAsync"/> returned. The daemon's last log line names it, so a
/// log that ends without one means the process died rather than stopped.
/// </summary>
public enum DaemonStopReason
{
    /// <summary>No run came within the configured idle timeout.</summary>
    IdleTimeout,
    /// <summary>A client sent the <c>shutdown</c> op (<c>csf daemon --stop</c>).</summary>
    ShutdownRequested,
    /// <summary>The process was cancelled from outside (Ctrl-C or a host signal).</summary>
    Cancelled,
}
