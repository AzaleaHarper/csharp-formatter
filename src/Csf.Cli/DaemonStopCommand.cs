using System.Diagnostics;
using Csf.Daemon;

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
    private static readonly TimeSpan DefaultSocketGoneTimeout
        = TimeSpan.FromSeconds(
            10);

    private static readonly TimeSpan SocketPollInterval
        = TimeSpan.FromMilliseconds(
            50);

    public static async Task<int> RunAsync(
        CancellationToken cancellationToken,
        string? socketPath = null,
        TimeSpan? socketGoneTimeout = null)
    {
        var effectiveSocketGoneTimeout
            = socketGoneTimeout ?? DefaultSocketGoneTimeout;

        var effectiveSocketPath
            = socketPath ?? GlobalSocketPath.Resolve();

        // The socket file is how a live daemon advertises itself. Its absence means
        // nothing to stop — exit 0 with a note rather than try (and fail) to connect.
        if (NoDaemonListening(effectiveSocketPath))
        {
            await WriteNoDaemonRunningAsync();

            return 0;
        }

        await SendShutdownAsync(
            effectiveSocketPath,
            cancellationToken);

        // The daemon deletes its socket as it exits, so a vanished socket is the
        // robust proof the stop landed. A stale socket (no listener) never goes away;
        // treat that timeout as "there was no live daemon" rather than a hard error.
        if (await SocketDisappearedAsync(effectiveSocketGoneTimeout, effectiveSocketPath, cancellationToken))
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

    private static bool NoDaemonListening(
        string socketPath)
        => !File.Exists(socketPath);

    private static Task WriteNoDaemonRunningAsync()
        => Console
            .Error
            .WriteLineAsync(
                "csf daemon: no daemon running");

    private static async Task SendShutdownAsync(
        string socketPath,
        CancellationToken cancellationToken)
    {
        var daemonClient
            = DaemonClient.FromExplicitPath(
                socketPath);

        DaemonRequest daemonRequest
            = new(
                Check: false,
                Op: DaemonOp.Shutdown,
                Path: null,
                Workspace: null);

        // Best-effort: the shutdown reply races the server's teardown (SendAsync
        // converts a lost connection into an errored response), so the result is
        // intentionally discarded — the socket-gone wait below is the real signal.
        _
            = await daemonClient
                .SendAsync(
                    daemonRequest,
                    cancellationToken);
    }

    // Polls until the socket file is gone (the daemon released it on exit) or the
    // timeout elapses. Returns true when the daemon actually stopped, false when the
    // socket lingered (a stale file with no live daemon behind it).
    private static async Task<bool> SocketDisappearedAsync(
        TimeSpan socketGoneTimeout,
        string socketPath,
        CancellationToken cancellationToken)
    {
        var stopwatch
            = Stopwatch.StartNew();

        while (File.Exists(socketPath))
        {
            if (stopwatch.Elapsed >= socketGoneTimeout)
            {
                return false;
            }

            await Task.Delay(
                SocketPollInterval,
                cancellationToken);
        }

        return true;
    }
}
