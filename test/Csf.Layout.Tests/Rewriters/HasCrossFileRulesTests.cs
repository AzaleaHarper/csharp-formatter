using Csf.Domain;
using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public class HasCrossFileRulesTests
{
    [Fact]
    public void Returns_False_When_The_Default_CrossFile_Rule_Is_Disabled()
    {
        // The per-file opt-out (csf_rule_unused_private_member = false, recorded as the id in
        // the disabled set) drops the only CrossFile rule, returning HasCrossFileRules to
        // false — so a file that disables the rule is keyed exactly as it was before the rule
        // existed (no workspace-fingerprint fold).
        Assert
            .False(
                SemanticRewriterPipeline
                    .HasCrossFileRules(
                        disabledRuleIds: new HashSet<string>(
                            StringComparer.Ordinal)
                        {
                            "unused_private_member"
                        }));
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

        Assert
            .False(
                SemanticRewriterPipeline
                    .HasCrossFileRules(
                        disabledRuleIds: new HashSet<string>
                        {
                            "cross_b"
                        },
                        ruleFactories: customFactories));
    }

    [Fact]
    public void Returns_True_For_Todays_Default_Config()
    {
        // Production reality after the flip: the one CrossFile rule (unused_private_member)
        // now ships ON by default, so under csf's resolved default config
        // (DefaultDisabledRules.Ids, which is empty) the public-facing static — which
        // FormatRunner calls — reads true. FormatRunner therefore folds the workspace
        // fingerprint into the per-file cache key by default (in workspace mode only — EDGE B
        // gates the fold on useWorkspace, so single-file runs are still keyed identically to
        // before any CrossFile rule existed).
        Assert
            .True(
                SemanticRewriterPipeline
                    .HasCrossFileRules(
                        disabledRuleIds: new HashSet<string>(
                            DefaultDisabledRules.Ids,
                            StringComparer.Ordinal)));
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

        Assert
            .True(
                SemanticRewriterPipeline
                    .HasCrossFileRules(
                        disabledRuleIds: new HashSet<string>(),
                        ruleFactories: customFactories));
    }

    private sealed class NoopRewriter
        : CSharpSyntaxRewriter { }
}
