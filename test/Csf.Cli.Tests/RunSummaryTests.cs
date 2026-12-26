using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The last line of a run over files: what changed (or would, under a check) and what csf
/// refused; no line for a run with neither.
/// </summary>
public sealed class RunSummaryTests
{
    [Theory]
    [InlineData(
        0,
        false,
        0,
        null)]
    [InlineData(
        0,
        true,
        0,
        null)]
    [InlineData(
        2,
        false,
        0,
        "2 changed")]
    [InlineData(
        2,
        true,
        0,
        "2 would change")]
    [InlineData(
        0,
        false,
        3,
        "3 refused")]
    [InlineData(
        0,
        true,
        3,
        "3 refused")]
    [InlineData(
        1,
        false,
        1,
        "1 changed, 1 refused")]
    [InlineData(
        3,
        true,
        1,
        "3 would change, 1 refused")]
    public void The_Line_Counts_What_Changed_And_What_Was_Refused(
        int changed,
        bool checkOnly,
        int refused,
        string? expected)
        => Assert.Equal(
            expected,
            RunSummary.Line(
                changed,
                checkOnly,
                refused));
}
