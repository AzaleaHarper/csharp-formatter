using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Applies a per-line transform to the physical lines of a comment trivia of any kind and
/// rebuilds the trivia.
/// </summary>
/// <remarks>
/// The rebuilt text is re-parsed with <see cref="SyntaxFactory.ParseLeadingTrivia"/> so a
/// documentation comment keeps its kind rather than degrading to a plain comment.
/// </remarks>
internal static class CommentLineEditor
{
    /// <summary>
    /// Returns <paramref name="trivia"/> with <paramref name="tryRewriteLine"/> applied to each
    /// physical line, or the same trivia when no line changes.
    /// </summary>
    /// <param name="tryRewriteLine">Receives the 1-based file line number and the line text;
    /// returns the replacement line, or null to leave the line unchanged.</param>
    public static SyntaxTrivia Edit(
        SyntaxTrivia trivia,
        Func<string, string?> tryRewriteLine)
    {
        if (!CommentTrivia
            .IsAny(
                trivia))
        {
            return trivia;
        }

        var lines
            = trivia
                .ToFullString()
                .Split(
                    '\n');

        var changed
            = false;

        for (
            var index = 0;
            index < lines.Length;
            index++)
        {
            var rewritten
                = tryRewriteLine(
                    lines[index]);

            if (rewritten is null)
            {
                continue;
            }

            lines[index]
                = rewritten;

            changed
                = true;
        }

        if (!changed)
        {
            return trivia;
        }

        return SyntaxFactory
            .ParseLeadingTrivia(
                string
                    .Join(
                        '\n',
                        lines))
            .First();
    }
}
