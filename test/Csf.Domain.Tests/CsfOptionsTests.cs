using Xunit;

namespace Csf.Domain.Tests;

public sealed class CsfOptionsTests
{
    [Fact]
    public void Default_Disables_No_Rules_And_Enables_Reorder()
    {
        var csfOptions
            = CsfOptions.Default;

        // Default's disabled set is EXACTLY the ship-off-by-default rule ids, which is now
        // EMPTY — every registered rule (including the CrossFile unused_private_member) ships
        // ON. So Default's disabled set is empty and an unconfigured run enables every rule.
        Assert
            .Equal(
                DefaultDisabledRules.Ids,
                csfOptions.DisabledRuleIds);

        Assert
            .Empty(
                csfOptions.DisabledRuleIds);

        Assert
            .True(
                csfOptions.ReorderMembers);

        Assert
            .True(
                csfOptions.ReorderParameters);

        Assert
            .True(
                csfOptions
                    .RuleEnabled(
                        "null_forgiving"));

        // The CrossFile unused_private_member rule is now ENABLED by default.
        Assert
            .True(
                csfOptions
                    .RuleEnabled(
                        "unused_private_member"));
    }

    [Fact]
    public void Default_Sorts_System_First_And_Does_Not_Separate_Groups()
    {
        var csfOptions
            = CsfOptions.Default;

        Assert
            .True(
                csfOptions.SortSystemDirectivesFirst);

        Assert
            .False(
                csfOptions.SeparateImportDirectiveGroups);
    }

    [Fact]
    public void Default_Whitespace_Matches_Csf_Current_Behavior()
    {
        var whitespaceOptions
            = WhitespaceOptions.Default;

        Assert
            .Equal(
                4,
                whitespaceOptions.IndentSize);

        Assert
            .Equal(
                IndentStyle.Space,
                whitespaceOptions.IndentStyle);

        Assert
            .Equal(
                LineEnding.Lf,
                whitespaceOptions.LineEnding);

        Assert
            .True(
                whitespaceOptions.InsertFinalNewline);

        Assert
            .True(
                whitespaceOptions.TrimTrailingWhitespace);

        Assert
            .False(
                whitespaceOptions.Utf8Bom);
    }

    [Fact]
    public void Fingerprint_Changes_With_Using_Sort_Flags()
    {
        var baseline
            = CsfOptions
                .Default
                .ConfigFingerprint(
                    memberReorderEnabled: true);

        var noSystemFirst
            = (CsfOptions.Default with
            {
                SortSystemDirectivesFirst = false
            })
                .ConfigFingerprint(
                    memberReorderEnabled: true);

        var separated
            = (CsfOptions.Default with
            {
                SeparateImportDirectiveGroups = true
            })
                .ConfigFingerprint(
                    memberReorderEnabled: true);

        Assert
            .NotEqual(
                baseline,
                noSystemFirst);

        Assert
            .NotEqual(
                baseline,
                separated);

        Assert
            .NotEqual(
                noSystemFirst,
                separated);
    }

    [Fact]
    public void RuleEnabled_Is_False_For_A_Disabled_Rule()
    {
        var csfOptions
            = CsfOptions.Default with
            {
                DisabledRuleIds
                    = new HashSet<string>
                    {
                        "unused_using"
                    }
            };

        Assert
            .False(
                csfOptions
                    .RuleEnabled(
                        "unused_using"));

        Assert
            .True(
                csfOptions
                    .RuleEnabled(
                        "null_forgiving"));
    }
}
