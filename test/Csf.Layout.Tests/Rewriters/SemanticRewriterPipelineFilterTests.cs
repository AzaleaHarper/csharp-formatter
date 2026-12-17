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
            = SemanticRewriterPipeline
                .RuleIds(
                    disabledRuleIds: new HashSet<string>(
                        StringComparer.Ordinal));

        var withoutOne
            = SemanticRewriterPipeline
                .RuleIds(
                    disabledRuleIds: new HashSet<string>(
                        StringComparer.Ordinal)
                    {
                        "unused_using"
                    });

        Assert
            .Contains(
                "unused_using",
                withAll);

        Assert
            .DoesNotContain(
                "unused_using",
                withoutOne);

        Assert
            .Equal(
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
        Assert
            .Contains(
                "unused_private_member",
                SemanticRewriterPipeline
                    .RuleIds(
                        disabledRuleIds: new HashSet<string>(
                            StringComparer.Ordinal)));
    }

    [Fact]
    public void Unused_Private_Member_Is_Off_When_Explicitly_Disabled()
    {
        // The per-file opt-out (csf_rule_unused_private_member = false, recorded as the id in
        // the disabled set) filters the rule back out of the built pipeline — the one
        // code-removal opt-out documented in the README.
        Assert
            .DoesNotContain(
                "unused_private_member",
                SemanticRewriterPipeline
                    .RuleIds(
                        disabledRuleIds: new HashSet<string>(
                            StringComparer.Ordinal)
                        {
                            "unused_private_member"
                        }));
    }

    [Fact]
    public void Unused_Private_Member_Is_On_Under_The_Default_Disabled_Set()
    {
        // Under csf's production default (DefaultDisabledRules.Ids, now empty), the rule is
        // BUILT into the pipeline — RuleIds (what the pipeline builds) contains it. This is the
        // on-by-default guarantee the production callers (FormatRunner / CSharpDocBuilder, which
        // pass the resolved CsfOptions.DisabledRuleIds) inherit; the rule still no-ops outside a
        // fully-sound workspace (single-file mode), so the default-on flip is byte-safe there.
        Assert
            .Contains(
                "unused_private_member",
                SemanticRewriterPipeline
                    .RuleIds(
                        disabledRuleIds: new HashSet<string>(
                            DefaultDisabledRules.Ids,
                            StringComparer.Ordinal)));
    }
}
