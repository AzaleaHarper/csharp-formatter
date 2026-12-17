using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The parse contract for <c>--idle-timeout</c>: a duration such as <c>30s</c>, <c>5m</c> or
/// <c>2h</c>. A bare number or an unknown unit letter is refused with a clear error.
/// </summary>
public class CommandLineIdleTimeoutTests
{
    [Fact]
    public void Default_IdleTimeout_Is_Null()
    {
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "daemon",
                ]);

        Assert.Null(
            commandLineOptions.IdleTimeout);
    }

    [Fact]
    public void Parse_Accepts_Hours_Form()
    {
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "daemon",
                    "--idle-timeout",
                    "2h",
                ]);

        Assert.Equal(
            TimeSpan.FromHours(
                2),
            commandLineOptions.IdleTimeout);
    }

    [Fact]
    public void Parse_Accepts_Minutes_Form()
    {
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "daemon",
                    "--idle-timeout",
                    "5m",
                ]);

        Assert.Equal(
            TimeSpan.FromMinutes(
                5),
            commandLineOptions.IdleTimeout);
    }

    [Fact]
    public void Parse_Accepts_Seconds_Form()
    {
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "daemon",
                    "--idle-timeout",
                    "30s",
                ]);

        Assert.Equal(
            TimeSpan.FromSeconds(
                30),
            commandLineOptions.IdleTimeout);
    }

    [Fact]
    public void Parse_Rejects_Bareword()
    {
        Assert.Throws<ArgumentException>(
            () => CommandLineOptions.Parse(
                [
                    "daemon",
                    "--idle-timeout",
                    "30",
                ]));
    }

    [Fact]
    public void Parse_Rejects_IdleTimeout_Outside_Daemon_Mode()
    {
        // Only the daemon reads --idle-timeout, so a format run refuses the flag rather than
        // ignoring it.
        Assert.Throws<ArgumentException>(
            () => CommandLineOptions.Parse(
                [
                    "--idle-timeout",
                    "30s",
                    "file.cs",
                ]));
    }

    [Fact]
    public void Parse_Rejects_Missing_Value()
    {
        Assert.Throws<ArgumentException>(
            () => CommandLineOptions.Parse(
                [
                    "daemon",
                    "--idle-timeout",
                ]));
    }

    [Fact]
    public void Parse_Rejects_Unknown_Unit()
    {
        Assert.Throws<ArgumentException>(
            () => CommandLineOptions.Parse(
                [
                    "daemon",
                    "--idle-timeout",
                    "5y",
                ]));
    }

    [Fact]
    public void Parse_Rejects_Zero_Value()
    {
        // A zero timeout would shut the daemon down at the watchdog's first check, so it is
        // refused as a user error.
        Assert.Throws<ArgumentException>(
            () => CommandLineOptions.Parse(
                [
                    "daemon",
                    "--idle-timeout",
                    "0s",
                ]));
    }
}
