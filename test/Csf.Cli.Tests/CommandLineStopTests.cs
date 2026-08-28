using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Pins the parse contract for the hidden <c>csf daemon --stop</c> verb (slice 4
/// lifecycle): a daemon-only flag that dispatches to <see cref="DaemonStopCommand"/>
/// to take down the immortal daemon. Mirrors the shape of
/// <see cref="CommandLineStatusTests"/>; the verb is mutually exclusive with the
/// other daemon admin verbs.
/// </summary>
public class CommandLineStopTests
{
    [Fact]
    public void Stop_Flag_Outside_Daemon_Mode_Throws()
        => Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "foo.cs",
                                "--stop"
                            ]));

    [Fact]
    public void Stop_Flag_Sets_DaemonStop_In_Daemon_Mode()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--stop"
                    ]);

        Assert
            .True(
                commandLineOptions.DaemonStop);
    }

    [Fact]
    public void Stop_Is_Mutually_Exclusive_With_Add_Workspace()
    {
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () =>
                        CommandLineOptions
                            .Parse(
                                [
                                    "daemon",
                                    "--stop",
                                    "--add-workspace",
                                    "/some/path"
                                ]));

        Assert
            .Contains(
                "mutually exclusive",
                argumentException.Message);
    }

    [Fact]
    public void Stop_Is_Mutually_Exclusive_With_Status()
    {
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () =>
                        CommandLineOptions
                            .Parse(
                                [
                                    "daemon",
                                    "--stop",
                                    "--status"
                                ]));

        Assert
            .Contains(
                "mutually exclusive",
                argumentException.Message);
    }
}
