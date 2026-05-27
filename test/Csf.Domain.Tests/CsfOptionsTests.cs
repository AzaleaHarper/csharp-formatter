using Csf.Domain;
using Xunit;

namespace Csf.Domain.Tests;

public sealed class CsfOptionsTests
{
    [Fact]
    public void Default_Enables_Every_Rule_And_Reorder()
    {
        var csfOptions
            = CsfOptions.Default;

        Assert.Empty(
            csfOptions
                .DisabledRuleIds);

        Assert.True(
            csfOptions
                .ReorderMembers);

        Assert.True(
            csfOptions
                .ReorderParameters);

        Assert.True(
            csfOptions
                .RuleEnabled(
                    "null_forgiving"));
    }

    [Fact]
    public void Default_Whitespace_Matches_Csf_Current_Behavior()
    {
        var whitespaceOptions
            = WhitespaceOptions.Default;

        Assert.Equal(
            4,
            whitespaceOptions
                .IndentSize);

        Assert.Equal(
            IndentStyle.Space,
            whitespaceOptions
                .IndentStyle);

        Assert.Equal(
            LineEnding.Lf,
            whitespaceOptions
                .LineEnding);

        Assert.True(
            whitespaceOptions
                .InsertFinalNewline);

        Assert.True(
            whitespaceOptions
                .TrimTrailingWhitespace);

        Assert.False(
            whitespaceOptions
                .Utf8Bom);
    }

    [Fact]
    public void RuleEnabled_Is_False_For_A_Disabled_Rule()
    {
        var csfOptions
            = CsfOptions.Default with
            {
                DisabledRuleIds = new HashSet<string>
                {
                    "unused_using"
                }
            };

        Assert.False(
            csfOptions
                .RuleEnabled(
                    "unused_using"));

        Assert.True(
            csfOptions
                .RuleEnabled(
                    "null_forgiving"));
    }
}
