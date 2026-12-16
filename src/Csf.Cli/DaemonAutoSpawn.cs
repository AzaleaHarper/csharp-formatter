using System.Diagnostics;
using System.Net.Sockets;
using Csf.Daemon;
using Csf.Daemon.Transport;

namespace Csf.Cli;

/// <summary>
/// Bridges a programmatic caller to the shared multi-workspace daemon (#207 M1).
/// The caller asks for a <see cref="DaemonClient"/>; if a daemon is already listening
/// on the global endpoint (<see cref="GlobalSocketPath"/> on Unix) it is reused, otherwise
/// <c>csf daemon</c> is spawned as a detached child process and the endpoint is awaited.
/// Per-workspace routing happens inside the daemon, so no <c>--workspace</c> flag
/// is forwarded by auto-spawn.
/// Lives in <c>Csf.Cli</c> because spawning the csf binary is a CLI concern; the
/// daemon library itself stays free of <see cref="Process"/> and child-process plumbing.
/// </summary>
public static class DaemonAutoSpawn
{
    private static readonly TimeSpan DefaultEndpointWaitTimeout
        = TimeSpan
            .FromSeconds(
                10);

    private static readonly TimeSpan EndpointPollInterval
        = TimeSpan
            .FromMilliseconds(
                50);

    /// <summary>
    /// Resolves the absolute path of the currently running csf executable
    /// (<see cref="Environment.ProcessPath"/>) — the spawn target for an
    /// auto-spawned daemon. Spawning the same binary the caller is running
    /// guarantees the daemon matches the caller's build: no PATH lookup, no
    /// version drift. Throws when the runtime cannot report the process path.
    /// </summary>
    /// <exception cref="InvalidOperationException"><see cref="Environment.ProcessPath"/> is null.</exception>
    public static string ResolveSelfExecutablePath()
        => Environment.ProcessPath
            ?? throw new InvalidOperationException(
                """Could not resolve the running csf executable path (Environment.ProcessPath is null).""");

    /// <summary>
    /// Returns a <see cref="DaemonClient"/> targeting the shared multi-workspace
    /// daemon. Connects to an already-running daemon when one exists and its build
    /// identity matches this client's; otherwise spawns <c>csf daemon</c> (passing
    /// through <paramref name="idleTimeout"/> as <c>--idle-timeout</c> so the
    /// auto-spawned process does not become a long-lived leak from a one-shot
    /// invocation) and waits for it to answer at
    /// <see cref="GlobalSocketPath.Resolve"/>. A socket file left by a daemon that died
    /// without cleaning up is removed first, and the daemon counts as ready when it
    /// answers a ping, not when its socket file exists.
    /// <para>
    /// Version guard (the immortal daemon must never serve stale formatting rules):
    /// when a daemon responds but advertises a different build identity than this
    /// client's (<see cref="FormatBuildIdentity.Current"/>), it is shut down and a
    /// fresh daemon is spawned in its place. A matching identity is reused as-is.
    /// </para>
    /// </summary>
    /// <param name="cancellationToken">Cancels the detection ping and the wait for the spawned daemon's first answer.</param>
    /// <param name="csfExecutablePath">Path to the csf binary to start when no daemon is running.</param>
    /// <param name="idleTimeout">When non-null, passed to the spawned daemon as <c>--idle-timeout</c>.</param>
    /// <param name="socketPath">When non-null, overrides the global socket path. Test-only seam — production callers leave this null so the helper resolves <see cref="GlobalSocketPath"/>.</param>
    /// <param name="socketWaitTimeout">Total wall-clock budget for the spawned daemon to answer. Defaults to 10s.</param>
    /// <exception cref="InvalidOperationException">The spawn failed or the socket did not appear within <paramref name="socketWaitTimeout"/>.</exception>
    public static async Task<DaemonClient> TryConnectOrSpawnAsync(
        string csfExecutablePath,
        TimeSpan? idleTimeout = null,
        string? socketPath = null,
        TimeSpan? socketWaitTimeout = null,
        CancellationToken cancellationToken = default)
    {
        var effectiveEndpoint
            = socketPath is null
                ? GlobalEndpoint.Current
                : UnixSocketPathLimit
                    .Check(
                        socketPath);

        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    effectiveEndpoint,
                    DaemonTransport.Default);

        var timeSpan
            = socketWaitTimeout
                ?? DefaultEndpointWaitTimeout;

        var pingResult
            = await PingAsync(
                daemonClient,
                cancellationToken);

        if (CanReuseRunningDaemon(pingResult))
        {
            return daemonClient;
        }

