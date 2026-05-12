using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for comment trivia attached to a syntax node: single-line
/// (<c>//</c>), multi-line (<c>/* */</c>), and XML doc (<c>///</c>, <c>/** */</c>).
/// Spec § 4.6 — XML doc preserved as written; § 4.12 (Plan 3) lifts long trailing
/// comments to their own line. Plan 2 preserves comments in place; this visitor
/// emits leading-trivia comments on their own line(s) before the parent
/// declaration / statement.
/// </summary>
/// <remarks>
/// Plan 2 / Task 21. Roslyn attaches comments as <see cref="SyntaxTrivia"/> on
/// the surrounding tokens — typically the leading trivia of a declaration's
/// first significant token. <see cref="BuildLeading"/> walks the leading trivia
/// of <paramref name="node"/>'s first token, extracts comment trivia (ignoring
/// whitespace and newlines — those are owned by the renderer), and emits each
/// comment followed by a hard line break. The result is then concatenated
/// before the visitor's own output, placing comments above their attached
/// declaration without disturbing existing layout.
/// </remarks>
internal static class CommentVisitor
{
    public static Doc BuildLeading(SyntaxNode node)
        => BuildFromTriviaList(node.GetLeadingTrivia());

    public static Doc BuildLeading(SyntaxToken token)
        => BuildFromTriviaList(token.LeadingTrivia);

    /// <summary>
    /// Builds Doc for any same-line trailing comments on <paramref name="node"/>'s
    /// last token: <c>var x = 1; // trailing</c>. Emits a leading space + the comment
    /// text, with no line break (callers are responsible for the surrounding newline).
    /// Returns <see cref="DocEmpty"/> if no trailing comment.
    /// </summary>
    public static Doc BuildTrailing(SyntaxNode node)
    {
        foreach (var trivia in node.GetTrailingTrivia())
        {
            if (IsComment(trivia))
            {
                return new DocConcat([new DocText(" "), new DocText(trivia.ToFullString().TrimEnd())]);
            }
        }

        return DocEmpty.Instance;
    }

    private static Doc BuildFromTriviaList(SyntaxTriviaList triviaList)
    {
        var items = new List<Doc>();
        foreach (var trivia in triviaList)
        {
            if (IsComment(trivia))
            {
                AppendCommentLines(items, trivia);
            }
        }

        return items.Count == 0 ? DocEmpty.Instance : new DocConcat(items);
    }

    private static void AppendCommentLines(List<Doc> items, SyntaxTrivia trivia)
    {
        // Multi-line trivia (`/* */` and `/** */`) carries internal newlines we must
        // preserve verbatim; emit each physical line as its own DocText so the
        // renderer's indent applies uniformly. Single-line comments (`//` and `///`)
        // are always a single physical line — no Split needed but the shared path
        // works for both.
        var commentText = trivia.ToFullString();
        var lines = commentText.Split('\n');
        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            var line = lines[lineIndex].TrimEnd('\r');
            if (line.Length == 0 && lineIndex == lines.Length - 1)
            {
                continue;
            }

            items.Add(new DocText(line.TrimStart()));
            items.Add(new DocLine(LineMode.Hard));
        }
    }

    private static bool IsComment(SyntaxTrivia trivia)
        => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
            || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
            || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
            || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);
}
