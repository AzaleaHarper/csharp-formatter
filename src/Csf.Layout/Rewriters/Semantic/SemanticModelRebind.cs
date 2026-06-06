using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Rebinds a multi-TFM extra <see cref="SemanticModel"/> onto the syntax tree a node
/// CURRENTLY belongs to, so the model can be queried about that node.
/// </summary>
/// <remarks>
/// <para>
/// The multi-TFM removal-safety rules (spec § 6 — <see cref="RedundantCastRewriter"/>,
/// <see cref="UnusedUsingRewriter"/>) fold over <c>[reboundPrimary, ...extraTfmModels]</c>.
/// The primary (element 0) is rebound onto the current tree by the pipeline's per-rule
/// <c>Rebind</c>, but the extra TFM models are bound to the file's ORIGINAL (parse-time)
/// tree — they are NOT rebound. An earlier semantic pass (e.g.
/// <c>concat_to_interpolation</c>, <c>invert_if</c>) re-parents nodes into a NEW tree, so
/// by the time a later rule queries an extra model about a node, that node is no longer in
/// the extra model's tree. <see cref="SemanticModel.GetTypeInfo(Microsoft.CodeAnalysis.SyntaxNode,System.Threading.CancellationToken)"/>
/// and friends then throw <c>ArgumentException: Syntax node is not within syntax tree</c>.
/// </para>
/// <para>
/// <see cref="OntoNodeTree"/> swaps the model's own tree for the node's CURRENT tree
/// (keeping every other tree + reference the TFM compilation carries) and returns a model
/// bound to it — mirroring what <see cref="RedundantNullForgivingRewriter"/>'s strip-diff
/// already does per query. When the model is already bound to the node's tree (element 0,
/// or a no-op earlier pipeline) the call short-circuits to the same model. The swap cannot
/// throw: <see cref="SemanticModel.SyntaxTree"/> is guaranteed present in
/// <see cref="SemanticModel.Compilation"/>.
/// </para>
/// </remarks>
internal static class SemanticModelRebind
{
    public static SemanticModel OntoNodeTree(
        SemanticModel model,
        SyntaxNode node)
    {
        if (ReferenceEquals(model.SyntaxTree, node.SyntaxTree))
        {
            return model;
        }

        return ((CSharpCompilation)model
            .Compilation)
            .ReplaceSyntaxTree(
                model
                    .SyntaxTree,
                node
                    .SyntaxTree)
            .GetSemanticModel(
                node
                    .SyntaxTree);
    }
}
