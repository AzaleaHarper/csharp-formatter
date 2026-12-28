using System.Text;
using Csf.Razor;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Cli.Tests;

/// <summary>
/// The C# of a view as its tokens and comments, a space between each two: enough to compare two
/// pieces of C#, and nothing of csf's own layout of C# in a test that is about a page.
/// </summary>
internal sealed class TokenPieces
    : ICSharpPieces
{
    public string Flat(
        string expression)
        => Tokens(expression);

    public string LayOut(
        string code,
        PieceKind kind,
        int margin,
        string prefix,
        int suffix)
        => $"{prefix}{Tokens(code)}";

    private static string Tokens(
        string code)
    {
        StringBuilder text
            = new();

        void AppendComments(
            SyntaxTriviaList trivia)
        {
            foreach (var comment in trivia)
            {
                if (!comment.IsKind(SyntaxKind.WhitespaceTrivia)
                    && !comment.IsKind(SyntaxKind.EndOfLineTrivia))
                {
                    text
                        .Append(comment.ToString())
                        .Append(
                            comment.IsKind(SyntaxKind.SingleLineCommentTrivia)
                                ? '\n'
                                : ' ');
                }
            }
        }

        foreach (var token in SyntaxFactory.ParseTokens(code))
        {
            AppendComments(token.LeadingTrivia);

            text
                .Append(token.Text)
                .Append(' ');

            AppendComments(token.TrailingTrivia);
        }

        // A stand-in for markup, `__csf_markup_0__();`, stays in one piece.
        return text
            .ToString()
            .Replace(
                "__ ( ) ;",
                "__();",
                StringComparison.Ordinal)
            .TrimEnd();
    }
}
