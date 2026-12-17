using System.Diagnostics;
using System.Globalization;
using Csf.Daemon;
using Xunit;
using Xunit.Abstractions;

namespace Csf.Cli.Tests;

/// <summary>
/// The auto-spawn after a daemon died without cleaning up (its terminal closed, a
/// <c>kill -9</c>), and the Unix socket path limit. Serialised with the PTY tests: the
/// spawned daemon takes its runtime directory from this process's environment.
/// </summary>
[Collection("Pty")]
public sealed class DaemonAutoSpawnRecoveryTests(
    ITestOutputHelper output)
{
    [Fact]
    public async Task AutoSpawn_OverAStaleSocketFile_ConnectsToTheNewDaemon_WhichHasASessionOfItsOwn()
    {
        // What this machine owes an honest spawn right now: a loaded runner once took a
        // fixed wall-clock bound over, with nothing in the daemon changed.
        var cleanSpawn
            = await SpawnAndStopAsync(
                overAStaleSocket: false,
                runtimeDirPrefix: "csf-tui-bl");

        var staleSpawn
            = await SpawnAndStopAsync(
                overAStaleSocket: true,
                runtimeDirPrefix: "csf-tui-st");

        // Both times on the record: a failure's message has them, a pass that ran close to
        // the bound would otherwise leave no trace.
        output
            .WriteLine(
                $"clean spawn {cleanSpawn.ConnectTime}, spawn over a stale socket {staleSpawn.ConnectTime}");

        // A file-existence poll once took the stale file for a listening daemon at once, the
        // follow-up ping failed, and the client recovered only when the whole endpoint wait
        // had run: that bug costs at least the wait on top of a spawn, which a slow machine
        // does not.
        Assert
            .True(
                staleSpawn
                    .ConnectTime
                    < cleanSpawn
                        .ConnectTime
                        + DaemonAutoSpawn.DefaultEndpointWaitTimeout / 2,
                $"connecting over the stale socket took {staleSpawn.ConnectTime}; a clean spawn took {cleanSpawn.ConnectTime}");

        // setsid: the daemon leads a session of its own, so the terminal's Ctrl-C and
        // hang-up signals, which go to this process's group and session, miss it.
        Assert
            .Equal(
                staleSpawn
                    .Pid,
                staleSpawn
                    .SessionId);

        Assert
            .NotEqual(
                SessionIdOf(
                    Environment.ProcessId),
                staleSpawn
                    .SessionId);
    }

    // The spawned daemon takes its socket from this process's XDG_RUNTIME_DIR, so each spawn
    // gets a runtime directory of its own and the variable for as long as it runs.
    private static async Task<SpawnedDaemon> SpawnAndStopAsync(
        bool overAStaleSocket,
        string runtimeDirPrefix)
    {
        var xdgRuntimeDir
            = PtyTuiTestHelpers
                .CreateShortRuntimeDir(
                    runtimeDirPrefix);

        var socketDir
            = Path
                .Combine(
                    xdgRuntimeDir,
                    "csf");

        var socketPath
            = Path
                .Combine(
                    socketDir,
                    "global.sock");

        // A real client gets the folder from GlobalSocketPath.Resolve, which creates it; the
        // test-only socket path skips that, and a spawn lock whose folder is missing reads
        // as held by another client, which then waits the whole budget for no daemon.
        Directory
            .CreateDirectory(
                socketDir);

        var previousRuntimeDir
            = Environment
                .GetEnvironmentVariable(
                    "XDG_RUNTIME_DIR");

        var daemonPid
            = 0;

        try
        {
            Environment
                .SetEnvironmentVariable(
                    "XDG_RUNTIME_DIR",
                    xdgRuntimeDir);

            if (overAStaleSocket)
            {
                // The socket file a daemon killed with SIGKILL leaves: a real daemon, killed
                // once it listens. (A .NET socket deletes its file on dispose, so that is no
                // stand-in.)
                await LeaveAStaleSocketAsync(
                    socketPath,
                    xdgRuntimeDir);
            }

            var stopwatch
                = Stopwatch.StartNew();

            var daemonClient
                = await DaemonAutoSpawn
                    .TryConnectOrSpawnAsync(
                        csfExecutablePath: CsfBinaryPath.Resolve(),
                        idleTimeout: TimeSpan
                            .FromSeconds(
                                60),
                        socketPath: socketPath);

            var pingResponse
                = await daemonClient
                    .SendAsync(
                        new DaemonRequest(
                            Op: DaemonOp.Ping,
                            Workspace: null));

            var connectTime
                = stopwatch
                    .Elapsed;

            Assert
                .NotEqual(
                    DaemonStatus.Errored,
                    pingResponse
                        .Status);

            daemonPid
                = FindDaemonPid(
                    xdgRuntimeDir);

            Assert
                .True(
                    daemonPid > 0,
                    "the spawned daemon was not found");

            var daemonSessionId
                = SessionIdOf(
                    daemonPid);

            await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Op: DaemonOp.Shutdown,
                        Workspace: null));

            return new SpawnedDaemon(
                ConnectTime: connectTime,
                Pid: daemonPid,
                SessionId: daemonSessionId);
        }
        finally
        {
            Environment
                .SetEnvironmentVariable(
                    "XDG_RUNTIME_DIR",
                    previousRuntimeDir);

            if (daemonPid > 0)
            {
                try
                {
                    using var daemonProcess
                        = Process
                            .GetProcessById(
                                daemonPid);

                    if (!daemonProcess
                        .WaitForExit(
                            5000))
                    {
                        daemonProcess
                            .Kill();
                    }
                }
                catch (ArgumentException)
                {
                    // Already gone.
                }
            }

            PtyTuiTestHelpers
                .KillDetachedDaemons(
                    xdgRuntimeDir);

            try
            {
                Directory
                    .Delete(
                        xdgRuntimeDir,
                        recursive: true);
            }
            catch
            {
                // Best-effort cleanup.
            }
        }
    }

    private static async Task LeaveAStaleSocketAsync(
        string socketPath,
        string xdgRuntimeDir)
    {
        ProcessStartInfo processStartInfo
            = new(
                CsfBinaryPath.Resolve(),
                "daemon")
            {
                RedirectStandardError = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };

        processStartInfo
            .Environment["XDG_RUNTIME_DIR"]
            = xdgRuntimeDir;

        using var daemonProcess
            = Process
                .Start(
                    processStartInfo)
                ?? throw new InvalidOperationException(
                    "csf daemon did not start");

        daemonProcess
            .StandardInput
            .Close();

        var stopwatch
            = Stopwatch.StartNew();

        while (!File
            .Exists(
                socketPath))
        {
            if (daemonProcess
                .HasExited
                || stopwatch.Elapsed > TimeSpan.FromSeconds(10))
            {
                throw new InvalidOperationException(
                    "the daemon to be killed did not bind its socket: "
                        + await daemonProcess
                            .StandardError
                            .ReadToEndAsync());
            }

            await Task
                .Delay(
                    25);
        }

        // SIGKILL: no cleanup runs, the socket file stays.
        daemonProcess
            .Kill();

        daemonProcess
            .WaitForExit();

        Assert
            .True(
                File
                    .Exists(
                        socketPath),
                "the killed daemon left no socket file");
    }

    // The csf daemon whose environment names this runtime directory.
    private static int FindDaemonPid(
        string xdgRuntimeDir)
    {
        var marker
            = $"XDG_RUNTIME_DIR={xdgRuntimeDir}";

        foreach (var procDir in Directory
            .EnumerateDirectories(
                "/proc"))
        {
            if (!int
                .TryParse(
                    Path
                        .GetFileName(
                            procDir),
                    out var pid)
                || pid == Environment.ProcessId)
            {
                continue;
            }

            try
            {
                var commandLine
                    = File
                        .ReadAllText(
                            Path
                                .Combine(
                                    procDir,
                                    "cmdline"))
                        .Replace(
                            '\0',
                            ' ');

                if (!commandLine
                    .Contains(
                        "csf daemon"))
                {
                    continue;
                }

                if (File
                    .ReadAllText(
                        Path
                            .Combine(
                                procDir,
                                "environ"))
                    .Contains(
                        marker))
                {
                    return pid;
                }
            }
            catch (IOException)
            {
                // The process went away, or is not ours to read.
            }
            catch (UnauthorizedAccessException)
            {
                // Not ours to read.
            }
        }

        return 0;
    }

    // /proc/<pid>/stat: after the ")" that ends the command name come state, ppid, pgrp, session.
    private static int SessionIdOf(
        int pid)
    {
        var stat
            = File
                .ReadAllText(
                    $"/proc/{pid}/stat");

        var afterName
            = stat[(stat.LastIndexOf(')') + 2)..]
                .Split(
                    ' ');

        return int
            .Parse(
                afterName[3],
                CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task AutoSpawn_WithASocketPathTooLongForAUnixSocket_FailsAtOnceAndSaysSo()
    {
        var socketPath
            = "/tmp/"
                + new string(
                    'x',
                    110)
                + "/csf.sock";

        var stopwatch
            = Stopwatch.StartNew();

        var exception
            = await Assert
                .ThrowsAsync<InvalidOperationException>(
                    () => DaemonAutoSpawn
                        .TryConnectOrSpawnAsync(
                            csfExecutablePath: CsfBinaryPath.Resolve(),
                            socketPath: socketPath));

        Assert
            .True(
                stopwatch.Elapsed < TimeSpan.FromSeconds(2),
                $"the failure took {stopwatch.Elapsed}: the 10 s endpoint wait ran");

        Assert
            .Contains(
                "more than a Unix socket address holds (107)",
                exception
                    .Message);

        Assert
            .Contains(
                "XDG_RUNTIME_DIR",
                exception
                    .Message);
    }

    [Fact]
    public void UnixSocketPathLimit_PassesAPathOfTheLimitAndRefusesOneByteMore()
    {
        var atTheLimit
            = "/" + new string ('a', 106);

        Assert
            .Equal(
                atTheLimit,
                UnixSocketPathLimit
                    .Check(
                        atTheLimit));

        Assert
            .Throws<InvalidOperationException>(
                () => UnixSocketPathLimit
                    .Check(
                        $"{atTheLimit}b"));
    }

    // The session id is read while the daemon runs: by the time a caller holds this, the
    // daemon has been stopped and /proc has nothing on it.
    private readonly record struct SpawnedDaemon(
        TimeSpan ConnectTime,
        int Pid,
        int SessionId);
}
