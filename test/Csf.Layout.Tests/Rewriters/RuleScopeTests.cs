using Csf.Layout.Rewriters.Semantic;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public class RuleScopeTests
{
    [Fact]
    public void Unused_Private_Member_Is_The_Only_CrossFile_Rule()
    {
        // Audit-as-test: csf's FIRST (and so far only) CrossFile rule is
        // unused_private_member — its output for one file depends on sibling/generated
        // trees, so enabling it extends the FormatCache key with a workspace fingerprint
        // (see L1 spec). Anyone adding a SECOND CrossFile rule must consciously update this
        // list AND understand the same cache-key implication.
        var ruleFactories
            = SemanticRewriterPipeline
                .AllRuleFactories(
                    notPatternAllowed: true,
                    rawStringLiteralsAllowed: true,
                    switchExpressionAllowed: true,
                    targetTypedDefaultAllowed: true,
                    targetTypedNewAllowed: true);

        var crossFileIds
            = ruleFactories
                .Where(ruleFactory => ruleFactory.Scope == RuleScope.CrossFile)
                .Select(ruleFactory => ruleFactory.Id)
                .ToList();

        Assert
            .Equal(
                [
                    "unused_private_member"
                ],
                crossFileIds);
    }
}
