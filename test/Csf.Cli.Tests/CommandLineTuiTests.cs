using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The parse contract for the top-level <c>csf tui</c> subcommand, the only entry point to the
/// interactive dashboard, and the help text, which leaves the <c>daemon</c> subcommand out though
/// it still parses.
/// </summary>
public class CommandLineTuiTests
{
    [Fact]
    public void Daemon_Tui_Is_Now_An_Unknown_Option()
    {
        // `csf tui` is the only entry point to the TUI, so --tui under daemon is refused like any
        // unknown flag.
        Assert.Throws<ArgumentException>(
            () => CommandLineOptions.Parse(
                [
                    "daemon",
                    "--tui",
                ]));
    }

    [Fact]
    public void HelpText_Documents_Tui_Subcommand()
        => Assert.Contains(
            "csf tui",
            CommandLineOptions.HelpText);

    [Fact]
    public void HelpText_Does_Not_Document_Daemon_Subcommand()
        => Assert.DoesNotContain(
            "csf daemon",
            CommandLineOptions.HelpText);

    [Fact]
    public void Tui_Subcommand_Does_Not_Set_DaemonServer()
    {
        // `csf tui` is its own top-level subcommand, not a daemon admin verb, so
        // it must not flip the daemon-server routing flag.
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "tui",
                ]);

        Assert.False(
            commandLineOptions.DaemonServer);
    }

    [Fact]
    public void Tui_Subcommand_Sets_ShowTui()
    {
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "tui",
                ]);

        Assert.True(
            commandLineOptions.ShowTui);
    }
}
