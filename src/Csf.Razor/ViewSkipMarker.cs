namespace Csf.Razor;

/// <summary>
/// csf's off-switch in a view: a comment <c>@* @csformat-skip *@</c> in front of the first
/// markup leaves the whole file as it is.
/// </summary>
public static class ViewSkipMarker
{
    private const string Marker
        = "@csformat-skip";

    public static bool IsPresent(
        string text)
    {
        if (!text.Contains(
            Marker,
            StringComparison.Ordinal))
        {
            return false;
        }

        var page
            = ViewReader.Read(
                isText: false,
                ViewParser.Parse(text)
                    .Root,
                text);

        return page
            .Items
            .TakeWhile(
                static item => item.Node is CommentNode
                    or DirectiveNode
                    or CodeNode)
            .Select(static item => item.Node)
            .OfType<CommentNode>()
            .Where(static comment => !comment.IsHtml)
            .Any(
                comment => IsMarker(
                    text
                        .AsSpan(
                            comment
                                .Span
                                .Start
                                + 2,
                            comment
                                .Span
                                .Length
                                - 4)
                        .Trim()));
    }

    // A note may follow it; `@csformat-skip-something` is another marker.
    private static bool IsMarker(
        ReadOnlySpan<char> comment)
        => comment.StartsWith(Marker)
        && (comment.Length == Marker.Length
            || !(char.IsLetterOrDigit(comment[Marker.Length])
                || comment[Marker.Length] is '-' or '_'));
}
