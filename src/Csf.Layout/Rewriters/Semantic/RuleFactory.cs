using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// A semantic rewriter paired with the stable id that toggles it via <c>csf_rule_&lt;id&gt;</c>.
/// When <paramref name="PrefilterKind"/> is set, the pipeline skips the rule on any file whose
/// tree holds no node of that kind, saving the rebind and walk for rules whose targets are
/// absent from most files; the prefilter must therefore never skip a file the rule would change.
/// </summary>
public sealed record RuleFactory(
    Func<SemanticModel, CSharpSyntaxRewriter> Create,
    string Id,
    SyntaxKind? PrefilterKind = null);
