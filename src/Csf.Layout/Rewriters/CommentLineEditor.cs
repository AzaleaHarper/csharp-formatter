using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Shared scaffolding for the comment-trivia rewriters (<see cref="CanonicalTodoRewriter"/>,
/// <see cref="TodoAuthorRewriter"/>): walks a comment trivia's physical lines,
/// applies a per-line transform, and reconstructs the trivia. All four comment
/// kinds are handled — <c>//</c>, <c>///</c>, <c>/* */</c>, <c>/** */</c>.
/// </summary>
/// <remarks>
/// The reconstructed text is re-parsed with
/// <see cref="SyntaxFactory.ParseLeadingTrivia"/> so the trivia keeps its
/// original kind — a <c>///</c> documentation comment stays a documentation
/// comment rather than degrading to a plain comment.
/// </remarks>
internal static class CommentLineEditor
{
    private static readonly SyntaxKind[] CommentKinds =
    [
        SyntaxKind.MultiLineCommentTrivia,
        SyntaxKind.MultiLineDocumentationCommentTrivia,
        SyntaxKind.SingleLineCommentTrivia,
        SyntaxKind.SingleLineDocumentationCommentTrivia,
    ];

    /// <summary>
    /// Returns <paramref name="trivia"/> with <paramref name="tryRewriteLine"/>
    /// applied to each physical line. The callback receives the line's 1-based
    /// file line number and the line text, and returns the replacement line or
    /// <c>null</c> to leave the line unchanged. When no line changes, the
    /// original trivia is returned unchanged.
    /// </summary>
    public static SyntaxTrivia Edit(
        SyntaxTrivia trivia,
        Func<int, string, string?> tryRewriteLine)
    {
        if (!CommentKinds
            .Contains(
                trivia
                    .Kind()))
        {
            return trivia;
        }

        var triviaStartLine
            = trivia
                .GetLocation()
                .GetLineSpan()
                .StartLinePosition
                .Line;

        var lines
            = trivia
                .ToFullString()
                .Split(
                    '\n');

        var changed
            = false;

        for (
            var index
                = 0;
            index < lines.Length;
            index++)
        {
            var rewritten
                = tryRewriteLine(
                    triviaStartLine + index + 1,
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
                string.Join(
                    '\n',
                    lines))
            .First();
    }
}
