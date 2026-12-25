using System.Diagnostics;
using Csf.Daemon;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A daemon started with <c>--idle-timeout</c> leaves on its own once that long has passed
/// without a connection, as a process: the csf binary, started as a user starts it by hand,
/// answers while it is up, exits with code 0 when its time is up, takes its socket file with
/// it, and its log says what lifetime it was given. The server's own idle-timeout tests drive
/// <see cref="DaemonServer"/> in-process; these run the process.
/// </summary>
[Collection("DaemonParity")]
public sealed class DaemonIdleTimeoutProcessTests
    : IDisposable
{
    private const int LongestIdleSeconds
        = 48;

    private readonly string _root
        = Directory.CreateTempSubdirectory("csf-idle-")
            .FullName;

    public DaemonIdleTimeoutProcessTests()
    {
        Directory.CreateDirectory(
            Path.Combine(
                RuntimeDirectory,
                "csf"));

        Directory.CreateDirectory(Work);
    }

    private string LogPath
        => Path.Combine(
            RuntimeDirectory,
            "csf",
            "csf-daemon.log");

    private string RuntimeDirectory
        => Path.Combine(
            _root,
            "runtime");

    private string SocketPath
        => Path.Combine(
            RuntimeDirectory,
            "csf",
            "global.sock");

    private string Work
        => Path.Combine(
            _root,
            "work");

    [Fact]
    public async Task A_Daemon_With_An_Idle_Timeout_Answers_Then_Exits_On_Its_Own_When_Nobody_Comes()
    {
        // The daemon counts its idle time from its start, so the ping has to reach it within
        // one idle timeout, and on a machine busy enough three seconds are not enough for
        // that: the daemon has then left before anybody came, as it should, and the same is
        // tried with twice the time. A daemon that answered is not started a second time.
        for (var idleSeconds = 3;
             ;
             idleSeconds *= 2)
        {
            if (await AnswersThenExitsOnItsOwnAsync(idleSeconds))
            {
                return;
            }

            Assert.True(
                idleSeconds < LongestIdleSeconds,
                $"no ping reached a daemon within its idle timeout, the last one {idleSeconds}s; its log:\n{ReadLogOrEmpty()}");
        }
    }

    // One daemon with that idle timeout: true when it answered the ping and then left as the
    // class says, false when it had left for idleness before the ping reached it.
    private async Task<bool> AnswersThenExitsOnItsOwnAsync(
        int idleSeconds)
    {
        using var daemon
            = Process.Start(
                CsfProcess.StartInfo(
                    Work,
                    [
                        "daemon",
                        "--idle-timeout",
                        $"{idleSeconds}s",
                        "--log",
                        LogPath,
                    ],
                    RuntimeDirectory))
            ?? throw new InvalidOperationException("csf daemon did not start");

        var standardOutput
            = daemon
                .StandardOutput
                .ReadToEndAsync();

        var standardError
            = daemon
                .StandardError
                .ReadToEndAsync();

        var leftIdle
            = $"csf daemon: stopped; idle for {idleSeconds}s without a run";

        try
        {
            // Up and answering: the ping is the last connection the daemon sees.
            var ping
                = await WaitForSocketAsync(daemon)
                ? await DaemonClient.FromExplicitPath(SocketPath)
                    .SendAsync(
                        DaemonRequest.Control(DaemonOp.Ping))
                : null;

            // Nobody connects again: the daemon leaves by itself, and cleanly.
            await WaitForExitAsync(
                daemon,
                idleSeconds);

            await Task.WhenAll(
                standardOutput,
                standardError);

            Assert.True(
                daemon.ExitCode == 0,
                $"exit {daemon.ExitCode}\n--- stderr\n{await standardError}");

            if (ping?.Status != DaemonStatus.Ok)
            {
                // Not answered. Only a daemon whose log says its time was up is tried again.
                var answer
                    = ping?.Error
                    ?? ping?.Status
                    ?? "the daemon ended before its socket was seen";

                Assert.True(
                    ReadLogOrEmpty()
                        .Contains(
                            leftIdle,
                            StringComparison.Ordinal),
                    $"{answer}\n--- stderr\n{await standardError}\n--- log\n{ReadLogOrEmpty()}");

                return false;
            }
        }
        finally
        {
            if (!daemon.HasExited)
            {
                daemon.Kill(entireProcessTree: true);
            }
        }

        var log
            = await File.ReadAllTextAsync(LogPath);

        Assert.Contains(
            $"csf daemon: socket={SocketPath}",
            log,
            StringComparison.Ordinal);

        Assert.Contains(
            $"csf daemon: pid={daemon.Id}",
            log,
            StringComparison.Ordinal);

        Assert.Contains(
            $"csf daemon: idle-timeout={idleSeconds}s; stops after that long without a run",
            log,
            StringComparison.Ordinal);

        // Its last line says why it left: a log without one would mean it died.
        Assert.Contains(
            leftIdle,
            log,
            StringComparison.Ordinal);

        // Its socket file went with it, and no daemon of this runtime folder remains.
        Assert.False(
            File.Exists(SocketPath));

        Assert.Empty(
            DaemonProcesses.WithRuntimeDirectory(RuntimeDirectory));

        return true;
    }

    // The socket file's appearance; false when the daemon ended before it was seen.
    private async Task<bool> WaitForSocketAsync(
        Process daemon)
    {
        var deadline
            = DateTime.UtcNow + RealDaemonWait.Ceiling;

        while (!File.Exists(SocketPath))
        {
            if (daemon.HasExited)
            {
                return false;
            }

            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException(
                    $"no socket at {SocketPath} within {RealDaemonWait.Ceiling.TotalSeconds:F0}s; log:\n{ReadLogOrEmpty()}");
            }

            await Task.Delay(100);
        }

        return true;
    }

    // The daemon's exit, or a failure that says what its log holds instead of hanging: its
    // idle time, and then what any wait for a daemon process gets.
    private async Task WaitForExitAsync(
        Process daemon,
        int idleSeconds)
    {
        var limit
            = TimeSpan.FromSeconds(idleSeconds)
            + RealDaemonWait.Ceiling;

        try
        {
            await daemon
                .WaitForExitAsync()
                .WaitAsync(limit);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException(
                $"the daemon did not exit on its own within {limit.TotalSeconds:F0}s; its log:\n{ReadLogOrEmpty()}");
        }
    }

    private string ReadLogOrEmpty()
        => File.Exists(LogPath)
        ? File.ReadAllText(LogPath)
        : string.Empty;

    public void Dispose()
    {
        DaemonProcesses.Kill(
            DaemonProcesses.WithRuntimeDirectory(RuntimeDirectory));

        Directory.Delete(
            _root,
            recursive: true);
    }
}
