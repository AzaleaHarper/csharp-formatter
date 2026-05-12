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
            else if (IsDirective(trivia))
            {
                AppendDirective(items, trivia);
            }
            else if (trivia.IsKind(SyntaxKind.DisabledTextTrivia))
            {
                AppendDisabledText(items, trivia);
            }
        }

        return items.Count == 0 ? DocEmpty.Instance : new DocConcat(items);
    }

    private static void AppendCommentLines(List<Doc> items, SyntaxTrivia trivia)
    {
        // Roslyn groups consecutive `///` lines into a single trivia whose continuation
        // lines come with their author-level indent baked in (e.g. `    /// Hi.`).
        // Block comments (`/* */`, `/** */`) work the same way but their internal
        // indentation often differs from the comment's opening column. The path is
        // the same: trim only the first line (which appears at our current indent),
        // and emit continuation lines at clamped-zero indent so the literal
        // whitespace in the line text places content at the author's original column.
        var isBlockComment = trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
            || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);
        var commentText = trivia.ToFullString();
        var lines = commentText.Split('\n');
        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            var line = lines[lineIndex].TrimEnd('\r');
            if (line.Length == 0 && lineIndex == lines.Length - 1)
            {
                continue;
            }

            if (lineIndex == 0)
            {
                items.Add(new DocText(line.TrimStart()));
                items.Add(new DocLine(LineMode.Hard));
                continue;
            }

            // For block comments, continuation lines have absolute column baked in —
            // emit at clamped-zero indent. For `///` doc comments, continuation lines
            // start at the same column as line 0 and should reflow at the current
            // indent — strip the author's leading whitespace and let the renderer
            // re-apply.
            if (isBlockComment)
            {
                items.Add(new DocOutdent(1024, new DocConcat(
                    [
                        new DocLine(LineMode.Hard),
                        new DocText(line),
                    ])));
                continue;
            }

            items.Add(new DocText(line.TrimStart()));
            items.Add(new DocLine(LineMode.Hard));
        }
    }

    private static void AppendDisabledText(List<Doc> items, SyntaxTrivia trivia)
    {
        // Roslyn moves code between `#if NOT_DEFINED` and `#endif` out of the syntax tree
        // and into DisabledTextTrivia. Per the Plan 2 "active-branch-only" strategy
        // (spec § 4.14), we preserve disabled text verbatim at the author's original
        // indent. The literal leading whitespace is baked into the trivia text, so
        // emitting each line at clamped-zero indent reproduces the source byte-for-byte.
        var disabledText = trivia.ToFullString();
        var lines = disabledText.Split('\n');
        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            var line = lines[lineIndex].TrimEnd('\r');
            if (line.Length == 0 && lineIndex == lines.Length - 1)
            {
                continue;
            }

            items.Add(new DocOutdent(1024, new DocLine(LineMode.Hard)));
            items.Add(new DocText(line));
        }

        items.Add(new DocLine(LineMode.Hard));
    }

    private static void AppendDirective(List<Doc> items, SyntaxTrivia trivia)
    {
        // Preprocessor directives (`#if`, `#endif`, `#region`, `#endregion`, `#nullable`,
        // `#pragma`, `#define`, `#undef`, `#warning`, `#error`, `#line`) render at column 0
        // per spec § 4.14, regardless of the surrounding indent. The outdent-by-1024 trick
        // (mirroring LayoutConstants.BlankLine) clamps the indent for the directive's
        // leading hard line to zero; the trailing hard line then returns to the current
        // indent for whatever follows.
        var directiveText = trivia.ToFullString().TrimEnd();
        items.Add(new DocOutdent(1024, new DocLine(LineMode.Hard)));
        items.Add(new DocText(directiveText));
        items.Add(new DocLine(LineMode.Hard));
    }

    private static bool IsComment(SyntaxTrivia trivia)
        => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
            || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
            || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
            || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

    private static bool IsDirective(SyntaxTrivia trivia)
        => trivia.IsDirective;
}
