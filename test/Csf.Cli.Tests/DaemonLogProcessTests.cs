using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The daemon a run starts writes what it says outside a run to the log file beside its
/// socket, and <c>csf daemon --status</c> says where that is. Before, the spawner closed the
/// daemon's stderr and every line it wrote there was lost.
/// </summary>
[Collection("DaemonParity")]
public sealed class DaemonLogProcessTests
    : IDisposable
{
    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-log-")
            .FullName;

    public DaemonLogProcessTests()
    {
        Directory
            .CreateDirectory(
                RuntimeDirectory);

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

    private string Work
        => Path
            .Combine(
                _root,
                "work");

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

    [Fact]
    public async Task The_Started_Daemon_Logs_Beside_Its_Socket_And_Status_Says_Where()
    {
        var file
            = Path
                .Combine(
                    Work,
                    "F.cs");

        File
            .WriteAllText(
                file,
                "namespace N;\n\npublic class C\n{\n    public int X{get;set;}\n}\n");

        var run
            = await CsfProcess
                .RunAsync(
                    Work,
                    [
                        "--check",
                        file
                    ],
                    RuntimeDirectory);

        Assert
            .True(
                run.ExitCode == 1,
                run
                    .ToString());

        Assert
            .DoesNotContain(
                "daemon unavailable",
                run
                    .StandardError,
                StringComparison.Ordinal);

        var log
            = await File
                .ReadAllTextAsync(
                    LogPath);

        Assert
            .Matches(
                @"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z csf daemon: socket=",
                log);

        Assert
            .Contains(
                "csf daemon: pid=",
                log,
                StringComparison.Ordinal);

        // The daemon a run starts has no idle timeout, and its log says so.
        Assert
            .Contains(
                "csf daemon: idle-timeout=none; runs until stopped",
                log,
                StringComparison.Ordinal);

        var status
            = await CsfProcess
                .RunAsync(
                    Work,
                    [
                        "daemon",
                        "--status"
                    ],
                    RuntimeDirectory);

        Assert
            .True(
                status.ExitCode == 0,
                status
                    .ToString());

        Assert
            .Contains(
                $"log: {LogPath}",
                status
                    .StandardOutput
                    .Replace(
                        "<copy>",
                        Work),
                StringComparison.Ordinal);

        var stop
            = await CsfProcess
                .RunAsync(
                    Work,
                    [
                        "daemon",
                        "--stop"
                    ],
                    RuntimeDirectory);

        Assert
            .True(
                stop.ExitCode == 0,
                stop
                    .ToString());
    }
}