        // DaemonClient.SendAsync converts OperationCanceledException into a
        // DaemonStatus.Errored response, so a caller who cancelled mid-ping would
        // otherwise get a fresh detached daemon they no longer want. Surface the
        // cancellation before we spawn so callers see OperationCanceledException
        // and no orphaned process is left behind.
        cancellationToken
            .ThrowIfCancellationRequested();

        if (IsStaleRunningDaemon(pingResult))
        {
            await ShutDownStaleDaemonAsync(
                daemonClient,
                effectiveEndpoint,
                timeSpan,
                cancellationToken);
        }

        RemoveStaleSocketFile(
            effectiveEndpoint);

        SpawnDaemon(
            csfExecutablePath,
            idleTimeout);

        await WaitForDaemonAsync(
            csfExecutablePath,
            daemonClient,
            effectiveEndpoint,
            timeSpan,
            cancellationToken);

        return daemonClient;
    }

    // A running daemon is reusable only when it answered the ping AND advertises this
    // client's build identity — otherwise it may be serving formatting rules from an
    // older csf build and must be replaced (the version guard).
    private static bool CanReuseRunningDaemon(
        PingResult pingResult)
        => pingResult
            .Responded
            && IdentityMatchesCurrent(
                pingResult.Identity);

    // A daemon that responded but on a different identity is "stale": it is alive on
    // the endpoint (so we must shut it down before spawning) but running the wrong build.
    private static bool IsStaleRunningDaemon(
        PingResult pingResult)
        => pingResult
            .Responded
            && !IdentityMatchesCurrent(
                pingResult.Identity);

    private static bool IdentityMatchesCurrent(
        string? daemonIdentity)
        => string
            .Equals(
                daemonIdentity,
                FormatBuildIdentity
                    .Current
                    .ToString(),
                StringComparison.Ordinal);

    // Shuts down a stale daemon and blocks until its endpoint stops listening, so the
    // subsequent spawn binds a clean endpoint rather than racing the dying process. A
    // best-effort shutdown send: even if the request is lost, the endpoint-gone wait
    // below still gates on the real signal (the endpoint going quiet).
    private static async Task ShutDownStaleDaemonAsync(
        DaemonClient daemonClient,
        string endpoint,
        TimeSpan endpointWaitTimeout,
        CancellationToken cancellationToken)
    {
        DaemonRequest daemonRequest
            = new(
                Check: false,
                Op: DaemonOp.Shutdown,
                Path: null,
                Workspace: null);

        _
            = await daemonClient
                .SendAsync(
                    daemonRequest,
                    cancellationToken);

        await WaitForEndpointGoneAsync(
            endpoint,
            endpointWaitTimeout,
            cancellationToken);
    }

    // Polls until the endpoint stops listening (the socket file is gone, the pipe is
    // closed), which is how a shut-down daemon signals it has released it. Gating the
    // respawn on this (rather than the shutdown reply) avoids binding an endpoint the
    // dying daemon still holds.
    private static async Task WaitForEndpointGoneAsync(
        string endpoint,
        TimeSpan endpointWaitTimeout,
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
            if (stopwatch.Elapsed >= endpointWaitTimeout)
            {
                throw EndpointGoneTimedOut(
                    endpoint,
                    endpointWaitTimeout);
            }

            await Task
                .Delay(
                    EndpointPollInterval,
                    cancellationToken);
        }
    }

    private static InvalidOperationException EndpointGoneTimedOut(
        string endpoint,
        TimeSpan endpointWaitTimeout)
        => new(
            $"stale csf daemon endpoint '{endpoint}' did not disappear within {endpointWaitTimeout
                .TotalMilliseconds:F0}ms after a shutdown request.");

    // A socket file nobody listens on, left by a daemon that died without cleaning up (its
    // terminal closed, a `kill -9`), is removed before the spawn. The daemon removes it too
    // before binding; removing it here as well keeps a client that polls the file from
    // taking the old file for the new daemon. Only a refused connection proves the file
    // stale: a daemon that holds the socket but does not answer keeps it.
    private static void RemoveStaleSocketFile(
        string endpoint)
    {
        if (OperatingSystem.IsWindows()
            || !File
                .Exists(
                    endpoint))
        {
            return;
        }

        try
        {
            using Socket socket
                = new(
                    AddressFamily.Unix,
                    SocketType.Stream,
                    ProtocolType.Unspecified);

            socket
                .Connect(
                    new UnixDomainSocketEndPoint(
                        endpoint));
        }
        catch (SocketException socketException)
        when (socketException.SocketErrorCode == SocketError.ConnectionRefused)
        {
            try
            {
                File
                    .Delete(
                        endpoint);
            }
            catch (IOException)
            {
                // The daemon being spawned removes it before binding.
            }
            catch (UnauthorizedAccessException)
            {
                // Same.
            }
        }
        catch (SocketException)
        {
            // Something answers, or the failure is not a refusal: the file stays.
        }
    }

    private static void SpawnDaemon(
        string csfExecutablePath,
        TimeSpan? idleTimeout)
    {
        // The daemon gets streams of its own, whose other ends this process closes at once.
        // Inheriting this process's would keep them open for as long as the daemon lives,
        // and whatever reads csf's output to its end would wait that long: `$(csf ...)`,
        // `csf ... | head`, an editor or a git client running a hook. The daemon reads no
        // input, and the runtime drops what it writes to a closed pipe; a run's output goes
        // to its client over the socket.
        ProcessStartInfo processStartInfo
            = new()
            {
                CreateNoWindow = true,
                FileName = csfExecutablePath,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };

        AppendArguments(
            idleTimeout,
            processStartInfo);

        try
        {
            // Dispose the Process object as soon as we've confirmed Start succeeded:
            // detachment happens at the OS level, so the child keeps running after the
            // .NET handle is released. Holding the Process would leak a kernel handle
            // for the lifetime of the parent in long-lived hosts.
            using var process
                = Process
                    .Start(
                        processStartInfo);

            if (process is null)
            {
                throw SpawnFailed(
                    csfExecutablePath,
                    reason: "Process.Start returned null");
            }

            process
                .StandardInput
                .Close();

            process
                .StandardOutput
                .Close();

            process
                .StandardError
                .Close();
        }
        catch (Exception ex)
        when (ex is not InvalidOperationException)
        {
            throw SpawnFailed(
                csfExecutablePath,
                reason: ex.Message);
        }
    }

    private static void AppendArguments(
        TimeSpan? idleTimeout,
        ProcessStartInfo processStartInfo)
    {
        processStartInfo
            .ArgumentList
            .Add(
                "daemon");

        if (!(idleTimeout is { } configuredIdleTimeout))
        {
            return;
        }

        processStartInfo
            .ArgumentList
            .Add(
                "--idle-timeout");

        processStartInfo
            .ArgumentList
            .Add(
                FormatIdleTimeout(
                    configuredIdleTimeout));
    }

    private static string FormatIdleTimeout(
        TimeSpan idleTimeout)
        => $"{(long)idleTimeout.TotalSeconds}s";

    private static InvalidOperationException SpawnFailed(
        string csfExecutablePath,
        string reason)
        => new(
            $"Failed to spawn csf daemon process (spawn target: {csfExecutablePath}): {reason}.");

    // Readiness is a daemon that answers a ping. The socket file's presence was the signal
    // before; a file left by a daemon killed with SIGKILL (the TUI's terminal closing, a
    // `kill -9`) reads as "listening" at once, the follow-up ping then fails, and the next
    // `csf tui` refuses to start while a daemon that would have served is still binding.
    private static async Task WaitForDaemonAsync(
        string csfExecutablePath,
        DaemonClient daemonClient,
        string endpoint,
        TimeSpan endpointWaitTimeout,
        CancellationToken cancellationToken)
    {
        var stopwatch
            = Stopwatch.StartNew();

        while (true)
        {
            var pingResult
                = await PingAsync(
                    daemonClient,
                    cancellationToken);

            if (pingResult.Responded)
            {
                return;
            }

            if (stopwatch.Elapsed >= endpointWaitTimeout)
            {
                throw new InvalidOperationException(
                    $"csf daemon at '{endpoint}' did not answer within {endpointWaitTimeout
                        .TotalMilliseconds:F0}ms of being spawned (spawn target: {csfExecutablePath}).");
            }

            await Task
                .Delay(
                    EndpointPollInterval,
                    cancellationToken);
        }
    }

    private static async Task<PingResult> PingAsync(
        DaemonClient daemonClient,
        CancellationToken cancellationToken)
    {
        DaemonRequest daemonRequest
            = new(
                Check: false,
                Op: DaemonOp.Ping,
                Path: null,
                Workspace: null);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    daemonRequest,
                    cancellationToken);

        return new PingResult(
            Identity: daemonResponse.Identity,
            Responded: daemonResponse.Status != DaemonStatus.Errored);
    }

    /// <summary>
    /// The outcome of a detection ping: whether the daemon answered (<see cref="Responded"/>)
    /// and the build identity it advertised (<see cref="Identity"/>, null when it did not
    /// respond or the running daemon predates the identity handshake). Lets the caller
    /// decide reuse-vs-respawn from one ping rather than a bare bool.
    /// </summary>
    private readonly record struct PingResult(
        string? Identity,
        bool Responded);
}
