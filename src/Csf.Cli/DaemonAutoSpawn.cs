using System.Diagnostics;
using System.Net.Sockets;
using Csf.Daemon;
using Csf.Daemon.Transport;

namespace Csf.Cli;

/// <summary>
/// The <see cref="DaemonClient"/> of the shared daemon: the one listening on the global
/// endpoint when its build matches this client's, else one spawned as a detached
/// <c>csf daemon</c>. Lives in Csf.Cli so the daemon library stays free of child-process
/// plumbing.
/// </summary>
public static class DaemonAutoSpawn
{
    // Internal for the recovery test: a spawn over a stale socket file once cost this whole
    // wait on top of the spawn, so the test bounds that case against a clean spawn plus a
    // share of this, and must read the figure here rather than keep a copy of it.
    internal static readonly TimeSpan DefaultEndpointWaitTimeout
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
    /// The client of a running daemon whose build identity
    /// (<see cref="FormatBuildIdentity.Current"/>) is this client's; a daemon on another
    /// build is shut down, and one is spawned when none answers. The spawned daemon runs
    /// until stopped unless <paramref name="idleTimeout"/> is given, which it gets as
    /// <c>--idle-timeout</c>. It counts as ready when it answers a ping, not when its
    /// endpoint exists.
    /// </summary>
    /// <param name="socketPath">Test-only: stands in for <see cref="GlobalSocketPath"/>.</param>
    /// <param name="socketWaitTimeout">How long the spawned daemon has to answer; 10 s by default.</param>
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

        if (CanReuseRunningDaemon(
            pingResult))
        {
            return daemonClient;
        }

        // A daemon that took the connection and did not answer is alive on the endpoint: a
        // spawn could not bind it, and every client would wait on it in turn. Report it.
        if (pingResult
            .TimedOut)
        {
            throw DaemonDidNotAnswer(
                effectiveEndpoint,
                pingResult);
        }

        // DaemonClient.SendAsync turns a cancellation into an errored response, which would
        // read as "no daemon" and spawn one the caller no longer wants.
        cancellationToken
            .ThrowIfCancellationRequested();

        if (IsStaleRunningDaemon(
            pingResult))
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

        if (CanReuseRunningDaemon(
            secondPing))
        {
            return daemonClient;
        }

        if (secondPing
            .TimedOut)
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

    // A daemon on another build may be serving older formatting rules.
    private static bool CanReuseRunningDaemon(
        PingResult pingResult)
        => pingResult
            .Responded
            && IdentityMatchesCurrent(
                pingResult
                    .Identity);

    private static InvalidOperationException DaemonDidNotAnswer(
        string endpoint,
        PingResult pingResult)
        => new(
            DaemonUnresponsive
                .Describe(
                    endpoint,
                    pingResult
                        .Error));

    // Stale: alive on the endpoint, so it must be shut down before a spawn, but on the
    // wrong build.
    private static bool IsStaleRunningDaemon(
        PingResult pingResult)
        => pingResult
            .Responded
            && !IdentityMatchesCurrent(
                pingResult
                    .Identity);

    private static bool IdentityMatchesCurrent(
        string? daemonIdentity)
        => string
            .Equals(
                daemonIdentity,
                FormatBuildIdentity
                    .Current
                    .ToString(),
                StringComparison.Ordinal);

    // Waits for the endpoint to stop listening so the spawn does not race the dying process;
    // the shutdown reply itself may be lost in the server's teardown.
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

    // The endpoint going away is how a daemon says it has released it.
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

    // A ping, not the probe alone: a daemon that has bound but not yet begun to accept takes
    // the connection without answering it.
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
            if (await EndpointListeningAsync(
                endpoint,
                cancellationToken))
            {
                var pingResult
                    = await PingAsync(
                        daemonClient,
                        cancellationToken);

                if (pingResult
                    .Responded)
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

    // A connect and a ping on either transport: a named pipe has no socket file to stat.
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
            TimedOut: contact
                .TimedOut);
    }

    private static InvalidOperationException EndpointTimedOut(
        string endpoint,
        TimeSpan endpointWaitTimeout,
        DaemonSpawnTarget spawnTarget)
        => new(
            $"csf daemon at '{endpoint}' did not answer within {endpointWaitTimeout
                .TotalMilliseconds:F0}ms (spawn target: {spawnTarget}).");

    /// <summary>Twice the last interval, up to <see cref="MaxPollInterval"/>.</summary>
    private static TimeSpan NextPollDelay(
        TimeSpan delay)
        => TimeSpan
            .FromMilliseconds(
                Math
                    .Min(
                        delay.TotalMilliseconds * 2,
                        MaxPollInterval
                            .TotalMilliseconds));

    // A socket file nobody listens on, left by a daemon that died without cleaning up, is
    // removed before the spawn: the daemon removes it too before binding, but a client that
    // polls the file would take the old file for the new daemon. Only a refused connection
    // proves the file stale: a daemon that holds the socket but does not answer keeps it.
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
                // As above.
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
            // The child outlives the Process object: it is detached at the OS level, and
            // holding the handle would leak it for the life of a long-lived host.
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
                reason: ex
                    .Message);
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
    /// What a ping found: whether the daemon answered, and the build identity it
    /// advertised, null when it did not answer or predates the identity handshake.
    /// </summary>
    private readonly record struct PingResult(
        string? Error,
        string? Identity,
        bool Responded,
        bool TimedOut);
}
