using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Parsing of <c>--diff</c>: it goes with <c>--check</c>, whichever way the files are chosen,
/// and is refused without it.
/// </summary>
public sealed class CommandLineDiffTests
{
    [Fact]
    public void Diff_Goes_With_Every_Way_To_Choose_The_Files()
    {
        Assert.True(
            CommandLineOptions.Parse(
                [
                    "--check",
                    "--diff",
                    "--staged",
                ])
                .Diff);

        Assert.True(
            CommandLineOptions.Parse(
                [
                    "--diff",
                    "--since",
                    "main",
                    "-c",
                ])
                .Diff);

        Assert.True(
            CommandLineOptions.Parse(
                [
                    "--stdin",
                    "--check",
                    "--diff",
                    "Thing.cs",
                ])
                .Diff);
    }

    [Fact]
    public void Diff_Is_Off_Unless_Asked()
        => Assert.False(
            CommandLineOptions.Parse(
                [
                    "--check",
                    "src",
                ])
                .Diff);

    [Fact]
    public void Diff_Is_Taken_With_Check_Before_Or_After_It()
    {
        var options
            = CommandLineOptions.Parse(
                [
                    "--diff",
                    "src",
                    "--check",
                ]);

        Assert.True(options.Diff);

        Assert.True(options.CheckOnly);

        Assert.Equal(
            [
                "src",
            ],
            options.Paths);
    }

    [Fact]
    public void Diff_Without_Check_Is_Refused_And_Says_Why()
    {
        var exception
            = Assert.Throws<ArgumentException>(
                () => CommandLineOptions.Parse(
                    [
                        "--diff",
                        "src",
                    ]));

        Assert.Equal(
            "--diff needs --check: it prints what a check would change, and a run without --check writes the files",
            exception.Message);
    }

    [Fact]
    public void Help_Documents_Diff_And_Its_Limits()
    {
        Assert.Contains(
            "--diff",
            CommandLineOptions.HelpText,
            StringComparison.Ordinal);

        Assert.Contains(
            $"at most {UnifiedDiff.MaxLinesPerFile} lines",
            CommandLineOptions.HelpText,
            StringComparison.Ordinal);

        Assert.Contains(
            $"{DiffBudget.MaxLinesPerRun} for the run",
            CommandLineOptions.HelpText,
            StringComparison.Ordinal);
    }
}
