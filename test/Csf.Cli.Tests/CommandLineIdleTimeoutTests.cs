using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Pins the parse contract for the <c>--idle-timeout</c> option (slice of #154,
/// auto-spawn). Accepts a duration like <c>30s</c>, <c>5m</c>, or <c>2h</c>; rejects
/// barewords (no unit) and unrecognised unit letters so the user gets a clear error.
/// </summary>
public class CommandLineIdleTimeoutTests
{
    [Fact]
    public void Default_IdleTimeout_Is_Null()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon"
                    ]);

        Assert
            .Null(
                commandLineOptions.IdleTimeout);
    }

    [Fact]
    public void Parse_Accepts_Hours_Form()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--idle-timeout",
                        "2h"
                    ]);

        Assert
            .Equal(
                TimeSpan
                    .FromHours(
                        2),
                commandLineOptions.IdleTimeout);
    }

    [Fact]
    public void Parse_Accepts_Minutes_Form()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--idle-timeout",
                        "5m"
                    ]);

        Assert
            .Equal(
                TimeSpan
                    .FromMinutes(
                        5),
                commandLineOptions.IdleTimeout);
    }

    [Fact]
    public void Parse_Accepts_Seconds_Form()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--idle-timeout",
                        "30s"
                    ]);

        Assert
            .Equal(
                TimeSpan
                    .FromSeconds(
                        30),
                commandLineOptions.IdleTimeout);
    }

    [Fact]
    public void Parse_Rejects_Bareword()
    {
        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--idle-timeout",
                                "30"
                            ]));
    }

    [Fact]
    public void Parse_Rejects_IdleTimeout_Outside_Daemon_Mode()
    {
        // Without the 'daemon' subcommand on the front, --idle-timeout has no effect
        // (only RunDaemonServerAsync consumes it). Surface the misuse at parse time
        // so the user sees an error instead of a silent no-op.
        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "--idle-timeout",
                                "30s",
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
                                "--idle-timeout"
                            ]));
    }

    [Fact]
    public void Parse_Rejects_Unknown_Unit()
    {
        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--idle-timeout",
                                "5y"
                            ]));
    }

    [Fact]
    public void Parse_Rejects_Zero_Value()
    {
        // 0s would trip the daemon watchdog on its first ~100ms tick and shut the
        // server down immediately. Treat it as user error, not a valid duration.
        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--idle-timeout",
                                "0s"
                            ]));
    }
}
