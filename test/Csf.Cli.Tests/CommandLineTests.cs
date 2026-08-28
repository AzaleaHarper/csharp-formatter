using Xunit;

namespace Csf.Cli.Tests;

public class CommandLineTests
{
    [Fact]
    public void Cache_Flags_Default_Off()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "x.cs"
                    ]);

        Assert
            .False(
                commandLineOptions.NoCache);

        Assert
            .False(
                commandLineOptions.ClearCache);
    }

    [Theory]
    [InlineData("--check")]
    [InlineData("-c")]
    public void Check_Flag_Recognized(
        string flag)
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        flag
                    ]);

        Assert
            .True(
                commandLineOptions.CheckOnly);
    }

    [Fact]
    public void Clear_Cache_Flag_Is_Parsed()
    {
        Assert
            .True(
                CommandLineOptions
                    .Parse(
                        [
                            "--clear-cache",
                            "x.cs"
                        ])
                    .ClearCache);
    }

    [Fact]
    public void Daemon_Flag_Is_Now_An_Unknown_Option()
    {
        // The routing flipped (spec § 1): the daemon is the default, so the old
        // opt-IN flag no longer exists and must be rejected like any unknown flag.
        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                """--daemon""",
                                "x.cs"
                            ]));
    }

    [Fact]
    public void Empty_Args_Is_Default_Options()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    []);

        Assert
            .False(
                commandLineOptions.CheckOnly);

        Assert
            .False(
                commandLineOptions.ShowHelp);

        Assert
            .False(
                commandLineOptions.ShowVersion);

        Assert
            .Empty(
                commandLineOptions.Paths);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("-?")]
    public void Help_Flag_Recognized(
        string flag)
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        flag
                    ]);

        Assert
            .True(
                commandLineOptions.ShowHelp);
    }

    [Fact]
    public void Mixed_Args_And_Flags()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "a.cs",
                        "--check",
                        "b.cs"
                    ]);

        Assert
            .True(
                commandLineOptions.CheckOnly);

        Assert
            .Equal(
                [
                    "a.cs",
                    "b.cs"
                ],
                commandLineOptions.Paths);
    }

    [Fact]
    public void No_Cache_Flag_Is_Parsed()
    {
        Assert
            .True(
                CommandLineOptions
                    .Parse(
                        [
                            "--no-cache",
                            "x.cs"
                        ])
                    .NoCache);
    }

    [Fact]
    public void No_Daemon_Flag_Is_Parsed()
    {
        Assert
            .True(
                CommandLineOptions
                    .Parse(
                        [
                            "--no-daemon",
                            "x.cs"
                        ])
                    .NoDaemon);
    }

    [Fact]
    public void Paths_Collected_In_Order()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "a.cs",
                        "b.cs",
                        "src/"
                    ]);

        Assert
            .Equal(
                [
                    "a.cs",
                    "b.cs",
                    "src/"
                ],
                commandLineOptions.Paths);
    }

    [Fact]
    public void Unknown_Flag_Throws()
    {
        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                """--bogus"""
                            ]));
    }

    [Theory]
    [InlineData("--version")]
    [InlineData("-V")]
    public void Version_Flag_Recognized(
        string flag)
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        flag
                    ]);

        Assert
            .True(
                commandLineOptions.ShowVersion);
    }
}
