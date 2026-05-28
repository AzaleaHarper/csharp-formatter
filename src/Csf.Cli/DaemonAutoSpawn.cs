using System.Diagnostics;
using Csf.Daemon;

namespace Csf.Cli;

/// <summary>
/// Bridges a programmatic caller to a per-workspace daemon. The caller asks for a
/// <see cref="DaemonClient"/>; if a daemon is already listening on the workspace's
/// socket it is reused, otherwise <c>csf daemon --workspace &lt;root&gt;</c> is spawned
/// as a detached child process and the socket is awaited.
/// Slice of issue #154 (Daemon Phase 3): supplies the auto-spawn mechanism. CLI
/// surface (a <c>--use-daemon</c> flag, daemon-as-default) is intentionally deferred
/// to a separate PR — this file only provides the building block.
/// Lives in <c>Csf.Cli</c> because spawning the csf binary is a CLI concern; the
/// daemon library itself stays free of <see cref="Process"/> and child-process plumbing.
/// </summary>
public static class DaemonAutoSpawn
{
    private static readonly TimeSpan DefaultSocketWaitTimeout
        = TimeSpan.FromSeconds(
            10);

    private static readonly TimeSpan SocketPollInterval
        = TimeSpan.FromMilliseconds(
            50);

    /// <summary>
    /// Returns a <see cref="DaemonClient"/> targeting the workspace's daemon. Connects
    /// to an already-running daemon when one exists; otherwise spawns
    /// <c>csf daemon --workspace &lt;workspaceRoot&gt;</c> (passing through
    /// <paramref name="idleTimeout"/> as <c>--idle-timeout</c> so the auto-spawned
    /// process does not become a long-lived leak from a one-shot invocation) and waits
    /// for its socket to appear.
    /// </summary>
    /// <param name="cancellationToken">Cancels the detection ping and the socket-wait poll.</param>
    /// <param name="csfExecutablePath">Path to the csf binary to start when no daemon is running.</param>
    /// <param name="idleTimeout">When non-null, passed to the spawned daemon as <c>--idle-timeout</c>.</param>
    /// <param name="socketWaitTimeout">Total wall-clock budget for the socket to appear after spawn. Defaults to 10s.</param>
    /// <param name="workspaceRoot">The workspace root the daemon will serve.</param>
    /// <exception cref="InvalidOperationException">The spawn failed or the socket did not appear within <paramref name="socketWaitTimeout"/>.</exception>
    public static async Task<DaemonClient> TryConnectOrSpawnAsync(
        string workspaceRoot,
        string csfExecutablePath,
        TimeSpan? idleTimeout = null,
        TimeSpan? socketWaitTimeout = null,
        CancellationToken cancellationToken = default)
    {
        DaemonClient daemonClient
            = new(
                workspaceRoot);

        if (await DaemonRespondsToPingAsync(daemonClient, cancellationToken))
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

        SpawnDaemon(
            csfExecutablePath,
            idleTimeout,
            workspaceRoot);

        var effectiveSocketWaitTimeout
            = socketWaitTimeout ?? DefaultSocketWaitTimeout;

        await WaitForSocketAsync(
            csfExecutablePath,
            effectiveSocketWaitTimeout,
            workspaceRoot,
            cancellationToken);

        await AssertDaemonResponsiveAsync(
            csfExecutablePath,
            daemonClient,
            cancellationToken);

        return daemonClient;
    }

    private static async Task<bool> DaemonRespondsToPingAsync(
        DaemonClient daemonClient,
        CancellationToken cancellationToken)
    {
        DaemonRequest daemonRequest
            = new(
                Check: false,
                Op: DaemonOp.Ping,
                Path: null);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    daemonRequest,
                    cancellationToken);

        return daemonResponse.Status != DaemonStatus.Errored;
    }

    private static void SpawnDaemon(
        string csfExecutablePath,
        TimeSpan? idleTimeout,
        string workspaceRoot)
    {
        // The child inherits the parent's stdout/stderr: a one-shot CLI parent exits
        // before the daemon produces meaningful output, while a long-lived parent
        // (LSP host, editor integration) gets daemon log lines on its own streams,
        // which is the right shape for diagnostics. Redirecting without draining
        // would deadlock the child once the ~64KB pipe buffer fills.
        ProcessStartInfo processStartInfo
            = new()
            {
                CreateNoWindow = true,
                FileName = csfExecutablePath,
                UseShellExecute = false,
            };

        AppendArguments(
            idleTimeout,
            processStartInfo,
            workspaceRoot);

        try
        {
            // Dispose the Process object as soon as we've confirmed Start succeeded:
            // detachment happens at the OS level, so the child keeps running after the
            // .NET handle is released. Holding the Process would leak a kernel handle
            // for the lifetime of the parent in long-lived hosts.
            using var process
                = Process.Start(
                    processStartInfo);

            if (process is null)
            {
                throw SpawnFailed(
                    csfExecutablePath,
                    reason: "Process.Start returned null");
            }
        }
        catch (Exception ex)
        when (ex is not InvalidOperationException)
        {
            throw SpawnFailed(
                csfExecutablePath,
                reason: ex
                    .Message);
        }
    }

    private static void AppendArguments(
        TimeSpan? idleTimeout,
        ProcessStartInfo processStartInfo,
        string workspaceRoot)
    {
        processStartInfo
            .ArgumentList
            .Add(
                "daemon");

        processStartInfo
            .ArgumentList
            .Add(
                "--workspace");

        processStartInfo
            .ArgumentList
            .Add(
                workspaceRoot);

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

    private static async Task AssertDaemonResponsiveAsync(
        string csfExecutablePath,
        DaemonClient daemonClient,
        CancellationToken cancellationToken)
    {
        if (await DaemonRespondsToPingAsync(daemonClient, cancellationToken))
        {
            return;
        }

        throw new InvalidOperationException(
            $"csf daemon socket appeared but a follow-up ping failed (spawn target: {csfExecutablePath}).");
    }

    private static InvalidOperationException SocketTimedOut(
        string csfExecutablePath,
        string socketPath,
        TimeSpan socketWaitTimeout)
        => new(
            $"csf daemon socket '{socketPath}' did not appear within {socketWaitTimeout
                .TotalMilliseconds:F0}ms (spawn target: {csfExecutablePath}).");

    private static async Task WaitForSocketAsync(
        string csfExecutablePath,
        TimeSpan socketWaitTimeout,
        string workspaceRoot,
        CancellationToken cancellationToken)
    {
        var socketPath
            = SocketPath.For(
                workspaceRoot);

        var stopwatch
            = Stopwatch.StartNew();

        while (!File.Exists(
            socketPath))
        {
            if (stopwatch.Elapsed >= socketWaitTimeout)
            {
                throw SocketTimedOut(
                    csfExecutablePath,
                    socketPath,
                    socketWaitTimeout);
            }

            await Task.Delay(
                SocketPollInterval,
                cancellationToken);
        }
    }
}
