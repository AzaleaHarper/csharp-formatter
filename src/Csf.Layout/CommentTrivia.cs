using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout;

/// <summary>
/// The comment trivia kinds, named by what a rule needs to know about a comment: whether it
/// is one at all, whether a doc comment counts, and whether text may follow it on its line.
/// </summary>
internal static class CommentTrivia
{
    /// <summary>
    /// A comment that runs to the end of its line (<c>//</c> or <c>///</c>): nothing may
    /// follow it there.
    /// </summary>
    public static bool EndsTheLine(
        SyntaxTrivia trivia)
        => trivia.Kind() is SyntaxKind.SingleLineCommentTrivia
        or SyntaxKind.SingleLineDocumentationCommentTrivia;

    /// <summary>
    /// Any comment: line, block, or either kind of doc comment.
    /// </summary>
    public static bool IsAny(
        SyntaxTrivia trivia)
        => trivia.Kind() is SyntaxKind.SingleLineCommentTrivia
        or SyntaxKind.MultiLineCommentTrivia
        or SyntaxKind.SingleLineDocumentationCommentTrivia
        or SyntaxKind.MultiLineDocumentationCommentTrivia;

    /// <summary>
    /// A comment, a directive or the text a directive disables: trivia that puts text where
    /// a joined line has no place for it.
    /// </summary>
    public static bool IsAnyOrDirective(
        SyntaxTrivia trivia)
        => IsAny(trivia)
        || trivia.IsDirective
        || trivia.IsKind(SyntaxKind.DisabledTextTrivia);

    /// <summary>
    /// A block comment (<c>/* */</c> or <c>/** */</c>), which other text may follow on its line.
    /// </summary>
    public static bool IsBlock(
        SyntaxTrivia trivia)
        => trivia.Kind() is SyntaxKind.MultiLineCommentTrivia
        or SyntaxKind.MultiLineDocumentationCommentTrivia;

    /// <summary>
    /// A line or block comment, not a doc comment: a doc comment only ever starts a line, so
    /// it travels with the declaration it documents rather than with the token it follows.
    /// </summary>
    public static bool IsPlain(
        SyntaxTrivia trivia)
        => trivia.Kind() is SyntaxKind.SingleLineCommentTrivia
        or SyntaxKind.MultiLineCommentTrivia;

    /// <summary>
    /// A line or block comment, or a preprocessor directive: trivia a rewrite must keep in
    /// place rather than move or drop.
    /// </summary>
    public static bool IsPlainOrDirective(
        SyntaxTrivia trivia)
        => IsPlain(trivia)
        || trivia.IsDirective;
}
