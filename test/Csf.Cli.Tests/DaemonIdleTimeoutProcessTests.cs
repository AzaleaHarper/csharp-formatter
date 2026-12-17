using System.Diagnostics;
using Csf.Daemon;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A daemon started with <c>--idle-timeout</c> leaves on its own once that long has passed
/// without a connection, as a process: the csf binary, started as a user starts it by hand,
/// answers while it is up, exits with code 0 when its time is up, takes its socket file with
/// it, and its log says what lifetime it was given. The server's own idle-timeout tests drive
/// <see cref="DaemonServer"/> in-process; nothing exercised the process until now.
/// </summary>
[Collection("DaemonParity")]
public sealed class DaemonIdleTimeoutProcessTests
    : IDisposable
{
    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-idle-")
            .FullName;

    public DaemonIdleTimeoutProcessTests()
    {
        Directory
            .CreateDirectory(
                Path
                    .Combine(
                        RuntimeDirectory,
                        "csf"));

        Directory
            .CreateDirectory(
                Work);
    }

    private string LogPath
        => Path
            .Combine(
                RuntimeDirectory,
                "csf",
                "csf-daemon.log");

    private string RuntimeDirectory
        => Path
            .Combine(
                _root,
                "runtime");

    private string SocketPath
        => Path
            .Combine(
                RuntimeDirectory,
                "csf",
                "global.sock");

    private string Work
        => Path
            .Combine(
                _root,
                "work");

    [Fact]
    public async Task A_Daemon_With_An_Idle_Timeout_Answers_Then_Exits_On_Its_Own_When_Nobody_Comes()
    {
        using var daemon
            = Process
                .Start(
                    CsfProcess
                        .StartInfo(
                            Work,
                            [
                                "daemon",
                                "--idle-timeout",
                                "3s",
                                "--log",
                                LogPath
                            ],
                            RuntimeDirectory))
                ?? throw new InvalidOperationException(
                    "csf daemon did not start");

        var standardOutput
            = daemon
                .StandardOutput
                .ReadToEndAsync();

        var standardError
            = daemon
                .StandardError
                .ReadToEndAsync();

        try
        {
            await WaitForSocketAsync(
                daemon,
                standardError);

            // Up and answering: the ping is the last connection the daemon sees.
            var ping
                = await DaemonClient
                    .FromExplicitPath(
                        SocketPath)
                    .SendAsync(
                        DaemonRequest
                            .Control(
                                DaemonOp.Ping));

            Assert
                .True(
                    ping.Status == DaemonStatus.Ok,
                    ping
                        .Error
                        ?? ping
                            .Status);

            // Nobody connects again: the daemon leaves by itself, and cleanly.
            await WaitForExitAsync(
                daemon);

            await Task
                .WhenAll(
                    standardOutput,
                    standardError);

            Assert
                .True(
                    daemon.ExitCode == 0,
                    $"exit {daemon.ExitCode}\n--- stderr\n{await standardError}");
        }
        finally
        {
            if (!daemon
                .HasExited)
            {
                daemon
                    .Kill(
                        entireProcessTree: true);
            }
        }

        var log
            = await File
                .ReadAllTextAsync(
                    LogPath);

        Assert
            .Contains(
                $"csf daemon: socket={SocketPath}",
                log,
                StringComparison.Ordinal);

        Assert
            .Contains(
                $"csf daemon: pid={daemon.Id}",
                log,
                StringComparison.Ordinal);

        Assert
            .Contains(
                "csf daemon: idle-timeout=3s; stops after that long without a run",
                log,
                StringComparison.Ordinal);

        // Its last line says why it left: a log without one would mean it died.
        Assert
            .Contains(
                "csf daemon: stopped; idle for 3s without a run",
                log,
                StringComparison.Ordinal);

        // Its socket file went with it, and no daemon of this runtime folder remains.
        Assert
            .False(
                File
                    .Exists(
                        SocketPath));

        Assert
            .Empty(
                DaemonProcesses
                    .WithRuntimeDirectory(
                        RuntimeDirectory));
    }

    // The socket file's appearance, or a failure that says why the daemon ended early.
    private async Task WaitForSocketAsync(
        Process daemon,
        Task<string> standardError)
    {
        var deadline
            = DateTime.UtcNow + TimeSpan.FromSeconds(30);

        while (!File
            .Exists(
                SocketPath))
        {
            if (daemon
                .HasExited)
            {
                throw new InvalidOperationException(
                    $"the daemon exited before listening (exit {daemon.ExitCode})\n--- stderr\n{await standardError}\n--- log\n{ReadLogOrEmpty()}");
            }

            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException(
                    $"no socket at {SocketPath} within 30s; log:\n{ReadLogOrEmpty()}");
            }

            await Task
                .Delay(
                    100);
        }
    }

    // The daemon's exit, or a failure that says what its log holds instead of hanging.
    private async Task WaitForExitAsync(
        Process daemon)
    {
        try
        {
            await daemon
                .WaitForExitAsync()
                .WaitAsync(
                    TimeSpan
                        .FromSeconds(
                            60));
        }
        catch (TimeoutException)
        {
            throw new TimeoutException(
                $"the daemon did not exit on its own within 60s; its log:\n{ReadLogOrEmpty()}");
        }
    }

    private string ReadLogOrEmpty()
        => File
            .Exists(
                LogPath)
            ? File
                .ReadAllText(
                    LogPath)
            : string.Empty;

    public void Dispose()
    {
        DaemonProcesses
            .Kill(
                DaemonProcesses
                    .WithRuntimeDirectory(
                        RuntimeDirectory));

        Directory
            .Delete(
                _root,
                recursive: true);
    }
}
