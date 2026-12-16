using Csf.Layout.Visitors;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Where the comments of a comma-separated list go when a rewriter splits it into one
/// piece per item (<see cref="AttributeListSplitterRewriter"/>,
/// <see cref="SplitVariableDeclarationRewriter"/>), so each comment survives exactly once
/// and in order. A comma's trailing trivia that ends the
/// line (<c>a, // note</c>) belongs to the item before it; one that does not (the inline label
/// in <c>a, /* b: */ b</c>) belongs to the item after it, as do the item's own leading comments
/// (a comment on its own line above it). Comments in the comma's leading trivia (written
/// between the item and its comma) stay with the item before.
/// </summary>
internal static class SplitTrivia
{
    /// <summary>
    /// The trailing trivia for the piece that ends at <paramref name="separator"/>: the
    /// comma's comments that belong to the item before it, then an end of line.
    /// </summary>
    public static SyntaxTriviaList After(
        SyntaxToken separator)
    {
        List<SyntaxTrivia> trivia
            = new();

        foreach (var comment in separator
                .LeadingTrivia
                .Where(
                    IsPlainComment))
        {
            trivia
                .Add(
                    SyntaxFactory.Space);

            trivia
                .Add(
                    comment);
        }

        if (EndsLine(separator.TrailingTrivia))
        {
            foreach (var comment in separator
                    .TrailingTrivia
                    .Where(
                        IsPlainComment))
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
    /// <paramref name="separator"/>: the comma's inline label (when it does not end the
    /// line), then the item's own leading trivia (comments on their own lines above it,
    /// directives), each comment ending its line.
    /// </summary>
    public static SyntaxTriviaList Before(
        SyntaxNode item,
        SyntaxToken separator)
    {
        List<SyntaxTrivia> trivia
            = new();

        if (!EndsLine(
            separator.TrailingTrivia))
        {
            foreach (var comment in separator
                    .TrailingTrivia
                    .Where(
                        IsPlainComment))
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
                        static trivia =>
                            !trivia
                                .IsKind(
                                    SyntaxKind.WhitespaceTrivia)));

        return SyntaxFactory
            .TriviaList(
                trivia);
    }

    private static bool EndsLine(
        SyntaxTriviaList trailingTrivia)
        => trailingTrivia
            .Any(static trivia => trivia.IsKind(SyntaxKind.EndOfLineTrivia));

    /// <summary>
    /// A line or block comment: the kinds that can sit next to a comma. A doc comment
    /// only ever starts a line, so it travels with an item's leading trivia.
    /// </summary>
    private static bool IsPlainComment(
        SyntaxTrivia trivia)
        => trivia
            .IsKind(
                SyntaxKind.SingleLineCommentTrivia)
            || trivia
                .IsKind(
                    SyntaxKind.MultiLineCommentTrivia);

    /// <summary>
    /// <paramref name="node"/> with every comment removed from its trivia: a part shared by
    /// all the pieces (a declaration's type and modifiers, an attribute target) keeps its
    /// comments on the first piece only.
    /// </summary>
    public static T? WithoutComments<T>(
        T? node)
        where T : SyntaxNode
        => node
            ?.ReplaceTokens(
                node.DescendantTokens(),
                static (_, token) => WithoutComments(token));

    /// <summary><paramref name="token"/> with the comments removed from its trivia.</summary>
    public static SyntaxToken WithoutComments(
        SyntaxToken token)
        => token
            .WithLeadingTrivia(
                token
                    .LeadingTrivia
                    .Where(
                        static trivia =>
                            !CommentVisitor
                                .IsComment(
                                    trivia)))
            .WithTrailingTrivia(
                token
                    .TrailingTrivia
                    .Where(
                        static trivia =>
                            !CommentVisitor
                                .IsComment(
                                    trivia)));
}
