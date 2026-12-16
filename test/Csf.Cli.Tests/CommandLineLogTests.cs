using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The <c>--log &lt;path&gt;</c> option of the <c>daemon</c> subcommand: the file the daemon
/// writes its own lines to instead of stderr. Daemon-only, like the other server flags.
/// </summary>
public class CommandLineLogTests
{
    [Fact]
    public void Default_Log_Path_Is_Null()
        => Assert
            .Null(
                CommandLineOptions
                    .Parse(
                        [
                            "daemon"
                        ])
                    .DaemonLogPath);

    [Fact]
    public void Log_Outside_Daemon_Mode_Is_Refused()
    {
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () =>
                        CommandLineOptions
                            .Parse(
                                [
                                    "--log",
                                    "/tmp/csf.log",
                                    "F.cs"
                                ]));

        Assert
            .Contains(
                "--log is only valid with the 'daemon' subcommand",
                argumentException.Message,
                StringComparison.Ordinal);
    }

    [Fact]
    public void Log_Takes_The_Next_Argument_As_Its_Path()
        => Assert
            .Equal(
                "/run/user/1000/csf/csf-daemon.log",
                CommandLineOptions
                    .Parse(
                        [
                            "daemon",
                            "--log",
                            "/run/user/1000/csf/csf-daemon.log"
                        ])
                    .DaemonLogPath);

    [Fact]
    public void Log_Without_A_Path_Is_Refused()
        => Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--log"
                            ]));
}
