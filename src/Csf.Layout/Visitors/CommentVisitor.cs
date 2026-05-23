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
    /// <summary>
    /// Builds Doc for comment trivia stranded in the gap between an attribute list's
    /// closing <c>]</c> and the type/member it decorates: <c>[Obsolete] /* note */ class C</c>.
    /// Roslyn parks the comment in the <c>]</c> token's trailing trivia, which neither
    /// <see cref="AttributeVisitor"/> nor <see cref="BuildLeading(SyntaxNode)"/> route.
    /// Emits each comment on its own line followed by a line break — call this when the
    /// caller has already emitted the line break ABOVE the comment (e.g. the attribute
    /// list ends with one). Returns <see cref="DocEmpty"/> when the gap is whitespace-only.
    /// </summary>
    public static Doc BuildBetween(
        SyntaxToken precedingCloseBracket)
        => BuildFromTriviaList(SkipSameLineTrailingComment(precedingCloseBracket.TrailingTrivia));

    private static Doc BuildFromTriviaList(
        IEnumerable<SyntaxTrivia> triviaList)
    {
        var items
            = new List<Doc>();

        foreach (var trivia in triviaList)
        {
            if (IsComment(trivia))
            {
                AppendCommentLines(
                    items,
                    trivia);
            }
            else if (IsDirective(trivia))
            {
                AppendDirective(
                    items,
                    trivia);
            }
            else if (trivia.IsKind(SyntaxKind.DisabledTextTrivia))
            {
                AppendDisabledText(
                    items,
                    trivia);
            }
        }

        return items.Count == 0
            ? DocEmpty.Instance
            : new DocConcat(
                items);
    }

    /// <summary>
    /// Returns the trivia that follows the first end-of-line trivia, dropping any
    /// same-line trailing comment already emitted by <see cref="BuildSameLineTrailing"/>.
    /// When there is no newline the whole list is same-line content and nothing is
    /// returned; this keeps a comment from being emitted twice.
    /// </summary>
    private static IEnumerable<SyntaxTrivia> SkipSameLineTrailingComment(
        SyntaxTriviaList triviaList)
    {
        var seenEndOfLine
            = false;

        foreach (var trivia in triviaList)
        {
            if (seenEndOfLine)
            {
                yield return trivia;

                continue;
            }

            if (trivia.IsKind(SyntaxKind.EndOfLineTrivia))
            {
                seenEndOfLine
                    = true;
            }
        }
    }

    /// <summary>
    /// Builds Doc for every comment stranded in the gap before <paramref name="token"/> —
    /// both the same-line trailing trivia of the PRECEDING token (<c>) // note</c>) and
    /// <paramref name="token"/>'s own leading trivia (a comment on its own line above the
    /// token). Used for the gap between an expression-bodied member's header <c>)</c> and
    /// its <c>=&gt;</c> arrow, where the author may write a comment on either side of the
    /// line break. Each comment is emitted on its own line followed by a hard break;
    /// returns <see cref="DocEmpty"/> when the gap is whitespace-only.
    /// </summary>
    public static Doc BuildGapBefore(
        SyntaxToken token)
    {
        var triviaList
            = new List<SyntaxTrivia>();

        triviaList
            .AddRange(
                token
                    .GetPreviousToken()
                    .TrailingTrivia);

        triviaList
            .AddRange(
                token
                    .LeadingTrivia);

        return BuildFromTriviaList(
            triviaList);
    }

    /// <summary>
    /// Builds Doc for a block comment found in <paramref name="token"/>'s trailing
    /// trivia, emitted INLINE (a leading space + the <c>/* … */</c> text, no line
    /// break) so a caller can splice an operand-token comment between expression
    /// operands: <c>a /* x */ + b</c>. Returns <see cref="DocEmpty"/> when there is
    /// no block comment.
    /// </summary>
    public static Doc BuildInline(
        SyntaxToken token)
    {
        foreach (var trivia in token.TrailingTrivia)
        {
            if (trivia.IsKind(SyntaxKind.MultiLineCommentTrivia))
            {
                return new DocConcat(
                    [
                        new DocText(
                            " "),
                        new DocText(
                            trivia
                                .ToFullString()
                                .Trim())
                    ]);
            }
        }

        return DocEmpty.Instance;
    }

    public static Doc BuildLeading(
        SyntaxNode node)
        => BuildFromTriviaList(node.GetLeadingTrivia());

    public static Doc BuildLeading(
        SyntaxToken token)
        => BuildFromTriviaList(token.LeadingTrivia);

    /// <summary>
    /// Builds Doc for comment trivia parked in <paramref name="token"/>'s LEADING
    /// trivia, emitted as a leading line break followed by each comment — the
    /// <see cref="BuildPreceding"/> shape, but reading leading rather than trailing
    /// trivia. Call this when the caller emits the line break BELOW the comment
    /// (e.g. an own-line comment above an <c>else</c> keyword, where
    /// <c>BuildElseClause</c> supplies the line the <c>else</c> sits on). Returns
    /// <see cref="DocEmpty"/> when there is no comment trivia.
    /// </summary>
    public static Doc BuildLeadingAsPreceding(
        SyntaxToken token)
    {
        var doc
            = BuildFromTriviaList(
                token
                    .LeadingTrivia);

        if (doc is DocEmpty)
        {
            return DocEmpty.Instance;
        }

        return new DocConcat(
            [
                new DocLine(
                    LineMode.Hard),
                TrimTrailingHardLine(
                    doc)
            ]);
    }

    private static Doc TrimTrailingHardLine(
        Doc comments)
    {
        if (comments is not DocConcat concat
            || concat.Items.Count == 0)
        {
            return comments;
        }

        if (concat
                .Items[^1] is not DocLine
            {
                Mode: LineMode.Hard
            })
        {
            return comments;
        }

        return new DocConcat(
            concat
                .Items
                .Take(
                    concat.Items.Count - 1)
                .ToList());
    }

    /// <summary>
    /// Builds Doc for comment trivia parked in <paramref name="precedingToken"/>'s
    /// trailing trivia, emitted as a leading line break followed by each comment —
    /// call this when the caller emits the line break BELOW the comment (e.g. a comment
    /// leading an <c>else</c> keyword, or a trailing comment on a switch expression's
    /// last arm, where the next construct supplies its own line). Returns
    /// <see cref="DocEmpty"/> when there is no comment trivia.
    /// </summary>
    public static Doc BuildPreceding(
        SyntaxToken precedingToken)
    {
        var doc
            = BuildFromTriviaList(
                precedingToken
                    .TrailingTrivia);

        if (doc is DocEmpty)
        {
            return DocEmpty.Instance;
        }

        // BuildFromTriviaList already appends a trailing hard line per comment; the
        // next construct emits its own leading line, so trim the redundant trailing
        // one and prepend a leading line instead.
        return new DocConcat(
            [
                new DocLine(
                    LineMode.Hard),
                TrimTrailingHardLine(
                    doc)
            ]);
    }

    /// <summary>
    /// Builds Doc for a comment in <paramref name="token"/>'s trailing trivia ONLY when
    /// that comment sits on the same source line as the token — i.e. it precedes the
    /// first end-of-line trivia (<c>[InlineData("42")] // note</c>). A comment that
    /// appears after a newline is on its own line and is left for
    /// <see cref="BuildBetween"/>. Emits a leading space + the comment text, no line
    /// break. Returns <see cref="DocEmpty"/> when there is no same-line comment.
    /// </summary>
    public static Doc BuildSameLineTrailing(
        SyntaxToken token)
    {
        foreach (var trivia in token.TrailingTrivia)
        {
            if (trivia.IsKind(SyntaxKind.EndOfLineTrivia))
            {
                return DocEmpty.Instance;
            }

            if (IsComment(trivia))
            {
                return new DocConcat(
                    [
                        new DocText(
                            " "),
                        new DocText(
                            trivia
                                .ToFullString()
                                .TrimEnd(
                                    '\r',
                                    '\n'))
                    ]);
            }
        }

        return DocEmpty.Instance;
    }

    private static bool IsComment(
        SyntaxTrivia trivia)
        => trivia
            .IsKind(
                SyntaxKind.SingleLineCommentTrivia)
            || trivia
                .IsKind(
                    SyntaxKind.MultiLineCommentTrivia)
            || trivia
                .IsKind(
                    SyntaxKind.SingleLineDocumentationCommentTrivia)
            || trivia
                .IsKind(
                    SyntaxKind.MultiLineDocumentationCommentTrivia);

    /// <summary>
    /// Builds Doc for any same-line trailing comments on <paramref name="node"/>'s
    /// last token: <c>var x = 1; // trailing</c>. Emits a leading space + the comment
    /// text, with no line break (callers are responsible for the surrounding newline).
    /// Returns <see cref="DocEmpty"/> if no trailing comment.
    /// </summary>
    public static Doc BuildTrailing(
        SyntaxNode node)
        => BuildTrailingFromTriviaList(node.GetTrailingTrivia());

    private static Doc BuildTrailingFromTriviaList(
        SyntaxTriviaList triviaList)
    {
        foreach (var trivia in triviaList)
        {
            if (IsComment(trivia))
            {
                return new DocConcat(
                    [
                        new DocText(
                            " "),
                        new DocText(
                            trivia
                                .ToFullString()
                                .TrimEnd(
                                    '\r',
                                    '\n'))
                    ]);
            }
        }

        return DocEmpty.Instance;
    }

    /// <summary>
    /// Builds Doc for any same-line trailing comments parked in
    /// <paramref name="token"/>'s trailing trivia: <c>Member, // note</c> where the
    /// comment sits on the list-separator comma. Emits a leading space + the comment
    /// text, with no line break. Returns <see cref="DocEmpty"/> if no trailing comment.
    /// </summary>
    public static Doc BuildTrailing(
        SyntaxToken token)
        => BuildTrailingFromTriviaList(token.TrailingTrivia);

    private static void AppendCommentLines(
        List<Doc> items,
        SyntaxTrivia trivia)
    {
        // Roslyn groups consecutive `///` lines into a single trivia whose continuation
        // lines come with their author-level indent baked in (e.g. `    /// Hi.`).
        // Block comments (`/* */`, `/** */`) work the same way but their internal
        // indentation often differs from the comment's opening column.
        //
        // Emission shape:
        //   line 0:           DocText(line, trimmed) — emits at the caller's current indent
        //   continuations:
        //     block comments: DocOutdent(DocLine + DocText) — clamped-0 newline,
        //                     then literal text with absolute column baked in
        //     ///  comments:  DocLine + DocText(trimmed) — reflow at current indent
        //   trailing:         DocLine(Hard) — transition back to caller's indent for next content
        var isBlockComment
            = trivia.IsKind(SyntaxKind.MultiLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

        var commentText
            = trivia
                .ToFullString();

        var lines
            = commentText
                .Split(
                    '\n');

        for (
            var lineIndex = 0;
            lineIndex < lines.Length;
            lineIndex++)
        {
            var line
                = lines[lineIndex]
                    .TrimEnd(
                        '\r');

            if (line.Length == 0
                && lineIndex == lines.Length - 1)
            {
                continue;
            }

            if (lineIndex == 0)
            {
                items
                    .Add(
                        new DocText(
                            line
                                .TrimStart()));

                continue;
            }

            if (isBlockComment)
            {
                items
                    .Add(
                        new DocOutdent(
                            1024,
                            new DocConcat(
                                [
                                    new DocLine(
                                        LineMode.Hard),
                                    new DocText(
                                        line),
                                ])));

                continue;
            }

            items
                .Add(
                    new DocLine(
                        LineMode.Hard));

            items
                .Add(
                    new DocText(
                        line
                            .TrimStart()));
        }

        items
            .Add(
                new DocLine(
                    LineMode.Hard));
    }

    private static void AppendDirective(
        List<Doc> items,
        SyntaxTrivia trivia)
    {
        // Preprocessor directives (`#if`, `#endif`, `#region`, `#endregion`, `#nullable`,
        // `#pragma`, `#define`, `#undef`, `#warning`, `#error`, `#line`) render at column 0
        // per spec § 4.14, regardless of the surrounding indent. The outdent-by-1024 trick
        // (mirroring LayoutConstants.BlankLine) clamps the indent for the directive's
        // leading hard line to zero; the trailing hard line then returns to the current
        // indent for whatever follows.
        var directiveText
            = trivia
                .ToFullString()
                .TrimEnd();

        items
            .Add(
                new DocOutdent(
                    1024,
                    new DocLine(
                        LineMode.Hard)));

        items
            .Add(
                new DocText(
                    directiveText));

        items
            .Add(
                new DocLine(
                    LineMode.Hard));
    }

    private static void AppendDisabledText(
        List<Doc> items,
        SyntaxTrivia trivia)
    {
        // Roslyn moves code between `#if NOT_DEFINED` and `#endif` out of the syntax tree
        // and into DisabledTextTrivia. Per the Plan 2 "active-branch-only" strategy
        // (spec § 4.14), we preserve disabled text verbatim at the author's original
        // indent. The literal leading whitespace is baked into the trivia text, so
        // emitting each line at clamped-zero indent reproduces the source byte-for-byte.
        var disabledText
            = trivia
                .ToFullString();

        var lines
            = disabledText
                .Split(
                    '\n');

        for (
            var lineIndex = 0;
            lineIndex < lines.Length;
            lineIndex++)
        {
            var line
                = lines[lineIndex]
                    .TrimEnd(
                        '\r');

            if (line.Length == 0
                && lineIndex == lines.Length - 1)
            {
                continue;
            }

            items
                .Add(
                    new DocOutdent(
                        1024,
                        new DocLine(
                            LineMode.Hard)));

            items
                .Add(
                    new DocText(
                        line));
        }

        items
            .Add(
                new DocLine(
                    LineMode.Hard));
    }

    private static bool IsDirective(
        SyntaxTrivia trivia)
        => trivia
            .IsDirective;
}
