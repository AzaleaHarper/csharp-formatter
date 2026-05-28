using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// A semantic rewriter paired with the stable id used to toggle it via csf_rule_&lt;id&gt;.
/// </summary>
public sealed record RuleFactory(
    Func<SemanticModel, CSharpSyntaxRewriter> Create,
    string Id,
    RuleScope Scope = RuleScope.IntraFile);
