using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Where the comments of a comma-separated list go when a rewriter splits it into one piece
/// per item, so each survives once and in order: a comment that ends a comma's line belongs
/// to the item before it, an inline one after the comma (<c>a, /* b: */ b</c>) to the item
/// after.
/// </summary>
internal static class SplitTrivia
{
    /// <summary>The trailing trivia for the piece that ends at <paramref name="separator"/>.</summary>
    public static SyntaxTriviaList After(
        SyntaxToken separator)
    {
        List<SyntaxTrivia> trivia
            = new();

        foreach (var comment in separator
            .LeadingTrivia
            .Where(
                CommentTrivia.IsPlain))
        {
            trivia
                .Add(
                    SyntaxFactory.Space);

            trivia
                .Add(
                    comment);
        }

        if (EndsLine(
            separator
                .TrailingTrivia))
        {
            foreach (var comment in separator
                .TrailingTrivia
                .Where(
                    CommentTrivia.IsPlain))
            {
                trivia
                    .Add(
                        SyntaxFactory.Space);

                trivia
                    .Add(
                        comment);
            }
        }

        trivia
            .Add(
                SyntaxFactory.ElasticLineFeed);

        return SyntaxFactory
            .TriviaList(
                trivia);
    }

    /// <summary>
    /// The leading trivia for the piece that starts with <paramref name="item"/> after
    /// <paramref name="separator"/>.
    /// </summary>
    public static SyntaxTriviaList Before(
        SyntaxNode item,
        SyntaxToken separator)
    {
        List<SyntaxTrivia> trivia
            = new();

        if (!EndsLine(
            separator
                .TrailingTrivia))
        {
            foreach (var comment in separator
                .TrailingTrivia
                .Where(
                    CommentTrivia.IsPlain))
            {
                trivia
                    .Add(
                        comment);

                trivia
                    .Add(
                        SyntaxFactory.Space);
            }
        }

        trivia
            .AddRange(
                item
                    .GetLeadingTrivia()
                    .Where(
                        static trivia => !trivia
                            .IsKind(
                                SyntaxKind.WhitespaceTrivia)));

        return SyntaxFactory
            .TriviaList(
                trivia);
    }

    private static bool EndsLine(
        SyntaxTriviaList trailingTrivia)
        => trailingTrivia
            .Any(
                static trivia => trivia
                    .IsKind(
                        SyntaxKind.EndOfLineTrivia));

    /// <summary>
    /// <paramref name="node"/> without its comments: a part repeated on every piece (a
    /// declaration's type, an attribute target) keeps them on the first piece only.
    /// </summary>
    public static T? WithoutComments<T>(
        T? node)
        where T : SyntaxNode
        => node
            ?.ReplaceTokens(
                node
                    .DescendantTokens(),
                static (_, token) => WithoutComments(
                    token));

    public static SyntaxToken WithoutComments(
        SyntaxToken token)
        => token
            .WithLeadingTrivia(
                token
                    .LeadingTrivia
                    .Where(
                        static trivia => !CommentTrivia
                            .IsAny(
                                trivia)))
            .WithTrailingTrivia(
                token
                    .TrailingTrivia
                    .Where(
                        static trivia => !CommentTrivia
                            .IsAny(
                                trivia)));
}
