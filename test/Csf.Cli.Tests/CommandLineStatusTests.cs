using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The parse contract for the daemon-only <c>--status</c> flag, which dispatches to
/// <see cref="DaemonStatusCommand"/>, and <c>--json</c>, which switches its table output to raw
/// JSON.
/// </summary>
public class CommandLineStatusTests
{
    [Fact]
    public void Status_Flag_Outside_Daemon_Mode_Throws()
        => Assert.Throws<ArgumentException>(
            () => CommandLineOptions.Parse(
                [
                    "foo.cs",
                    "--status",
                ]));

    [Fact]
    public void Status_Flag_Sets_DaemonStatus_In_Daemon_Mode()
    {
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "daemon",
                    "--status",
                ]);

        Assert.True(
            commandLineOptions.DaemonStatus);
    }

    [Fact]
    public void Status_With_Json_Sets_Both_Flags()
    {
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "daemon",
                    "--status",
                    "--json",
                ]);

        Assert.True(
            commandLineOptions.DaemonStatus);

        Assert.True(
            commandLineOptions.EmitJson);
    }
}
