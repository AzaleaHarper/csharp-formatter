using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Parsing of <c>--staged</c>, <c>--since</c> and <c>--stdin</c>: each chooses what a run
/// formats, so they exclude one another, and each takes the paths its mode can use.
/// </summary>
public sealed class CommandLineChangedFilesTests
{
    [Fact]
    public void Help_Documents_The_Three_Modes()
    {
        Assert
            .Contains(
                "--staged",
                CommandLineOptions.HelpText,
                StringComparison.Ordinal);

        Assert
            .Contains(
                "--since <REV>",
                CommandLineOptions.HelpText,
                StringComparison.Ordinal);

        Assert
            .Contains(
                "--stdin",
                CommandLineOptions.HelpText,
                StringComparison.Ordinal);
    }

    [Fact]
    public void Since_Needs_A_Revision()
        => Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "--since"
                            ]));

    [Fact]
    public void Since_Takes_The_Revision_And_An_Optional_Path()
    {
        var options
            = CommandLineOptions
                .Parse(
                    [
                        "--check",
                        "--since",
                        "main",
                        "src"
                    ]);

        Assert
            .Equal(
                "main",
                options.Since);

        Assert
            .True(
                options.ChangedFilesMode);

        Assert
            .Equal(
                [
                    "src"
                ],
                options.Paths);
    }

    [Fact]
    public void Staged_Takes_At_Most_One_Path()
    {
        Assert
            .True(
                CommandLineOptions
                    .Parse(
                        [
                            "--staged"
                        ])
                    .Staged);

        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "--staged",
                                "a",
                                "b"
                            ]));
    }

    [Fact]
    public void Stdin_Takes_Exactly_One_Path()
    {
        var options
            = CommandLineOptions
                .Parse(
                    [
                        "--stdin",
                        "a.cs"
                    ]);

        Assert
            .True(
                options.Stdin);

        Assert
            .False(
                options.ChangedFilesMode);

        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "--stdin"
                            ]));

        Assert
            .Throws<ArgumentException>(
                () =>
                    CommandLineOptions
                        .Parse(
                            [
                                "--stdin",
                                "a.cs",
                                "b.cs"
                            ]));
    }

    [Theory]
    [InlineData(
        "--staged",
        "--since",
        "main")]
    [InlineData(
        "--staged",
        "--stdin",
        "a.cs")]
    [InlineData(
        "--stdin",
        "--since",
        "main",
        "a.cs")]
    public void The_Modes_Exclude_One_Another(
        params string[] arguments)
        => Assert
            .Throws<ArgumentException>(
                () => CommandLineOptions.Parse(arguments));
}
