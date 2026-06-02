using System.Linq;
using Csf.Layout.Rewriters.Semantic;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public class RuleScopeTests
{
    [Fact]
    public void Every_Production_Rule_Factory_Declares_IntraFile_Scope()
    {
        // Audit-as-test: today every rewriter's output is determined solely by its own
        // file's content + the resolved config. The day someone adds a CrossFile rule,
        // they must consciously update this list AND know that doing so extends the
        // FormatCache key with a workspace fingerprint (see L1 spec).
        var ruleFactories
            = SemanticRewriterPipeline.AllRuleFactories(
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

        Assert.Empty(
            crossFileIds);
    }
}
