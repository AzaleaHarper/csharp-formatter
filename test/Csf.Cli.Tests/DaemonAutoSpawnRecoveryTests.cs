using System.Diagnostics;
using System.Globalization;
using Csf.Daemon;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The auto-spawn after a daemon died without cleaning up (its terminal closed, a
/// <c>kill -9</c>), and the Unix socket path limit. Serialised with the PTY tests: the
/// spawned daemon takes its runtime directory from this process's environment.
/// </summary>
[Collection("Pty")]
public sealed class DaemonAutoSpawnRecoveryTests
{
    [Fact]
    public async Task AutoSpawn_OverAStaleSocketFile_ConnectsToTheNewDaemon_WhichHasASessionOfItsOwn()
    {
        var xdgRuntimeDir
            = PtyTuiTestHelpers
                .CreateShortRuntimeDir(
                    "csf-tui-st");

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

            // The socket file a daemon killed with SIGKILL leaves: a real daemon, killed once
            // it listens. (A .NET socket deletes its file on dispose, so that is no stand-in.)
            await LeaveAStaleSocketAsync(
                socketPath,
                xdgRuntimeDir);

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
                            Check: false,
                            Op: DaemonOp.Ping,
                            Path: null,
                            Workspace: null));

            Assert
                .NotEqual(
                    DaemonStatus.Errored,
                    pingResponse.Status);

            // The file-existence poll took the stale file for a listening daemon at once and
            // the follow-up ping then failed; the wait is for an answer now.
            Assert
                .True(
                    stopwatch.Elapsed < TimeSpan.FromSeconds(9),
                    $"connecting took {stopwatch.Elapsed}");

            daemonPid
                = FindDaemonPid(
                    xdgRuntimeDir);

            Assert
                .True(
                    daemonPid > 0,
                    "the spawned daemon was not found");

            // setsid: the daemon leads a session of its own, so the terminal's Ctrl-C and
            // hang-up signals, which go to this process's group and session, miss it.
            var daemonSessionId
                = SessionIdOf(
                    daemonPid);

            Assert
                .Equal(
                    daemonPid,
                    daemonSessionId);

            Assert
                .NotEqual(
                    SessionIdOf(
                        Environment.ProcessId),
                    daemonSessionId);

            await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Check: false,
                        Op: DaemonOp.Shutdown,
                        Path: null,
                        Workspace: null));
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
                    () =>
                        DaemonAutoSpawn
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
                exception.Message);

        Assert
            .Contains(
                "XDG_RUNTIME_DIR",
                exception.Message);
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
                () => UnixSocketPathLimit.Check($"{atTheLimit}b"));
    }
}
