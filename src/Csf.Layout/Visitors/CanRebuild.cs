using Microsoft.CodeAnalysis;

namespace Csf.Layout.Visitors;

/// <summary>
/// Decides whether a node may be rebuilt from its parts (chopped or wrapped) rather than
/// kept as its one-line text.
/// </summary>
/// <remarks>
/// A comment or directive between the tokens would have no place in the rebuilt form, and
/// an interpolation hole kept flat cannot hold line breaks.
/// </remarks>
internal static class CanRebuild
{
    public static bool FromParts(
        SyntaxNode node)
        => !SemanticContext.InFlatInterpolationHole
            && CommentVisitor
                .HasNothingButWhitespaceInside(
                    node);
}
