using System.Text.RegularExpressions;
using Csf.Render;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// Renders C# the way csf's round-trip check judges it, for the comment tests.
/// </summary>
internal static class RoundTripRendering
{
    /// <summary>
    /// Renders the source with no rewrite (the renderer alone) and asserts what csf's
    /// round-trip check asserts: the output's tokens equal the input's, and every comment
    /// and directive is still there, once.
    /// </summary>
    internal static string RenderKeepingEveryTokenAndComment(
        string source)
    {
        var tree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .Build(
                            (Microsoft.CodeAnalysis.CSharp.Syntax.CompilationUnitSyntax)tree
                                .GetRoot()))
                .Replace(
                    "\r\n",
                    "\n");

        var reparsed
            = CSharpSyntaxTree
                .ParseText(
                    formatted);

        Assert
            .Equal(
                Tokens(
                    tree),
                Tokens(
                    reparsed));

        Assert
            .Equal(
                Comments(
                    tree),
                Comments(
                    reparsed));

        return formatted;
    }

    private static List<string> Tokens(
        SyntaxTree tree)
        => tree
            .GetRoot()
            .DescendantTokens(
                descendIntoTrivia: true)
            .Select(static token => $"{token.Kind()} {token.Text}")
            .ToList();

    private static List<string> Comments(
        SyntaxTree tree)
        => tree
            .GetRoot()
            .DescendantTrivia(
                descendIntoTrivia: true)
            .Where(
                static trivia =>
                    trivia
                        .IsDirective
                    || trivia
                        .IsKind(
                            SyntaxKind.SingleLineCommentTrivia)
                    || trivia
                        .IsKind(
                            SyntaxKind.MultiLineCommentTrivia))
            .Select(
                static trivia =>
                    Regex
                        .Replace(
                            trivia.ToFullString(),
                            @"\s+",
                            " ")
                        .Trim())
            .Order()
            .ToList();
}
