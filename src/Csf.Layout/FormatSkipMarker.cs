using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout;

/// <summary>
/// Detects csf's off-switch (spec § 15): a <c>// @csformat-skip</c> comment before a file's
/// first token leaves the whole file untouched, and the parameter reorder changes nothing
/// the file declares or reaches.
/// </summary>
/// <remarks>
/// A note may follow the marker (<c>// @csformat-skip: generated</c>), but
/// <c>// @csformat-skip-rule(…)</c> is a different marker and must not match; hence the
/// check on the character after the marker.
/// </remarks>
public static class FormatSkipMarker
{
    public const string Marker
        = "@csformat-skip";

    /// <summary>True when the text's leading trivia holds the marker comment.</summary>
    public static bool IsPresent(
        string text)
        => text
            .Contains(
                Marker,
                StringComparison.Ordinal)
            && SyntaxFactory
                .ParseLeadingTrivia(
                    text)
                .Any(
                    IsMarkerComment);

    /// <summary>True when the tree's leading trivia holds the marker comment.</summary>
    public static bool IsPresent(
        SyntaxTree tree)
        => tree
            .GetRoot()
            .GetFirstToken(
                includeZeroWidth: true)
            .LeadingTrivia
            .Any(
                IsMarkerComment);

    private static bool IsMarkerComment(
        SyntaxTrivia trivia)
    {
        if (!trivia
            .IsKind(
                SyntaxKind.SingleLineCommentTrivia))
        {
            return false;
        }

        var body
            = trivia
                .ToString()
                .AsSpan(
                    2)
                .TrimStart();

        if (!body
            .StartsWith(
                Marker,
                StringComparison.Ordinal))
        {
            return false;
        }

        var rest
            = body[Marker.Length..];

        return rest
            .IsEmpty
            || !(char
                .IsLetterOrDigit(
                    rest[0])
                || rest[0] is '-'
                    or '_');
    }
}
