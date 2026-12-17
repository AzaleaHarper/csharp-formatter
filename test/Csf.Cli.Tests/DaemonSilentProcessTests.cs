using System.Net.Sockets;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The commands against a daemon that accepts connections and never answers. Every one of
/// them once hung for good; now a format run falls back to in-process after one clear
/// line, and the daemon commands say what is wrong and exit non-zero. No client starts a
/// second daemon over a silent one.
/// </summary>
[Collection("DaemonParity")]
public sealed class DaemonSilentProcessTests
    : IDisposable
{
    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-silent-")
            .FullName;

    private readonly Socket _silent;

    public DaemonSilentProcessTests()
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

        _silent
            = new Socket(
                AddressFamily.Unix,
                SocketType.Stream,
                ProtocolType.Unspecified);

        _silent
            .Bind(
                new UnixDomainSocketEndPoint(
                    Path
                        .Combine(
                            RuntimeDirectory,
                            "csf",
                            "global.sock")));

        _silent
            .Listen();
    }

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
        _silent
            .Dispose();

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
    public async Task Every_Command_Ends_With_A_Clear_Line_And_No_Second_Daemon()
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

        var runs
            = await Task
                .WhenAll(
                    CsfProcess
                        .RunAsync(
                            Work,
                            [
                                "--check",
                                file
                            ],
                            RuntimeDirectory),
                    CsfProcess
                        .RunAsync(
                            Work,
                            [
                                "daemon",
                                "--stop"
                            ],
                            RuntimeDirectory),
                    CsfProcess
                        .RunAsync(
                            Work,
                            [
                                "daemon",
                                "--status"
                            ],
                            RuntimeDirectory));

        var check
            = runs[0];

        // The file would be formatted: the run went in-process after the daemon's silence.
        Assert
            .True(
                check.ExitCode == 1,
                check
                    .ToString());

        Assert
            .Contains(
                "csf: daemon unavailable (the daemon at '",
                check
                    .StandardError,
                StringComparison.Ordinal);

        Assert
            .Contains(
                "did not answer within 10s",
                check
                    .StandardError,
                StringComparison.Ordinal);

        Assert
            .Contains(
                "; formatting in-process",
                check
                    .StandardError,
                StringComparison.Ordinal);

        var stop
            = runs[1];

        Assert
            .True(
                stop.ExitCode == 1,
                stop
                    .ToString());

        Assert
            .Contains(
                "did not answer within 10s",
                stop
                    .StandardError,
                StringComparison.Ordinal);

        var status
            = runs[2];

        Assert
            .True(
                status.ExitCode == 1,
                status
                    .ToString());

        Assert
            .Contains(
                "csf: daemon unavailable: the daemon at '",
                status
                    .StandardError,
                StringComparison.Ordinal);

        Assert
            .Empty(
                DaemonProcesses
                    .WithRuntimeDirectory(
                        RuntimeDirectory));
    }
}
