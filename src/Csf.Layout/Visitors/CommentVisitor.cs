using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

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
    /// Builds Doc for the leading-trivia comments of an argument (or any node whose
    /// comments precede it on the same logical line as well as above it). An OWN-LINE
    /// comment — one followed by an end-of-line before the node's token (<c>// note\n2</c>)
    /// — is emitted on its own line via <see cref="BuildLeading(SyntaxNode)"/>. An INLINE
    /// block comment — a <c>/* label: */</c> that sits on the SAME line as the node's
    /// first token, with no end-of-line between it and the token — is emitted inline as
    /// <c>/* label: */ </c> (trailing space) so the node follows on the same line. Both
    /// may coexist: <c>// above\n/* x */ value</c> emits the <c>// above</c> on its own
    /// line, then <c>/* x */ </c> inline before <c>value</c>.
    /// </summary>
    public static Doc BuildArgumentLeading(
        SyntaxNode node)
    {
        var syntaxTriviaList
            = node
                .GetLeadingTrivia();

        if (!HasInlineLeadingBlockComment(
            syntaxTriviaList))
        {
            return BuildLeading(
                node);
        }

        return new DocConcat(
            [
                BuildFromTriviaList(
                    OwnLineLeadingTrivia(
                        syntaxTriviaList)),
                BuildInlineLeadingBlockComment(
                    syntaxTriviaList),
            ]);
    }

    /// <summary>
    /// The trivia up to and INCLUDING the last end-of-line — every own-line comment that
    /// precedes the node, leaving the same-line inline tail for
    /// <see cref="BuildInlineLeadingBlockComment"/>.
    /// </summary>
    private static IEnumerable<SyntaxTrivia> OwnLineLeadingTrivia(
        SyntaxTriviaList leadingTrivia)
    {
        var lastEndOfLineIndex
            = LastEndOfLineIndex(
                leadingTrivia);

        for (
            var index = 0;
            index <= lastEndOfLineIndex;
            index++)
        {
            yield return leadingTrivia[index];
        }
    }

    /// <summary>
    /// Renders the SAME-LINE block comment that trails <paramref name="leadingTrivia"/>
    /// as <c>/* … */ </c> (a trailing space, no line break) so the owning node follows it
    /// on the same line. Returns <see cref="DocEmpty"/> when there is no such comment.
    /// </summary>
    private static Doc BuildInlineLeadingBlockComment(
        SyntaxTriviaList leadingTrivia)
    {
        foreach (var trivia in InlineTailTrivia(leadingTrivia))
        {
            if (trivia.IsKind(SyntaxKind.MultiLineCommentTrivia))
            {
                return new DocConcat(
                    [
                        new DocText(
                            trivia
                                .ToFullString()
                                .Trim()),
                        new DocText(
                            " "),
                    ]);
            }
        }

        return DocEmpty.Instance;
    }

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
        => BuildFromTriviaList(
            SkipSameLineTrailingComment(
                precedingCloseBracket.TrailingTrivia));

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
        List<SyntaxTrivia> triviaList
            = new();

        triviaList
            .AddRange(
                token
                    .GetPreviousToken()
                    .TrailingTrivia);

        triviaList
            .AddRange(
                token.LeadingTrivia);

        return BuildFromTriviaList(
            triviaList);
    }

    /// <summary>
    /// Renders the inline block-comment LABEL that leads the first argument of a call but
    /// is parked on the open-paren's TRAILING trivia — Roslyn attaches a same-line
    /// <c>/* x: */</c> before the first argument to the <c>(</c> token, not the argument.
    /// Emitted as <c>/* x: */ </c> (trailing space, no line break) so the first argument
    /// follows it on the same line in the chopped layout. Returns <see cref="DocEmpty"/>
    /// when the token has no same-line trailing block comment.
    /// </summary>
    public static Doc BuildInlineLabelFromTrailing(
        SyntaxToken token)
    {
        foreach (var trivia in SameLineLeadingTrivia(token.TrailingTrivia))
        {
            if (trivia.IsKind(SyntaxKind.MultiLineCommentTrivia))
            {
                return new DocConcat(
                    [
                        new DocText(
                            trivia
                                .ToFullString()
                                .Trim()),
                        new DocText(
                            " "),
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
                token.LeadingTrivia);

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
                precedingToken.TrailingTrivia);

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

    private static Doc BuildFromTriviaList(
        IEnumerable<SyntaxTrivia> triviaList)
    {
        List<Doc> items
            = new();

        foreach (var trivia in triviaList)
        {
            if (CommentTrivia.IsAny(trivia))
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
        //     block comments: DocColumnZeroLine + DocText — column-0 newline,
        //                     then literal text with absolute column baked in
        //     ///  comments:  DocLine + DocText(trimmed) — reflow at current indent
        //   trailing:         DocLine(Hard) — transition back to caller's indent for next content
        var isBlockComment
            = CommentTrivia
                .IsBlock(
                    trivia);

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
                && lineIndex
                    == lines.Length - 1)
            {
                continue;
            }

            if (lineIndex == 0)
            {
                items
                    .Add(
                        new DocText(
                            line.TrimStart()));

                continue;
            }

            if (isBlockComment)
            {
                items
                    .Add(
                        new DocConcat(
                            [
                                DocColumnZeroLine.Instance,
                                new DocText(
                                    line),
                            ]));

                continue;
            }

            items
                .Add(
                    new DocLine(
                        LineMode.Hard));

            items
                .Add(
                    new DocText(
                        line.TrimStart()));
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
        // per spec § 4.14, regardless of the surrounding indent. DocColumnZeroLine emits
        // the directive's leading line flush at column 0; the trailing hard line then
        // returns to the current indent for whatever follows.
        var directiveText
            = trivia
                .ToFullString()
                .TrimEnd();

        items
            .Add(
                DocColumnZeroLine.Instance);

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
        // indent: the literal leading whitespace is baked into the trivia text.
        //
        // The text goes out as ONE DocText after a column-zero line, its line breaks bare
        // `\n`: the renderer writes a bare `\n` as it is and its final text passes leave it
        // alone. Until 2026-12-12 each line was its own DocText after its own column-zero
        // line, and the text passes collapsed a run of blank lines in it, dropped a blank
        // line next to the directives and stripped trailing spaces, silently: disabled code
        // may hold a string literal, whose value then changed in the build where the branch
        // is active. The line break that ends the text is the next directive's to write.
        var lines
            = trivia
                .ToFullString()
                .Split(
                    '\n');

        var lineCount
            = lines[^1].Length == 0
                ? lines.Length - 1
                : lines
                    .Length;

        if (lineCount > 0)
        {
            items
                .Add(
                    DocColumnZeroLine.Instance);

            items
                .Add(
                    new DocText(
                        string
                            .Join(
                                '\n',
                                lines
                                    .Take(
                                        lineCount)
                                    .Select(
                                        static line => line.TrimEnd('\r')))));
        }

        items
            .Add(
                new DocLine(
                    LineMode.Hard));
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
        // Every comment before the line ends, not only the first (`a /* x */ /* y */ + b`).
        List<Doc> docList
            = new();

        foreach (var trivia in token
                .TrailingTrivia)
        {
            if (trivia.IsKind(SyntaxKind.EndOfLineTrivia))
            {
                break;
            }

            if (CommentTrivia.IsAny(trivia))
            {
                AddSpaceThenComment(
                    docList,
                    trivia);
            }
        }

        return docList.Count == 0
            ? DocEmpty.Instance
            : new DocConcat(
                docList);
    }

    /// <summary>
    /// Builds Doc for any same-line trailing comments on <paramref name="node"/>'s
    /// last token: <c>var x = 1; // trailing</c>. Emits a leading space + the comment
    /// text, with no line break (callers are responsible for the surrounding newline).
    /// Returns <see cref="DocEmpty"/> if no trailing comment.
    /// </summary>
    public static Doc BuildTrailing(
        SyntaxNode node)
        => BuildTrailingFromTriviaList(node.GetTrailingTrivia());

    /// <summary>
    /// Builds Doc for any same-line trailing comments parked in
    /// <paramref name="token"/>'s trailing trivia: <c>Member, // note</c> where the
    /// comment sits on the list-separator comma. Emits a leading space + the comment
    /// text, with no line break. Returns <see cref="DocEmpty"/> if no trailing comment.
    /// </summary>
    public static Doc BuildTrailing(
        SyntaxToken token)
        => BuildTrailingFromTriviaList(token.TrailingTrivia);

    // Every comment of the list, a space before each: a token's trailing trivia is one line,
    // so each is a same-line comment. Only the first was built, so `A = 1, /* x */ // y` (the
    // shape one pass of the formatter makes) lost its second on the next pass, and the
    // round-trip check refused the file (audit RF3, 2026-12-13). Each comment is its own
    // DocText: the renderer knows a `//` comment by its text's start and leaves its width
    // out of the line's measure.
    private static Doc BuildTrailingFromTriviaList(
        SyntaxTriviaList triviaList)
    {
        List<Doc> docList
            = new();

        foreach (var trivia in triviaList)
        {
            if (CommentTrivia.IsAny(trivia))
            {
                AddSpaceThenComment(
                    docList,
                    trivia);
            }
        }

        return docList.Count == 0
            ? DocEmpty.Instance
            : new DocConcat(
                docList);
    }

    // The same two texts added to a list being built.
    private static void AddSpaceThenComment(
        List<Doc> docList,
        SyntaxTrivia trivia)
    {
        docList
            .Add(
                new DocText(
                    " "));

        docList
            .Add(
                new DocText(
                    CommentText(
                        trivia)));
    }

    /// <summary>
    /// Builds Doc for a same-line trailing comment on <paramref name="token"/> the way
    /// <see cref="BuildTrailing(SyntaxToken)"/> does, EXCEPT a same-line inline block
    /// comment (<c>first, /* y: */ second</c>) — the next argument's label, relocated onto
    /// that argument by the caller — is skipped so it is not emitted twice. A genuine
    /// <c>// note</c> trailing the comma still renders. Returns <see cref="DocEmpty"/> when
    /// nothing remains.
    /// </summary>
    public static Doc BuildTrailingExcludingInlineBlock(
        SyntaxToken token)
    {
        var seenEndOfLine
            = false;

        foreach (var trivia in token
                .TrailingTrivia)
        {
            if (trivia.IsKind(SyntaxKind.EndOfLineTrivia))
            {
                seenEndOfLine
                    = true;

                continue;
            }

            // The same-line inline block comment is a relocated label — skip it. A block
            // comment AFTER a newline is a genuine own-line comment and still renders.
            if (trivia
                    .IsKind(
                        SyntaxKind.MultiLineCommentTrivia)
                && !seenEndOfLine)
            {
                continue;
            }

            if (CommentTrivia.IsAny(trivia))
            {
                return SpaceThenComment(
                    trivia);
            }
        }

        return DocEmpty.Instance;
    }

    // A same-line comment after what precedes it: the space, then the comment as its own
    // DocText, since the renderer knows a `//` comment by its text's start and leaves its
    // width out of the line's measure (one " //…" text would be measured).
    private static DocConcat SpaceThenComment(
        SyntaxTrivia trivia)
        => new(
            [
                new DocText(
                    " "),
                new DocText(
                    CommentText(
                        trivia))
            ]);

    /// <summary>
    /// True when <paramref name="token"/>'s same-line trailing trivia holds a line comment
    /// (<c>// note</c>). It runs to the end of the line, so nothing may follow it there:
    /// a caller that would put more on that line (an inline <c>{ }</c>) breaks instead.
    /// </summary>
    public static bool EndsWithLineComment(
        SyntaxToken token)
        => token
            .TrailingTrivia
            .Any(
                static trivia =>
                    trivia
                        .IsKind(
                            SyntaxKind.SingleLineCommentTrivia));

    /// <summary>
    /// True when <paramref name="node"/>'s leading trivia ends with a block comment that
    /// sits on the SAME source line as the node's first token — an inline label such as
    /// <c>/* checkOnly: */ false</c>. Distinguished from an own-line comment by the
    /// absence of an end-of-line trivia between the comment and the token.
    /// </summary>
    public static bool HasInlineLeadingBlockComment(
        SyntaxNode node)
        => HasInlineLeadingBlockComment(node.GetLeadingTrivia());

    private static bool HasInlineLeadingBlockComment(
        SyntaxTriviaList leadingTrivia)
        => InlineTailTrivia(
            leadingTrivia)
            .Any(
                static trivia =>
                    trivia
                        .IsKind(
                            SyntaxKind.MultiLineCommentTrivia));

    /// <summary>
    /// The trivia AFTER the last end-of-line — the run that shares the node's token line.
    /// When there is no end-of-line the whole list is the inline tail.
    /// </summary>
    private static IEnumerable<SyntaxTrivia> InlineTailTrivia(
        SyntaxTriviaList leadingTrivia)
    {
        var lastEndOfLineIndex
            = LastEndOfLineIndex(
                leadingTrivia);

        for (
            var index
                = lastEndOfLineIndex + 1;
            index < leadingTrivia.Count;
            index++)
        {
            yield return leadingTrivia[index];
        }
    }

    private static int LastEndOfLineIndex(
        SyntaxTriviaList leadingTrivia)
    {
        var lastEndOfLineIndex
            = -1;

        for (
            var index = 0;
            index < leadingTrivia.Count;
            index++)
        {
            if (leadingTrivia[index].IsKind(SyntaxKind.EndOfLineTrivia))
            {
                lastEndOfLineIndex
                    = index;
            }
        }

        return lastEndOfLineIndex;
    }

    /// <summary>
    /// True when <paramref name="token"/>'s trailing trivia holds a block comment on the
    /// SAME source line as the token — the open-paren's <c>( /* x: */ firstArg</c> label,
    /// which Roslyn parks on the <c>(</c> rather than the first argument. Distinguished
    /// from an own-line trailing comment by the absence of an end-of-line before it.
    /// </summary>
    public static bool HasInlineTrailingBlockComment(
        SyntaxToken token)
        => SameLineLeadingTrivia(
            token.TrailingTrivia)
            .Any(
                static trivia =>
                    trivia
                        .IsKind(
                            SyntaxKind.MultiLineCommentTrivia));

    /// <summary>
    /// True when <paramref name="token"/>'s leading trivia holds anything
    /// <see cref="BuildLeading(SyntaxToken)"/> would place: a comment, a directive, or
    /// disabled text. The test a caller makes before building, without building.
    /// </summary>
    public static bool HasLeadingCommentOrDirective(
        SyntaxToken token)
        => token
            .LeadingTrivia
            .Any(
                PlacesLeading);

    /// <summary>
    /// As <see cref="HasLeadingCommentOrDirective(SyntaxToken)"/>, for the first token of
    /// <paramref name="node"/>.
    /// </summary>
    public static bool HasLeadingCommentOrDirective(
        SyntaxNode node)
        => node
            .GetLeadingTrivia()
            .Any(
                PlacesLeading);

    private static bool PlacesLeading(
        SyntaxTrivia trivia)
        => CommentTrivia
            .IsAny(
                trivia)
            || IsDirective(
                trivia)
            || trivia
                .IsKind(
                    SyntaxKind.DisabledTextTrivia);

    private static bool IsDirective(
        SyntaxTrivia trivia)
        => trivia
            .IsDirective;

    /// <summary>
    /// True when no comment, directive or disabled text sits inside
    /// <paramref name="pattern"/> (its first token's leading trivia and last token's
    /// trailing trivia belong to what holds it). A width-aware form built from the node's
    /// own tokens (a chopped positional pattern, a lambda's body below its arrow) places
    /// nothing else, so a node holding more keeps its one-line form.
    /// </summary>
    internal static bool HasNothingButWhitespaceInside(
        SyntaxNode pattern)
        => HasNothingButWhitespaceInside(except: null, node: pattern);

    /// <summary>
    /// As <see cref="HasNothingButWhitespaceInside(SyntaxNode)"/>, what sits inside
    /// <paramref name="except"/> aside: a node within <paramref name="node"/> whose layout
    /// places its own comments and directives (a lambda's parameter list). Its first token's
    /// leading trivia and last token's trailing trivia lie outside it, and count.
    /// </summary>
    internal static bool HasNothingButWhitespaceInside(
        SyntaxNode? except,
        SyntaxNode node)
    {
        var first
            = node
                .GetFirstToken();

        var last
            = node
                .GetLastToken();

        foreach (var token in node
                .DescendantTokens())
        {
            var inside
                = except is not null
                    && except
                        .Span
                        .Contains(
                            token.Span);

            if (token != first
                && !(inside
                    && token != except!.GetFirstToken())
                && !OnlyWhitespace(token.LeadingTrivia))
            {
                return false;
            }

            if (token != last
                && !(inside
                    && token != except!.GetLastToken())
                && !OnlyWhitespace(token.TrailingTrivia))
            {
                return false;
            }
        }

        return true;
    }

    private static bool OnlyWhitespace(
        SyntaxTriviaList triviaList)
        => triviaList
            .All(
                trivia =>
                    trivia
                        .IsKind(
                            SyntaxKind.WhitespaceTrivia)
                    || trivia
                        .IsKind(
                            SyntaxKind.EndOfLineTrivia));

    /// <summary>
    /// True when <paramref name="token"/>'s trailing trivia holds ANY comment — line or
    /// block — on the SAME source line as the token: exactly the comments
    /// <see cref="BuildSameLineTrailing"/> would splice.
    /// </summary>
    public static bool HasSameLineTrailingComment(
        SyntaxToken token)
        => SameLineLeadingTrivia(
            token.TrailingTrivia)
            .Any(
                CommentTrivia.IsAny);

    /// <summary>
    /// True when <paramref name="token"/>'s trailing trivia holds a <c>//</c> line
    /// comment on the SAME source line as the token (<c>a + b // c</c>). Unlike a
    /// block comment, a line comment terminates its line — a caller that would emit
    /// same-line text after it must force a line break first.
    /// </summary>
    public static bool HasSameLineTrailingLineComment(
        SyntaxToken token)
        => SameLineLeadingTrivia(
            token.TrailingTrivia)
            .Any(
                static trivia =>
                    trivia
                        .IsKind(
                            SyntaxKind.SingleLineCommentTrivia));

    /// <summary>
    /// True when <paramref name="token"/>'s trailing trivia holds a comment: what
    /// <see cref="BuildTrailing(SyntaxToken)"/> would place.
    /// </summary>
    public static bool HasTrailingComment(
        SyntaxToken token)
        => token
            .TrailingTrivia
            .Any(
                CommentTrivia.IsAny);

    /// <summary>
    /// As <see cref="HasTrailingComment(SyntaxToken)"/>, for the last token of
    /// <paramref name="node"/>.
    /// </summary>
    public static bool HasTrailingComment(
        SyntaxNode node)
        => node
            .GetTrailingTrivia()
            .Any(
                CommentTrivia.IsAny);

    /// <summary>
    /// The block comments on <paramref name="token"/>'s line in its trailing trivia as text, a
    /// space after each (<c>/* why */ </c>), for a layout that renders the token and what follows
    /// as one text (a chain segment's <c>.Name</c>); empty when there is none. A <c>//</c> comment
    /// cannot sit inside such text: a caller checks <see cref="HasSameLineTrailingLineComment"/>
    /// first and builds the tokens as docs instead.
    /// </summary>
    public static string InlineBlockCommentsAfter(
        SyntaxToken token)
        => string
            .Concat(
                SameLineLeadingTrivia(
                    token.TrailingTrivia)
                    .Where(
                        CommentTrivia.IsBlock)
                    .Select(
                        static trivia =>
                            trivia.ToFullString() + " "));

    /// <summary>
    /// <paramref name="operatorText"/> (an <c>=</c>, an assignment operator, <c>=&gt;</c>,
    /// <c>return</c>, <c>throw</c>), then the comments between <paramref name="operatorToken"/>
    /// and <paramref name="value"/>, then <paramref name="valueDoc"/>: each comment stays where
    /// it was written. One on the operator's line stays there, a block comment inline
    /// (<c>= /* why */ 42</c>); after a <c>//</c> comment, or when a comment has a line of its
    /// own above the value, the value goes below, one level deeper than the operator's line,
    /// the own-line comment on its line above it. A value that opens its own line
    /// (<paramref name="valueOpensItsOwnLine"/>: a <c>[ … ]</c> block) follows the comments as
    /// it follows the operator, an own-line comment on its line before it. Without such
    /// comments: <c>operatorText valueDoc</c>. These comments belong to neither the operator's
    /// layout nor the value's, and one dropped there failed the round-trip check, which left
    /// the whole file unformatted.
    /// </summary>
    public static Doc OperatorThen(
        string operatorText,
        SyntaxToken operatorToken,
        SyntaxNode value,
        Doc valueDoc,
        bool valueOpensItsOwnLine = false)
    {
        List<Doc> parts =
        [
            new DocText(
                operatorText),
        ];

        var breaksAfter
            = false;

        foreach (var trivia in operatorToken
                .TrailingTrivia)
        {
            if (!CommentTrivia
                .IsAny(
                    trivia))
            {
                continue;
            }

            parts
                .Add(
                    new DocText(
                        " " + CommentText(trivia)));

            breaksAfter
                = CommentTrivia
                    .EndsTheLine(
                        trivia);
        }

        var ownLine
            = value
                .GetLeadingTrivia()
                .Any(
                    CommentTrivia.IsAny)
                ? BuildLeading(
                    value)
                : DocEmpty.Instance;

        if (!breaksAfter
            && ownLine is DocEmpty)
        {
            parts
                .Add(
                    new DocText(
                        " "));

            parts
                .Add(
                    valueDoc);

            return new DocConcat(
                parts);
        }

        if (valueOpensItsOwnLine)
        {
            parts
                .Add(
                    BuildLeadingAsPreceding(
                        value.GetFirstToken()));

            parts
                .Add(
                    valueDoc);

            return new DocConcat(
                parts);
        }

        parts
            .Add(
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            new DocLine(
                                LineMode.Hard),
                            ownLine,
                            valueDoc,
                        ])));

        return new DocConcat(
            parts);
    }

    /// <summary>
    /// The same-line comments after <paramref name="expression"/>'s last token when the
    /// expression owns them (<see cref="OwnsTrailingComment"/>), for the end of its layout: a
    /// space before each, and after a <c>//</c> comment a line break one level in, so what
    /// follows on the line (a <c>;</c>, a <c>)</c>, a <c>:</c>) is not swallowed by it.
    /// <see cref="DocEmpty"/> when the expression owns none. The expression visitors add it
    /// to every layout they build (<see cref="ExpressionVisitor"/>); a layout made without
    /// them (flat text, a condition's chopped operands) adds it itself.
    /// </summary>
    public static Doc OwnedTrailingComment(
        ExpressionSyntax expression)
    {
        if (!OwnsTrailingComment(
            expression))
        {
            return DocEmpty.Instance;
        }

        return TrailingCommentsBeforeCloser(
            expression.GetLastToken());
    }

    /// <summary>
    /// <see cref="OwnedTrailingComment"/> for a layout that renders
    /// <paramref name="expression"/> as text, an assignment included, whose comment its right
    /// side owns.
    /// </summary>
    public static Doc OwnedTrailingCommentOfText(
        ExpressionSyntax expression)
    {
        while (expression is AssignmentExpressionSyntax assignment)
        {
            expression
                = assignment
                    .Right;
        }

        return OwnedTrailingComment(
            expression);
    }

    /// <summary>
    /// True when the same-line comment after <paramref name="expression"/>'s last token is
    /// the expression's own to print. A caller owns the trailing comment of its child's last
    /// token when it lays the child out as one of its items (an argument in parentheses, an
    /// attribute argument, an initializer or collection element, a switch arm's result, an
    /// operand of an enclosing binary, a ternary's condition or first branch): it splices the
    /// comment after its own separator. An enclosing expression that ends at the same token
    /// (a cast, a lambda, a binary or ternary whose last operand this is) owns it in its place,
    /// except an assignment, which hands it to its right side as a declaration's <c>=</c>
    /// clause does. Anywhere else (a statement, a condition, an expression body, an <c>=</c> clause,
    /// a tuple element, an indexer argument, an anonymous type's member) nobody else prints
    /// it, and the expression's layout carries it: <see cref="OwnedTrailingComment"/>.
    /// </summary>
    public static bool OwnsTrailingComment(
        ExpressionSyntax expression)
    {
        var lastToken
            = expression
                .GetLastToken();

        // An assignment hands the comment to its right side, as a declaration's `= value`
        // clause does, so it is laid out with the value, one level in from the operator.
        if (expression is AssignmentExpressionSyntax
            || !HasSameLineTrailingComment(lastToken))
        {
            return false;
        }

        SyntaxNode node
            = expression;

        while (node
                .Parent is { } parent)
        {
            if (PrintsTrailingCommentOf(child: node, parent: parent))
            {
                return false;
            }

            if (parent.GetLastToken() != lastToken)
            {
                return true;
            }

            if (parent is ExpressionSyntax
                && !(parent is AssignmentExpressionSyntax assignment
                    && assignment.Right == node))
            {
                return false;
            }

            node
                = parent;
        }

        return true;
    }

    // Whether `parent` lays `child` out as one of its items, printing the comment after the
    // child's last token after its own separator. A binary's or a ternary's last operand ends
    // where the whole expression ends, so the answer for it changes nothing: the enclosing
    // expression owns that comment either way.
    private static bool PrintsTrailingCommentOf(
        SyntaxNode child,
        SyntaxNode parent)
        => parent switch
        {
            BinaryExpressionSyntax => true,
            ArgumentSyntax argument => argument.Parent is ArgumentListSyntax,
            AttributeArgumentSyntax
                or InitializerExpressionSyntax
                or CollectionElementSyntax
                or EnumDeclarationSyntax => true,
            SwitchExpressionArmSyntax arm => child == arm.Expression,
            ConditionalExpressionSyntax => true,
            _ => false,
        };

    /// <summary>
    /// Every same-line comment after <paramref name="token"/>, a space before each, with no
    /// line break: for a list that puts the next item on a new line anyway.
    /// </summary>
    public static Doc SameLineTrailingComments(
        SyntaxToken token)
    {
        List<Doc> docList
            = new();

        foreach (var trivia in SameLineLeadingTrivia(token.TrailingTrivia))
        {
            if (CommentTrivia.IsAny(trivia))
            {
                docList
                    .Add(
                        new DocText(
                            $" {CommentText(trivia)}"));
            }
        }

        return docList.Count == 0
            ? DocEmpty.Instance
            : new DocConcat(
                docList);
    }

    /// <summary>
    /// <paramref name="tokenText"/> (an opener: <c>(</c>, <c>{</c>, <c>[</c>; a prefix operator;
    /// a <c>.</c>; <c>? </c>, <c>: </c>, <c>await </c>), then the comments on the token's line in its
    /// trailing trivia, then <paramref name="rest"/>: a block comment stays where it was written
    /// (<c>(/* why */ value)</c>, <c>-/* why */ value</c>, <c>(int)/* why */ value</c>); after a
    /// <c>//</c> comment the rest goes below, one level deeper, so the comment does not swallow
    /// it. When <paramref name="restOpensItsOwnLine"/> (the rest begins with a hard line: a chopped
    /// list after its <c>{</c>, <c>(</c> or <c>[</c>) the comments hang on the opener's line, a space
    /// before each, and the rest follows as it would without them. Without comments:
    /// <c>tokenText rest</c>, the layout the caller had. A visitor that emits a token as text
    /// drops the token's trailing trivia; a comment dropped there failed the round-trip check
    /// and left the whole file unformatted (#384).
    /// </summary>
    public static Doc TokenThen(
        string tokenText,
        SyntaxToken token,
        Doc rest,
        bool restOpensItsOwnLine = false)
    {
        List<SyntaxTrivia> comments
            = [];

        foreach (var trivia in SameLineLeadingTrivia(token.TrailingTrivia))
        {
            if (CommentTrivia.IsAny(trivia))
            {
                comments
                    .Add(
                        trivia);
            }
        }

        if (comments.Count == 0)
        {
            return new DocConcat(
                [
                    new DocText(
                        tokenText),
                    rest
                ]);
        }

        List<Doc> parts =
        [
            new DocText(
                tokenText)
        ];

        for (
            var index = 0;
            index < comments.Count;
            index++)
        {
            if (restOpensItsOwnLine
                || index > 0)
            {
                parts
                    .Add(
                        new DocText(
                            " "));
            }

            parts
                .Add(
                    new DocText(
                        CommentText(
                            comments[index])));
        }

        if (restOpensItsOwnLine)
        {
            // The rest's own line break ends the comment's line, a `//` comment's included.
            parts
                .Add(
                    rest);

            return new DocConcat(
                parts);
        }

        var endsTheLine
            = CommentTrivia
                .EndsTheLine(
                    comments[^1]);

        if (endsTheLine)
        {
            parts
                .Add(
                    new DocIndent(
                        1,
                        new DocConcat(
                            [
                                new DocLine(
                                    LineMode.Hard),
                                rest
                            ])));

            return new DocConcat(
                parts);
        }

        parts
            .Add(
                new DocText(
                    " "));

        parts
            .Add(
                rest);

        return new DocConcat(
            parts);
    }

    /// <summary>
    /// The trivia BEFORE the first end-of-line — the run that shares the token's own line.
    /// Used to read an inline trailing block comment off the <c>(</c> token (the first
    /// argument's label). A comment after the first end-of-line is on a later line and is
    /// excluded.
    /// </summary>
    private static IEnumerable<SyntaxTrivia> SameLineLeadingTrivia(
        SyntaxTriviaList trailingTrivia)
    {
        foreach (var trivia in trailingTrivia)
        {
            if (trivia.IsKind(SyntaxKind.EndOfLineTrivia))
            {
                yield break;
            }

            yield return trivia;
        }
    }

    /// <summary>
    /// A comment's text without the line break that ends a <c>//</c> comment's trivia.
    /// </summary>
    private static string CommentText(
        SyntaxTrivia trivia)
        => trivia
            .ToFullString()
            .TrimEnd(
                '\r',
                '\n');

    /// <summary>
    /// Every same-line comment after <paramref name="token"/>, and after a <c>//</c> comment
    /// a line break one level in, so the text that follows on the line (a <c>;</c>, a
    /// <c>)</c>, a <c>:</c>) is not swallowed by the comment. <see cref="DocEmpty"/> when
    /// there is none.
    /// </summary>
    public static Doc TrailingCommentsBeforeCloser(
        SyntaxToken token)
        => SameLineTrailingComments(
            token) is DocConcat comments
            ? new DocConcat(
                [
                    comments,
                    HasSameLineTrailingLineComment(
                        token)
                        ? new DocIndent(
                            1,
                            new DocLine(
                                LineMode.Hard))
                        : DocEmpty.Instance,
                ])
            : DocEmpty.Instance;
}
