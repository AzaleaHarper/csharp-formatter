using Csf.Daemon;
using Csf.Daemon.Transport;

namespace Csf.Cli;

/// <summary>
/// <c>csf daemon --stop</c>: the way to take the daemon down by hand, since it otherwise
/// lives until killed or replaced after a rebuild. Unlike the other daemon verbs it never
/// spawns: no daemon listening is the state asked for, and exits 0. A live daemon is sent
/// <see cref="DaemonOp.Shutdown"/> and then waited for by its endpoint going away, not by
/// its reply: the shutdown cancels the server, which can close the connection before the
/// reply is flushed.
/// </summary>
public static class DaemonStopCommand
{
    private static readonly TimeSpan DefaultEndpointGoneTimeout
        = TimeSpan
            .FromSeconds(
                10);

    private static readonly TimeSpan EndpointPollInterval
        = TimeSpan
            .FromMilliseconds(
                50);

    public static async Task<int> RunAsync(
        CancellationToken cancellationToken,
        TimeSpan? socketGoneTimeout = null,
        string? socketPath = null)
    {
        var endpointGoneTimeout
            = socketGoneTimeout
                ?? DefaultEndpointGoneTimeout;

        var effectiveEndpoint
            = socketPath
                ?? GlobalEndpoint.Current;

        // A listening endpoint is how a live daemon advertises itself (the socket file on
        // Unix, an accepting pipe on Windows). Nothing listening means nothing to stop —
        // exit 0 with a note rather than try (and fail) to connect.
        if (await NoDaemonListeningAsync(
            effectiveEndpoint,
            cancellationToken))
        {
            await WriteNoDaemonRunningAsync();

            return 0;
        }

        var shutdown
            = await SendShutdownAsync(
                effectiveEndpoint,
                cancellationToken);

        // A daemon that took the connection and never answered will not stop on request;
        // say so, with the process to end, rather than wait for an endpoint that stays.
        if (shutdown
            .TimedOut)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"csf daemon: {DaemonUnresponsive.Describe(effectiveEndpoint, shutdown.Response.Error)}");

            return 1;
        }

        // The daemon releases its endpoint as it exits, so an endpoint that stops listening
        // is the robust proof the stop landed. A stale endpoint (no listener) never goes
        // away; treat that timeout as "there was no live daemon" rather than a hard error.
        if (await EndpointGone
            .WithinAsync(
                effectiveEndpoint,
                EndpointPollInterval,
                endpointGoneTimeout,
                cancellationToken))
        {
            Console
                .Out
                .WriteLine(
                    "csf daemon: stopped");

            return 0;
        }

        await WriteNoDaemonRunningAsync();

        return 0;
    }

    // Transport-agnostic "is a daemon listening?": a connect and a ping on either transport.
    private static async Task<bool> NoDaemonListeningAsync(
        string endpoint,
        CancellationToken cancellationToken)
        => !await DaemonTransport
            .Default
            .IsListeningAsync(
                endpoint,
                cancellationToken);

    private static Task WriteNoDaemonRunningAsync()
        => Console
            .Error
            .WriteLineAsync(
                "csf daemon: no daemon running");

    private static async Task<DaemonContact> SendShutdownAsync(
        string endpoint,
        CancellationToken cancellationToken)
    {
        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    socketPath: endpoint,
                    transportFactory: DaemonTransport.Default);

        var daemonRequest
            = DaemonRequest
                .Control(
                    DaemonOp.Shutdown);

        // The reply races the server's teardown (ContactAsync turns a lost connection into an
        // errored response), so only a timeout is read from it; the endpoint going away is the
        // signal that the stop landed.
        return await daemonClient
            .ContactAsync(
                daemonRequest,
                cancellationToken);
    }
}
