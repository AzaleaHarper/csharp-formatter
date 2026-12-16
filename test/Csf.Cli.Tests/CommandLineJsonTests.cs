using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// <c>--json</c> belongs to the daemon admin verbs. A format run has no JSON output, so there
/// the flag is a usage error, not a flag taken and ignored (audit CLI, 2026-12-13).
/// </summary>
public class CommandLineJsonTests
{
    [Fact]
    public void Json_In_A_Format_Run_Is_Refused()
    {
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () =>
                        CommandLineOptions
                            .Parse(
                                [
                                    "--json",
                                    "--check",
                                    "src",
                                ]));

        Assert
            .Contains(
                "--json is only valid with the 'daemon' subcommand",
                argumentException.Message);
    }

    [Fact]
    public void Json_With_The_Daemon_Status_Verb_Is_Taken()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--status",
                        "--json",
                    ]);

        Assert
            .True(
                commandLineOptions.EmitJson);
    }
}
