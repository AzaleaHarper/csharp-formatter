using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// A semantic rewriter paired with the stable id used to toggle it via csf_rule_&lt;id&gt;.
/// Optional <paramref name="PrefilterKind"/>: when non-null, the pipeline skips this
/// rule on any file whose syntax tree does not contain a node of that
/// <see cref="SyntaxKind"/> — avoiding the rebind, rewriter construction, and tree
/// walk for rules whose target nodes are absent from most files. The prefilter must
/// be SOUND (no false negatives that would skip a real transform).
/// </summary>
public sealed record RuleFactory(
    Func<SemanticModel, CSharpSyntaxRewriter> Create,
    string Id,
    SyntaxKind? PrefilterKind = null,
    RuleScope Scope = RuleScope.IntraFile);
