using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Pins the parse contract for the top-level <c>csf tui</c> subcommand and the
/// daemon-obfuscation help surface. <c>csf tui</c> is the sole entry point to the
/// interactive dashboard (the old <c>csf daemon --tui</c> form is gone); the
/// <c>daemon</c> subcommand stays parseable but is omitted from <c>--help</c>.
/// </summary>
public class CommandLineTuiTests
{
    [Fact]
    public void Daemon_Tui_Is_Now_An_Unknown_Option()
    {
        // The TUI has exactly one entry point (`csf tui`); the old
        // `csf daemon --tui` form is removed, so --tui under daemon is rejected
        // like any unknown flag.
        Assert
            .Throws<ArgumentException>(
                () => CommandLineOptions
                    .Parse(
                        [
                            "daemon",
                            "--tui"
                        ]));
    }

    [Fact]
    public void HelpText_Documents_Tui_Subcommand()
        => Assert
            .Contains(
                "csf tui",
                CommandLineOptions.HelpText);

    [Fact]
    public void HelpText_Does_Not_Document_Daemon_Subcommand()
        => Assert
            .DoesNotContain(
                "csf daemon",
                CommandLineOptions.HelpText);

    [Fact]
    public void Tui_Subcommand_Does_Not_Set_DaemonServer()
    {
        // `csf tui` is its own top-level subcommand, not a daemon admin verb, so
        // it must not flip the daemon-server routing flag.
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "tui"
                    ]);

        Assert
            .False(
                commandLineOptions
                    .DaemonServer);
    }

    [Fact]
    public void Tui_Subcommand_Sets_ShowTui()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "tui"
                    ]);

        Assert
            .True(
                commandLineOptions
                    .ShowTui);
    }
}
