using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Pins the parse contract for the <c>--max-sessions &lt;n&gt;</c> daemon-only flag
/// (#207 M2, slice 7). Caps the multi-workspace LRU pool; <c>0</c> means unbounded.
/// Mirrors the shape of <see cref="CommandLineIdleTimeoutTests"/>.
/// </summary>
public class CommandLineMaxSessionsTests
{
    [Fact]
    public void Default_MaxSessions_Is_16()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon"
                    ]);

        Assert
            .Equal(
                16,
                commandLineOptions.MaxSessions);
    }

    [Fact]
    public void Parse_Accepts_Positive_Int()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--max-sessions",
                        "8"
                    ]);

        Assert
            .Equal(
                8,
                commandLineOptions.MaxSessions);
    }

    [Fact]
    public void Parse_Accepts_Zero_As_Unbounded()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--max-sessions",
                        "0"
                    ]);

        Assert
            .Equal(
                0,
                commandLineOptions.MaxSessions);
    }

    [Fact]
    public void Parse_Rejects_MaxSessions_Outside_Daemon_Mode()
    {
        // Without the 'daemon' subcommand on the front, --max-sessions has no effect
        // (only RunDaemonServerAsync's pool ctor consumes it). Surface the misuse at
        // parse time so the user sees an error instead of a silent no-op.
        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "--max-sessions",
                                "8",
                                "file.cs"
                            ]));
    }

    [Fact]
    public void Parse_Rejects_Missing_Value()
    {
        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--max-sessions"
                            ]));
    }

    [Fact]
    public void Parse_Rejects_Negative()
    {
        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--max-sessions",
                                "-1"
                            ]));
    }

    [Fact]
    public void Parse_Rejects_NonInteger()
    {
        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--max-sessions",
                                "abc"
                            ]));
    }
}
