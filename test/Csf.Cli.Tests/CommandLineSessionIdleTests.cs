using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The parse contract for the daemon-only <c>--session-idle &lt;duration&gt;</c> flag: the pool
/// drops a warm workspace after that long unused, unlike <c>--idle-timeout</c>, which shuts the
/// whole daemon down. Durations share <c>ParseDuration</c> with
/// <see cref="CommandLineIdleTimeoutTests"/>; the default is 1h, and <c>--session-idle 0</c>
/// disables eviction where <c>--idle-timeout</c> refuses a zero.
/// </summary>
public class CommandLineSessionIdleTests
{
    [Fact]
    public void Default_SessionIdle_Is_One_Hour()
    {
        // An auto-spawned daemon passes no --session-idle, so this default decides when its
        // workspaces are evicted.
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "daemon",
                ]);

        Assert.Equal(
            TimeSpan.FromHours(
                1),
            commandLineOptions.SessionIdle);
    }

    [Fact]
    public void Parse_Accepts_Duration()
    {
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "daemon",
                    "--session-idle",
                    "30m",
                ]);

        Assert.Equal(
            TimeSpan.FromMinutes(
                30),
            commandLineOptions.SessionIdle);
    }

    [Fact]
    public void Parse_Rejects_Invalid_Format()
    {
        Assert.Throws<ArgumentException>(
            () => CommandLineOptions.Parse(
                [
                    "daemon",
                    "--session-idle",
                    "abc",
                ]));
    }

    [Fact]
    public void Parse_Rejects_SessionIdle_Outside_Daemon_Mode()
    {
        // Only the daemon's pool reads --session-idle, so a format run refuses the flag rather
        // than ignoring it.
        Assert.Throws<ArgumentException>(
            () => CommandLineOptions.Parse(
                [
                    "foo.cs",
                    "--session-idle",
                    "30m",
                ]));
    }

    [Fact]
    public void Parse_Zero_Disables_Eviction()
    {
        // TimeSpan.Zero is what the composition root reads as eviction off (no pool idle).
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "daemon",
                    "--session-idle",
                    "0",
                ]);

        Assert.Equal(
            TimeSpan.Zero,
            commandLineOptions.SessionIdle);
    }

    [Fact]
    public void Parse_Zero_With_Unit_Disables_Eviction()
    {
        // "0s" is the same escape hatch as a bare "0" — ParseDuration would reject a
        // unit-less zero, so the disable token is special-cased.
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "daemon",
                    "--session-idle",
                    "0s",
                ]);

        Assert.Equal(
            TimeSpan.Zero,
            commandLineOptions.SessionIdle);
    }
}
