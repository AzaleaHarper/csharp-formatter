using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Lays out code whose position keeps it on one line while the line fits (spec § 3):
/// <paramref name="flat"/> when its first line fits with the rest of its line, otherwise
/// <paramref name="wrapped"/>, the visitors' layout.
/// </summary>
/// <remarks>
/// The flat text is kept at any width inside an interpolation hole, which must stay on
/// one line, and when <paramref name="code"/> holds a comment or a directive, which the
/// wrapped layout would not always place.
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

        return !CanRebuild
            .FromParts(
                code)
            ? flat
            : new DocFirstLineChoice(
                Otherwise: wrapped(),
                WhenFirstLineFits: flat);
    }
}
