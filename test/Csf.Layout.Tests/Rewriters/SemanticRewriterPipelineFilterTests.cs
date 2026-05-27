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
}
