using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Pins the parse contract for the <c>--session-idle &lt;duration&gt;</c> daemon-only
/// flag (#207 M4 slice 2). Per-session idle eviction: the pool drops a warm workspace
/// after <c>duration</c> of inactivity, distinct from <c>--idle-timeout</c> (which
/// shuts the whole daemon down). Reuses the shared <c>ParseDuration</c> helper, so
/// duration grammar matches <see cref="CommandLineIdleTimeoutTests"/>.
/// </summary>
public class CommandLineSessionIdleTests
{
    [Fact]
    public void Default_SessionIdle_Is_Zero()
    {
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "daemon"
                ]);

        Assert.Equal(
            TimeSpan.Zero,
            commandLineOptions
                .SessionIdle);
    }

    [Fact]
    public void Parse_Accepts_Duration()
    {
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "daemon",
                    "--session-idle",
                    "30m"
                ]);

        Assert.Equal(
            TimeSpan.FromMinutes(
                30),
            commandLineOptions
                .SessionIdle);
    }

    [Fact]
    public void Parse_Rejects_Invalid_Format()
    {
        Assert.Throws<ArgumentException>(() => CommandLineOptions.Parse(["daemon", "--session-idle", "abc"]));
    }

    [Fact]
    public void Parse_Rejects_SessionIdle_Outside_Daemon_Mode()
    {
        // Without the 'daemon' subcommand on the front, --session-idle has no effect
        // (only RunDaemonServerAsync's pool ctor consumes it). Surface the misuse at
        // parse time so the user sees an error instead of a silent no-op.
        Assert.Throws<ArgumentException>(() => CommandLineOptions.Parse(["foo.cs", "--session-idle", "30m"]));
    }
}
