using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// The layout of code that its position keeps on one line while the line fits (spec § 4.3,
/// flat-preferring positions): <paramref name="flat"/> when its first line fits in the width
/// with the rest of its line, and otherwise <paramref name="wrapped"/>, the visitors' layout,
/// which breaks the code where it can. Until 2026-12-12 these positions kept the flat text
/// at any width (wrap to 80); a line that fits is unchanged.
/// </summary>
/// <remarks>
/// The flat text is kept at any width inside an interpolation hole that must stay on one
/// line, and when <paramref name="code"/> holds a comment or a directive, which the wrapped
/// layout would not always place.
/// </remarks>
internal static class FlatWhileItFits
{
    public static Doc Build(
        SyntaxNode code,
        Doc flat,
        Func<Doc> wrapped)
    {
        // A binary chain holding a `//` comment its wrapped form places never keeps the
        // flat text: that text carries the comment's line break (BinaryExpressionVisitor).
        if (code is BinaryExpressionSyntax binary
            && BinaryExpressionVisitor
                .HoldsALineCommentTheWrappedFormPlaces(
                    binary))
        {
            return wrapped();
        }

        return SemanticContext.InFlatInterpolationHole
            || !CommentVisitor
                .HasNothingButWhitespaceInside(
                    code)
            ? flat
            : new DocFirstLineChoice(
                Otherwise: wrapped(),
                WhenFirstLineFits: flat);
    }
}
