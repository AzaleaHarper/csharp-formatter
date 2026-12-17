using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Pins the parse contract for the <c>--status</c> daemon-only flag (#207 M3
/// slice 3) and its <c>--json</c> companion. <c>--status</c> dispatches to
/// <see cref="DaemonStatusCommand"/>; <c>--json</c> switches table output to raw
/// JSON. Mirrors the shape of <see cref="CommandLineMaxSessionsTests"/>.
/// </summary>
public class CommandLineStatusTests
{
    [Fact]
    public void Status_Flag_Outside_Daemon_Mode_Throws()
        => Assert
            .Throws<ArgumentException>(
                () => CommandLineOptions
                    .Parse(
                        [
                            "foo.cs",
                            "--status"
                        ]));

    [Fact]
    public void Status_Flag_Sets_DaemonStatus_In_Daemon_Mode()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--status"
                    ]);

        Assert
            .True(
                commandLineOptions
                    .DaemonStatus);
    }

    [Fact]
    public void Status_With_Json_Sets_Both_Flags()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--status",
                        "--json"
                    ]);

        Assert
            .True(
                commandLineOptions
                    .DaemonStatus);

        Assert
            .True(
                commandLineOptions
                    .EmitJson);
    }
}
