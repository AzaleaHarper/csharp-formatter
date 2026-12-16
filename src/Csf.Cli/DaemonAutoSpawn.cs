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
                20);

    private static readonly TimeSpan MaxPollInterval
        = TimeSpan
            .FromMilliseconds(
                200);

    /// <summary>
    /// <see cref="TryConnectOrSpawnAsync(DaemonSpawnTarget, TimeSpan?, string?, TimeSpan?, CancellationToken)"/>
    /// for a command that cannot go on without the daemon: the client of the daemon this
    /// csf reuses or spawns, or null after <c>csf: daemon unavailable: …</c> has gone to
    /// standard error, so the caller only has to return its failure code.
    /// </summary>
    public static async Task<DaemonClient?> ConnectReportingAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            return await TryConnectOrSpawnAsync(
                cancellationToken: cancellationToken,
                spawnTarget: DaemonSpawnTarget.Self());
        }
        catch (InvalidOperationException exception)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"csf: daemon unavailable: {exception.Message}",
                    cancellationToken);

            return null;
        }
    }

    /// <summary>
    /// Returns a <see cref="DaemonClient"/> targeting the shared multi-workspace
    /// daemon. Connects to an already-running daemon when one exists and its build
    /// identity matches this client's; otherwise spawns <c>csf daemon</c> and waits for
    /// it to answer at <see cref="GlobalSocketPath.Resolve"/>. The spawned daemon runs
    /// until it is stopped: the production caller passes no <paramref name="idleTimeout"/>,
    /// and the daemon has no idle timeout of its own (README, "Lifetime"). A caller that
    /// passes one has it forwarded as <c>--idle-timeout</c>, which the daemon says in its
    /// log. A socket file left by a daemon that died
    /// without cleaning up is removed first, and the daemon counts as ready when it
    /// answers a ping, not when its socket file exists.
    /// <para>
    /// Version guard (the immortal daemon must never serve stale formatting rules):
    /// when a daemon responds but advertises a different build identity than this
    /// client's (<see cref="FormatBuildIdentity.Current"/>), it is shut down and a
    /// fresh daemon is spawned in its place. A matching identity is reused as-is.
    /// </para>
    /// </summary>
    /// <param name="cancellationToken">Cancels the detection ping and the socket-wait poll.</param>
    /// <param name="csfExecutablePath">Path of the csf executable to start when no daemon is running.</param>
    /// <param name="idleTimeout">When non-null, passed to the spawned daemon as <c>--idle-timeout</c>; null, the production value, starts a daemon that runs until stopped.</param>
    /// <param name="socketPath">When non-null, overrides the global socket path. Test-only seam — production callers leave this null so the helper resolves <see cref="GlobalSocketPath"/>.</param>
    /// <param name="socketWaitTimeout">Total wall-clock budget for the daemon to answer after spawn. Defaults to 10s.</param>
    /// <exception cref="InvalidOperationException">The spawn failed or the daemon did not answer within <paramref name="socketWaitTimeout"/>.</exception>
    public static Task<DaemonClient> TryConnectOrSpawnAsync(
        string csfExecutablePath,
        TimeSpan? idleTimeout = null,
        string? socketPath = null,
        TimeSpan? socketWaitTimeout = null,
        CancellationToken cancellationToken = default)
        => TryConnectOrSpawnAsync(
            DaemonSpawnTarget
                .Executable(
                    csfExecutablePath),
            idleTimeout,
            socketPath,
            socketWaitTimeout,
            cancellationToken);

    /// <summary>
    /// <see cref="TryConnectOrSpawnAsync(string, TimeSpan?, string?, TimeSpan?, CancellationToken)"/>
    /// with the daemon started by <paramref name="spawnTarget"/>: for a csf run as
    /// <c>dotnet csf.dll</c>, the host with the assembly, not the host alone.
    /// </summary>
    public static async Task<DaemonClient> TryConnectOrSpawnAsync(
        DaemonSpawnTarget spawnTarget,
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
                    socketPath: effectiveEndpoint,
                    transportFactory: DaemonTransport.Default);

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

        // A daemon that took the connection and did not answer is alive on the endpoint: a
        // spawn could not bind it, and every client would wait on it in turn. Report it.
        if (pingResult.TimedOut)
        {
            throw DaemonDidNotAnswer(
                effectiveEndpoint,
                pingResult);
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

        // One client starts the daemon; the others wait for it to answer. Without the lock,
        // every client of a concurrent first use spawned a daemon of its own, each unlinking
        // the socket of the one before it, which lived on unreachable: eight clients, seven
        // daemons, six of them outliving `--stop`.
        using var spawnLock
            = EndpointLock
                .TryAcquire(
                    EndpointLock
                        .SpawnLockPath(
                            effectiveEndpoint));

        if (spawnLock is null)
        {
            await WaitForDaemonAsync(
                daemonClient,
                effectiveEndpoint,
                timeSpan,
                spawnTarget,
                cancellationToken);

            return daemonClient;
        }

        // The daemon may have come up between the first ping and the lock.
        var secondPing
            = await PingAsync(
                daemonClient,
                cancellationToken);

        if (CanReuseRunningDaemon(secondPing))
        {
            return daemonClient;
        }

        if (secondPing.TimedOut)
        {
            throw DaemonDidNotAnswer(
                effectiveEndpoint,
                secondPing);
        }

        RemoveStaleSocketFile(
            effectiveEndpoint);

        SpawnDaemon(
            effectiveEndpoint,
            idleTimeout,
            spawnTarget);

        await WaitForDaemonAsync(
            daemonClient,
            effectiveEndpoint,
            timeSpan,
            spawnTarget,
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

    private static InvalidOperationException DaemonDidNotAnswer(
        string endpoint,
        PingResult pingResult)
        => new(
            DaemonUnresponsive
                .Describe(
                    endpoint,
                    pingResult.Error));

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
        var daemonRequest
            = DaemonRequest
                .Control(
                    DaemonOp.Shutdown);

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
        if (!await EndpointGone
            .WithinAsync(
                endpoint,
                EndpointPollInterval,
                endpointWaitTimeout,
                cancellationToken))
        {
            throw EndpointGoneTimedOut(
                endpoint,
                endpointWaitTimeout);
        }
    }

    private static InvalidOperationException EndpointGoneTimedOut(
        string endpoint,
        TimeSpan endpointWaitTimeout)
        => new(
            $"stale csf daemon endpoint '{endpoint}' did not disappear within {endpointWaitTimeout
                .TotalMilliseconds:F0}ms after a shutdown request.");

    // Waits for the daemon to answer a ping: the endpoint taking connections and then an
    // answer, polled with a backoff and bounded by endpointWaitTimeout. The probe alone is
    // not enough: a daemon that has bound but not yet begun to accept takes the connection
    // without answering it.
    private static async Task WaitForDaemonAsync(
        DaemonClient daemonClient,
        string endpoint,
        TimeSpan endpointWaitTimeout,
        DaemonSpawnTarget spawnTarget,
        CancellationToken cancellationToken)
    {
        var stopwatch
            = Stopwatch.StartNew();

        var delay
            = EndpointPollInterval;

        while (true)
        {
            if (await EndpointListeningAsync(endpoint, cancellationToken))
            {
                var pingResult
                    = await PingAsync(
                        daemonClient,
                        cancellationToken);

                if (pingResult.Responded)
                {
                    return;
                }
            }

            if (stopwatch.Elapsed >= endpointWaitTimeout)
            {
                throw EndpointTimedOut(
                    endpoint,
                    endpointWaitTimeout,
                    spawnTarget);
            }

            await Task
                .Delay(
                    delay,
                    cancellationToken);

            delay
                = NextPollDelay(
                    delay);
        }
    }

    // Transport-agnostic liveness: a connect and a ping on either transport, which keeps
    // the auto-spawn readiness polls portable (a named pipe has no socket file to stat).
    private static Task<bool> EndpointListeningAsync(
        string endpoint,
        CancellationToken cancellationToken)
        => DaemonTransport
            .Default
            .IsListeningAsync(
                endpoint,
                cancellationToken);

    private static async Task<PingResult> PingAsync(
        DaemonClient daemonClient,
        CancellationToken cancellationToken)
    {
        var daemonRequest
            = DaemonRequest
                .Control(
                    DaemonOp.Ping);

        var contact
            = await daemonClient
                .ContactAsync(
                    daemonRequest,
                    cancellationToken);

        return new PingResult(
            Error: contact
                .Response
                .Error,
            Identity: contact
                .Response
                .Identity,
            Responded: contact.Response.Status != DaemonStatus.Errored,
            TimedOut: contact.TimedOut);
    }

    private static InvalidOperationException EndpointTimedOut(
        string endpoint,
        TimeSpan endpointWaitTimeout,
        DaemonSpawnTarget spawnTarget)
        => new(
            $"csf daemon at '{endpoint}' did not answer within {endpointWaitTimeout
                .TotalMilliseconds:F0}ms (spawn target: {spawnTarget}).");

    /// <summary>
    /// The next poll waits twice as long as the last, up to <see cref="MaxPollInterval"/>.
    /// </summary>
    private static TimeSpan NextPollDelay(
        TimeSpan delay)
        => TimeSpan
            .FromMilliseconds(
                Math
                    .Min(
                        delay.TotalMilliseconds * 2,
                        MaxPollInterval.TotalMilliseconds));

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
        string endpoint,
        TimeSpan? idleTimeout,
        DaemonSpawnTarget spawnTarget)
    {
        // The daemon gets streams of its own, whose other ends this process closes at once.
        // Inheriting this process's would keep them open for as long as the daemon lives,
        // and whatever reads csf's output to its end would wait that long: `$(csf ...)`,
        // `csf ... | head`, an editor or a git client running a hook. The daemon reads no
        // input, and the runtime drops what it writes to a closed pipe, so it is given a log
        // file beside its socket for what it says outside a run; a run's output goes to its
        // client over the socket.
        ProcessStartInfo processStartInfo
            = new()
            {
                CreateNoWindow = true,
                FileName = spawnTarget.FileName,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };

        AppendArguments(
            endpoint,
            idleTimeout,
            processStartInfo,
            spawnTarget);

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
                    spawnTarget,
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
                spawnTarget,
                reason: ex.Message);
        }
    }

    private static void AppendArguments(
        string endpoint,
        TimeSpan? idleTimeout,
        ProcessStartInfo processStartInfo,
        DaemonSpawnTarget spawnTarget)
    {
        foreach (var leadingArgument in spawnTarget
                .LeadingArguments)
        {
            processStartInfo
                .ArgumentList
                .Add(
                    leadingArgument);
        }

        processStartInfo
            .ArgumentList
            .Add(
                "daemon");

        processStartInfo
            .ArgumentList
            .Add(
                "--log");

        processStartInfo
            .ArgumentList
            .Add(
                DaemonLogFile
                    .PathFor(
                        endpoint));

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
        DaemonSpawnTarget spawnTarget,
        string reason)
        => new(
            $"Failed to spawn csf daemon process (spawn target: {spawnTarget}): {reason}.");

    /// <summary>
    /// The outcome of a detection ping: whether the daemon answered (<see cref="Responded"/>)
    /// and the build identity it advertised (<see cref="Identity"/>, null when it did not
    /// respond or the running daemon predates the identity handshake). Lets the caller
    /// decide reuse-vs-respawn from one ping rather than a bare bool.
    /// </summary>
    private readonly record struct PingResult(
        string? Error,
        string? Identity,
        bool Responded,
        bool TimedOut);
}
