using Microsoft.CodeAnalysis;

namespace Csf.Layout.Visitors;

/// <summary>
/// Whether a node may be rebuilt from its parts (chopped one item a line, wrapped at an
/// operator) rather than kept as the one-line text it was: not inside an interpolation hole
/// kept flat, and holding nothing but whitespace between its tokens, since a comment or a
/// directive would have no place in the rebuilt form.
/// </summary>
internal static class CanRebuild
{
    public static bool FromParts(
        SyntaxNode node)
        => !SemanticContext.InFlatInterpolationHole
            && CommentVisitor
                .HasNothingButWhitespaceInside(
                    node);
}
