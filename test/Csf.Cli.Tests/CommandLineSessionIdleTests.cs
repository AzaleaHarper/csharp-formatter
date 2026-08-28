using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Pins the parse contract for the <c>--session-idle &lt;duration&gt;</c> daemon-only
/// flag (#207 M4 slice 2; default flipped to 1h in the daemon-default lifecycle slice).
/// Per-session idle eviction: the pool drops a warm workspace after <c>duration</c> of
/// inactivity, distinct from <c>--idle-timeout</c> (which shuts the whole daemon down).
/// Reuses the shared <c>ParseDuration</c> helper, so non-zero duration grammar matches
/// <see cref="CommandLineIdleTimeoutTests"/>.
/// <para>
/// The default is now 1h (workspaces are the timed accessories under the immortal
/// daemon). <c>--session-idle 0</c> is the escape hatch that DISABLES eviction
/// (parses to <see cref="TimeSpan.Zero"/>, which the composition root maps to a
/// null pool idle = no eviction) — unlike <c>--idle-timeout</c>, where a unit-less
/// zero is rejected.
/// </para>
/// </summary>
public class CommandLineSessionIdleTests
{
    [Fact]
    public void Default_SessionIdle_Is_One_Hour()
    {
        // Unspecified --session-idle now yields 1h: the auto-spawned `csf daemon`
        // (which passes no --session-idle) therefore evicts idle workspaces after 1h.
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon"
                    ]);

        Assert
            .Equal(
                TimeSpan
                    .FromHours(
                        1),
                commandLineOptions.SessionIdle);
    }

    [Fact]
    public void Parse_Accepts_Duration()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--session-idle",
                        "30m"
                    ]);

        Assert
            .Equal(
                TimeSpan
                    .FromMinutes(
                        30),
                commandLineOptions.SessionIdle);
    }

    [Fact]
    public void Parse_Rejects_Invalid_Format()
    {
        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--session-idle",
                                "abc"
                            ]));
    }

    [Fact]
    public void Parse_Rejects_SessionIdle_Outside_Daemon_Mode()
    {
        // Without the 'daemon' subcommand on the front, --session-idle has no effect
        // (only RunDaemonServerAsync's pool ctor consumes it). Surface the misuse at
        // parse time so the user sees an error instead of a silent no-op.
        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "foo.cs",
                                "--session-idle",
                                "30m"
                            ]));
    }

    [Fact]
    public void Parse_Zero_Disables_Eviction()
    {
        // The escape hatch: `--session-idle 0` parses to TimeSpan.Zero, which the
        // composition root reads as "eviction off" (null pool idle). This keeps a
        // warm workspace immortal alongside the daemon.
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--session-idle",
                        "0"
                    ]);

        Assert
            .Equal(
                TimeSpan.Zero,
                commandLineOptions.SessionIdle);
    }

    [Fact]
    public void Parse_Zero_With_Unit_Disables_Eviction()
    {
        // "0s" is the same escape hatch as a bare "0" — ParseDuration would reject a
        // unit-less zero, so the disable token is special-cased.
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--session-idle",
                        "0s"
                    ]);

        Assert
            .Equal(
                TimeSpan.Zero,
                commandLineOptions.SessionIdle);
    }
}
