using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Parser tests for <c>--verify &lt;rate&gt;</c> on the <c>csf daemon</c> subcommand.
/// Verifies default rate, boundary acceptance (0.0 / 1.0), out-of-range rejection,
/// non-numeric rejection, locale safety, and daemon-only enforcement. Tracks
/// gitea #155 (Phase 4 verify-mode slice).
/// </summary>
public class CommandLineVerifyRateTests
{
    [Fact]
    public void Default_VerifyRate_Is_Two_Percent_On_Daemon()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon"
                    ]);

        Assert
            .Equal(
                0.02,
                commandLineOptions.VerifyRate);
    }

    [Fact]
    public void Verify_Above_One_Rejected()
    {
        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--verify",
                                "1.5"
                            ]));
    }

    [Fact]
    public void Verify_European_Decimal_Comma_Rejected()
    {
        // ParseVerifyRate uses InvariantCulture, so the European decimal separator
        // must not parse as 0.5 even when CurrentCulture would otherwise accept it.
        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--verify",
                                "0,5"
                            ]));
    }

    [Fact]
    public void Verify_Flag_Sets_Rate()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--verify",
                        "0.5"
                    ]);

        Assert
            .Equal(
                0.5,
                commandLineOptions.VerifyRate);
    }

    [Fact]
    public void Verify_Missing_Value_Rejected()
    {
        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--verify"
                            ]));
    }

    [Fact]
    public void Verify_Negative_Rejected()
    {
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () =>
                        CommandLineOptions
                            .Parse(
                                [
                                    "daemon",
                                    "--verify",
                                    "-0.1"
                                ]));

        // HasNextValue treats any `-`-prefixed arg as a flag rather than a value, so
        // --verify -0.1 fires the "requires a rate value" guard rather than
        // ParseVerifyRate's range check. Either message is a correct user-facing
        // rejection; this assertion pins the actual code path so a future change to
        // HasNextValue (e.g. allowing leading-minus numerics) surfaces as a test
        // failure.
        Assert
            .Contains(
                "requires a rate value",
                argumentException.Message);
    }

    [Fact]
    public void Verify_Non_Numeric_Rejected()
    {
        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--verify",
                                "high"
                            ]));
    }

    [Fact]
    public void Verify_One_Is_Soak_Mode()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--verify",
                        "1.0"
                    ]);

        Assert
            .Equal(
                1.0,
                commandLineOptions.VerifyRate);
    }

    [Fact]
    public void Verify_Outside_Daemon_Rejected()
    {
        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "--verify",
                                "0.5",
                                "src/foo.cs"
                            ]));
    }

    [Fact]
    public void Verify_Zero_Disables()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--verify",
                        "0"
                    ]);

        Assert
            .Equal(
                0.0,
                commandLineOptions.VerifyRate);
    }
}
