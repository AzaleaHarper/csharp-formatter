using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout;

/// <summary>
/// csf's own off-switch (spec § 4.15): a <c>// @csformat-skip</c> comment before a file's
/// first token leaves the whole file untouched. csf does not format it, and the
/// parameter reorder neither changes a signature declared in it nor any call it makes,
/// so no other file has to change for its sake. Every other file is formatted, every
/// <c>#if</c> branch included (spec § 4.14).
/// </summary>
/// <remarks>
/// The comment may carry a note after the marker (<c>// @csformat-skip: generated</c>,
/// <c>// @csformat-skip (vendored)</c>); <c>// @csformat-skip-rule(…)</c> is another
/// marker and does not switch the file off. A marker inside a branch that is off, or
/// below the first token, does not count.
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
            || !(char.IsLetterOrDigit(rest[0]) || rest[0] is '-' or '_');
    }
}
