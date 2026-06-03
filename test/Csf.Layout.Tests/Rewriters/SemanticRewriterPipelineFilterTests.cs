using Csf.Domain;
using Csf.Layout.Rewriters.Semantic;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class SemanticRewriterPipelineFilterTests
{
    [Fact]
    public void Build_Omits_A_Disabled_Rule_But_Keeps_The_Rest()
    {
        var withAll
            = SemanticRewriterPipeline.RuleIds(
                disabledRuleIds: new HashSet<string>(
                    StringComparer.Ordinal));

        var withoutOne
            = SemanticRewriterPipeline.RuleIds(
                disabledRuleIds: new HashSet<string>(
                    StringComparer.Ordinal)
                {
                    "unused_using"
                });

        Assert.Contains(
            "unused_using",
            withAll);

        Assert.DoesNotContain(
            "unused_using",
            withoutOne);

        Assert.Equal(
            withAll.Count - 1,
            withoutOne
                .Count);
    }

    [Fact]
    public void Unused_Private_Member_Is_A_Known_Registered_Rule()
    {
        // The rule must be REGISTERED (present in the maximum rule set) — being off by
        // default is a config fact, not an absent registration. RuleIds with an empty
        // disabled set surfaces every registered id.
        Assert.Contains(
            "unused_private_member",
            SemanticRewriterPipeline.RuleIds(
                disabledRuleIds: new HashSet<string>(
                    StringComparer.Ordinal)));
    }

    [Fact]
    public void Unused_Private_Member_Is_Off_Under_The_Default_Disabled_Set()
    {
        // Under csf's production default (DefaultDisabledRules.Ids), the rule is filtered
        // out — RuleIds (what the pipeline builds) does not contain it. This is the
        // off-by-default guarantee the production callers (FormatRunner / CSharpDocBuilder,
        // which pass the resolved CsfOptions.DisabledRuleIds) inherit.
        Assert.DoesNotContain(
            "unused_private_member",
            SemanticRewriterPipeline.RuleIds(
                disabledRuleIds: new HashSet<string>(
                    DefaultDisabledRules.Ids,
                    StringComparer.Ordinal)));
    }

    [Fact]
    public void Unused_Private_Member_Turns_On_When_Its_Default_Off_Is_Lifted()
    {
        // The resolved disabled set with the default-off entry REMOVED (what
        // csf_rule_unused_private_member = true produces via CsfConfigResolver's override)
        // builds the rule into the pipeline.
        HashSet<string> enabledDisabledSet
            = new(
                DefaultDisabledRules.Ids,
                StringComparer.Ordinal);

        enabledDisabledSet
            .Remove(
                "unused_private_member");

        Assert.Contains(
            "unused_private_member",
            SemanticRewriterPipeline.RuleIds(
                disabledRuleIds: enabledDisabledSet));
    }
}
