using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The parse contract for the daemon-only <c>--max-sessions &lt;n&gt;</c> flag, which caps the
/// multi-workspace LRU pool; <c>0</c> means unbounded.
/// </summary>
public class CommandLineMaxSessionsTests
{
    [Fact]
    public void Default_MaxSessions_Is_16()
    {
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "daemon",
                ]);

        Assert.Equal(
            16,
            commandLineOptions.MaxSessions);
    }

    [Fact]
    public void Parse_Accepts_Positive_Int()
    {
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "daemon",
                    "--max-sessions",
                    "8",
                ]);

        Assert.Equal(
            8,
            commandLineOptions.MaxSessions);
    }

    [Fact]
    public void Parse_Accepts_Zero_As_Unbounded()
    {
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "daemon",
                    "--max-sessions",
                    "0",
                ]);

        Assert.Equal(
            0,
            commandLineOptions.MaxSessions);
    }

    [Fact]
    public void Parse_Rejects_MaxSessions_Outside_Daemon_Mode()
    {
        // Only the daemon's pool reads --max-sessions, so a format run refuses the flag rather
        // than ignoring it.
        Assert.Throws<ArgumentException>(
            () => CommandLineOptions.Parse(
                [
                    "--max-sessions",
                    "8",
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
                    "--max-sessions",
                ]));
    }

    [Fact]
    public void Parse_Rejects_Negative()
    {
        Assert.Throws<ArgumentException>(
            () => CommandLineOptions.Parse(
                [
                    "daemon",
                    "--max-sessions",
                    "-1",
                ]));
    }

    [Fact]
    public void Parse_Rejects_NonInteger()
    {
        Assert.Throws<ArgumentException>(
            () => CommandLineOptions.Parse(
                [
                    "daemon",
                    "--max-sessions",
                    "abc",
                ]));
    }
}
