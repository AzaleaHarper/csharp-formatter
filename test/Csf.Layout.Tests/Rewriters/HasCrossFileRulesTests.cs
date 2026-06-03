using System;
using System.Collections.Generic;
using Csf.Domain;
using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public class HasCrossFileRulesTests
{
    [Fact]
    public void Returns_False_For_Todays_Default_Config()
    {
        // Production reality: the one CrossFile rule (unused_private_member) ships OFF by
        // default, so under csf's resolved default config (DefaultDisabledRules.Ids) the
        // public-facing static — which FormatRunner calls — reads false, and cache keys
        // stay byte-identical to before any CrossFile rule existed.
        Assert.False(
            SemanticRewriterPipeline.HasCrossFileRules(
                disabledRuleIds: new HashSet<string>(
                    DefaultDisabledRules.Ids,
                    StringComparer.Ordinal)));
    }

    [Fact]
    public void Returns_False_When_The_Only_CrossFile_Rule_Is_Disabled()
    {
        // SP1's escape hatch (`csf_rule_<id>=false`) drops the key extension too —
        // disabling cross_b returns the file to the cached fast path.
        var customFactories
            = new[]
            {
                new RuleFactory(
                    Create: _ => new NoopRewriter(),
                    Id: "intra_a",
                    Scope: RuleScope.IntraFile),
                new RuleFactory(
                    Create: _ => new NoopRewriter(),
                    Id: "cross_b",
                    Scope: RuleScope.CrossFile),
            };

        Assert.False(
            SemanticRewriterPipeline.HasCrossFileRules(
                disabledRuleIds: new HashSet<string>
                {
                    "cross_b"
                },
                ruleFactories: customFactories));
    }

    [Fact]
    public void Returns_True_When_A_CrossFile_Factory_Is_Enabled()
    {
        // Parameterized overload: caller supplies a custom factory list including one
        // CrossFile rule. The decision logic must surface its presence.
        var customFactories
            = new[]
            {
                new RuleFactory(
                    Create: _ => new NoopRewriter(),
                    Id: "intra_a",
                    Scope: RuleScope.IntraFile),
                new RuleFactory(
                    Create: _ => new NoopRewriter(),
                    Id: "cross_b",
                    Scope: RuleScope.CrossFile),
            };

        Assert.True(
            SemanticRewriterPipeline.HasCrossFileRules(
                disabledRuleIds: new HashSet<string>(),
                ruleFactories: customFactories));
    }

    [Fact]
    public void Returns_True_When_The_Default_CrossFile_Rule_Is_Enabled()
    {
        // Lifting the default-off (csf_rule_unused_private_member = true) makes the real
        // registered CrossFile rule active, so FormatRunner folds the workspace fingerprint
        // into the per-file cache key.
        HashSet<string> enabledDisabledSet
            = new(
                DefaultDisabledRules.Ids,
                StringComparer.Ordinal);

        enabledDisabledSet
            .Remove(
                "unused_private_member");

        Assert.True(
            SemanticRewriterPipeline.HasCrossFileRules(
                disabledRuleIds: enabledDisabledSet));
    }

    private sealed class NoopRewriter
        : CSharpSyntaxRewriter { }
}
