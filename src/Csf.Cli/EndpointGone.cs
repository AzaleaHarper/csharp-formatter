using System.Diagnostics;
using Csf.Daemon.Transport;

namespace Csf.Cli;

/// <summary>
/// Waits for a daemon endpoint to stop listening: the socket file gone on Unix, the pipe
/// closed on Windows, which is how a daemon that exits signals it has released the endpoint.
/// </summary>
internal static class EndpointGone
{
    /// <summary>
    /// True when <paramref name="endpoint"/> stopped listening within <paramref name="timeout"/>,
    /// polled every <paramref name="pollInterval"/>; false when it lingered (a stale Unix socket
    /// with no live daemon behind it never goes away by itself).
    /// </summary>
    public static async Task<bool> WithinAsync(
        string endpoint,
        TimeSpan pollInterval,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var stopwatch
            = Stopwatch.StartNew();

        while (await DaemonTransport
            .Default
            .IsListeningAsync(
                endpoint,
                cancellationToken))
        {
            if (stopwatch.Elapsed >= timeout)
            {
                return false;
            }

            await Task
                .Delay(
                    pollInterval,
                    cancellationToken);
        }

        return true;
    }
}
