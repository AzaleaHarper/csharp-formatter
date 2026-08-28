using Csf.Layout.Rewriters.Semantic;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public class RuleFactoryScopeTests
{
    [Fact]
    public void Default_Scope_Is_IntraFile()
    {
        // A factory built without an explicit Scope reads as IntraFile — keeps every
        // existing rule registration in SemanticRewriterPipeline a one-liner today.
        RuleFactory ruleFactory
            = new(
                Create: _ => new TestRewriter(),
                Id: "x");

        Assert
            .Equal(
                RuleScope.IntraFile,
                ruleFactory.Scope);
    }

    [Fact]
    public void Explicit_CrossFile_Scope_Is_Preserved()
    {
        // When a future rewriter declares CrossFile, the factory carries it through to
        // HasCrossFileRules. Constructing the factory must not silently swap it back.
        RuleFactory ruleFactory
            = new(
                Create: _ => new TestRewriter(),
                Id: "y",
                Scope: RuleScope.CrossFile);

        Assert
            .Equal(
                RuleScope.CrossFile,
                ruleFactory.Scope);
    }

    private sealed class TestRewriter
        : Microsoft.CodeAnalysis.CSharp.CSharpSyntaxRewriter { }
}
