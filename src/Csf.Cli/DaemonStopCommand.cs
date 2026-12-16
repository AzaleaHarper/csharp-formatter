using System.Diagnostics;
using Csf.Daemon;
using Csf.Daemon.Transport;

namespace Csf.Cli;

/// <summary>
/// Composition root for the hidden power-user verb <c>csf daemon --stop</c>
/// (slice 4 lifecycle). The daemon is immortal — it lives until killed, a
/// version-mismatch auto-restart, or this explicit stop — so <c>--stop</c> is the
/// ops control surface for taking it down by hand.
/// <para>
/// Unlike <see cref="DaemonStatusCommand"/> and <see cref="DaemonAdminCommand"/>,
/// this command deliberately does NOT auto-spawn: stopping a daemon that is not
/// running is a no-op, not a reason to start one. When no daemon is listening on
/// <see cref="GlobalSocketPath"/> it prints a friendly note to stderr and exits
/// <c>0</c> (success — the post-condition "no daemon running" already holds).
/// </para>
/// <para>
/// On a reachable daemon it sends <see cref="DaemonOp.Shutdown"/> and then waits for
/// the socket file to disappear — the daemon's real "I stopped" signal (its
/// <c>RunAsync</c> deletes the socket on exit). Gating on the socket, not the reply,
/// is deliberate: <c>op:shutdown</c> cancels the server which can close the
/// connection before the Ok response is flushed, exactly as
/// <see cref="DaemonAutoSpawn"/>'s stale-daemon path already assumes. A leftover
/// stale socket (file present, no listener) never disappears, so it falls through to
/// the same "no daemon running" outcome.
/// </para>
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
        var timeSpan
            = socketGoneTimeout
                ?? DefaultEndpointGoneTimeout;

        var effectiveEndpoint
            = socketPath
                ?? GlobalEndpoint.Current;

        // A listening endpoint is how a live daemon advertises itself (the socket file on
        // Unix, an accepting pipe on Windows). Nothing listening means nothing to stop —
        // exit 0 with a note rather than try (and fail) to connect.
        if (await NoDaemonListeningAsync(effectiveEndpoint, cancellationToken))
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
        if (shutdown.TimedOut)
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
        if (await EndpointDisappearedAsync(
            effectiveEndpoint,
            timeSpan,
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

    // Transport-agnostic "is a daemon listening?" — file-existence on Unix (byte-identical
    // to the original File.Exists check), a short connect-probe on the named-pipe transport.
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

        DaemonRequest daemonRequest
            = new(
                Check: false,
                Op: DaemonOp.Shutdown,
                Path: null,
                Workspace: null);

        // Best-effort: the shutdown reply races the server's teardown (ContactAsync
        // converts a lost connection into an errored response), so only a daemon that did
        // not answer in time is read from the result — the socket-gone wait is the real
        // signal that the stop landed.
        return await daemonClient
            .ContactAsync(
                daemonRequest,
                cancellationToken);
    }

    // Polls until the endpoint stops listening (the daemon released its socket / pipe on
    // exit) or the timeout elapses. Returns true when the daemon actually stopped, false
    // when it lingered (a stale Unix socket with no live daemon behind it).
    private static async Task<bool> EndpointDisappearedAsync(
        string endpoint,
        TimeSpan endpointGoneTimeout,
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
            if (stopwatch.Elapsed >= endpointGoneTimeout)
            {
                return false;
            }

            await Task
                .Delay(
                    EndpointPollInterval,
                    cancellationToken);
        }

        return true;
    }
}
