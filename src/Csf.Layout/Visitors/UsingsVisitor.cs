using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a file's using directives. Plan 1: emit each using's
/// normalized text on its own line, in author's order. Note: author trivia
/// (inline comments, #pragma annotations, etc. attached to using directives)
/// is dropped by <see cref="Microsoft.CodeAnalysis.SyntaxNodeExtensions.NormalizeWhitespace"/>.
/// Plan 3 will introduce the 4-block sort (System / others / using-static / aliases).
/// </summary>
internal static class UsingsVisitor
{
    public static Doc Build(
        IReadOnlyList<UsingDirectiveSyntax> usings)
    {
        if (usings.Count == 0)
        {
            return DocEmpty.Instance;
        }

        var items
            = new List<Doc>(
                usings.Count * 3);

        foreach (var usingDirective in usings)
        {
            // Leading trivia (file-top comments, comments above a specific using) emit
            // here so file-level commentary doesn't get dropped. Plan 3's 4-block sort
            // rebuilds using text from scratch and will re-route trivia accordingly.
            items
                .Add(
                    CommentVisitor.BuildLeading(
                        usingDirective));

            // WithoutTrivia first: NormalizeWhitespace preserves the using directive's
            // leading comments verbatim, but CommentVisitor already emitted them — so the
            // raw call would render every file-top comment twice.
            items
                .Add(
                    new DocText(
                        usingDirective
                            .WithoutTrivia()
                            .NormalizeWhitespace()
                            .ToFullString()
                            .TrimEnd()));

            // TrimEnd: NormalizeWhitespace appends trailing newline trivia we don't want.
            items
                .Add(
                    new DocLine(
                        LineMode.Hard));
        }

        return new DocConcat(
            items);
    }
}
