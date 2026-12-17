using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for the comments, directives and disabled text in a node's trivia,
/// keeping each where it was written: a comment on its own line stays above its node,
/// a same-line comment stays at the end of its line.
/// </summary>
/// <remarks>
/// Roslyn attaches a comment as trivia on a neighbouring token, usually the leading trivia
/// of the next token; a same-line comment sits in the previous token's trailing trivia.
/// Whitespace and line-break trivia are ignored, since the renderer owns layout.
/// </remarks>
internal static class CommentVisitor
{
    /// <summary>
    /// Builds the leading comments of an argument: those on their own lines above it, then
    /// an inline block label (<c>/* label: */ value</c>) on the argument's line.
    /// </summary>
    public static Doc BuildArgumentLeading(
        SyntaxNode node)
    {
        var syntaxTriviaList
            = node.GetLeadingTrivia();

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

    private static Doc BuildInlineLeadingBlockComment(
        SyntaxTriviaList leadingTrivia)
    {
        foreach (var trivia in InlineTailTrivia(
            leadingTrivia))
        {
            if (trivia
                .IsKind(
                    SyntaxKind.MultiLineCommentTrivia))
            {
                return new DocConcat(
                    [
                        new DocText(
                            trivia
                                .ToFullString()
                                .Trim()),
                        DocText.Space,
                    ]);
            }
        }

        return DocEmpty.Instance;
    }

    /// <summary>
    /// Builds the own-line comments between an attribute list's <c>]</c> and the declaration
    /// it decorates, which Roslyn parks in the <c>]</c> token's trailing trivia; the caller
    /// has already emitted the line break above them.
    /// </summary>
    public static Doc BuildBetween(
        SyntaxToken precedingCloseBracket)
        => BuildFromTriviaList(
            SkipSameLineTrailingComment(
                precedingCloseBracket.TrailingTrivia));

    // The same-line comment before the first line break is BuildSameLineTrailing's, and
    // would otherwise be emitted twice.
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

            if (trivia
                .IsKind(
                    SyntaxKind.EndOfLineTrivia))
            {
                seenEndOfLine
                    = true;
            }
        }
    }

    /// <summary>
    /// Builds the comments in the gap before <paramref name="token"/>, on either side of the
    /// line break: the previous token's trailing trivia and the token's own leading trivia.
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
    /// Renders an argument's inline block label that Roslyn parks on the preceding token's
    /// trailing trivia (<c>( /* x: */ first</c>), with a space after it and no line break.
    /// </summary>
    public static Doc BuildInlineLabelFromTrailing(
        SyntaxToken token)
    {
        foreach (var trivia in SameLineLeadingTrivia(
            token.TrailingTrivia))
        {
            if (trivia
                .IsKind(
                    SyntaxKind.MultiLineCommentTrivia))
            {
                return new DocConcat(
                    [
                        new DocText(
                            trivia
                                .ToFullString()
                                .Trim()),
                        DocText.Space,
                    ]);
            }
        }

        return DocEmpty.Instance;
    }

    /// <summary>
    /// The block comments a list item's trailing trivia holds before any <c>//</c> comment
    /// (<c>first /* x */, second</c>): they describe the item, so they stay between it and
    /// its comma. Written after the comma they would read as the next item's label.
    /// </summary>
    public static Doc BuildItemBlockComments(
        SyntaxNode item)
    {
        List<Doc> docList
            = new();

        foreach (var trivia in item.GetTrailingTrivia())
        {
            if (trivia
                .IsKind(
                    SyntaxKind.SingleLineCommentTrivia))
            {
                break;
            }

            if (CommentTrivia.IsAny(
                trivia))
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
    /// The comments of a list item's trailing trivia from its first <c>//</c> comment on:
    /// the part <see cref="BuildItemBlockComments"/> leaves for after the comma, where a
    /// comment that runs to the end of the line can go.
    /// </summary>
    public static Doc BuildItemLineComments(
        SyntaxNode item)
    {
        List<Doc> docList
            = new();

        var seenLineComment
            = false;

        foreach (var trivia in item.GetTrailingTrivia())
        {
            seenLineComment
                |= trivia
                    .IsKind(
                        SyntaxKind.SingleLineCommentTrivia);

            if (seenLineComment
                && CommentTrivia.IsAny(
                    trivia))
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
    /// Builds the comments, directives and disabled text in <paramref name="node"/>'s
    /// leading trivia, each followed by a hard line.
    /// </summary>
    public static Doc BuildLeading(
        SyntaxNode node)
        => BuildFromTriviaList(
            node.GetLeadingTrivia());

    /// <summary>
    /// As <see cref="BuildLeading(SyntaxNode)"/>, for a token's leading trivia.
    /// </summary>
    public static Doc BuildLeading(
        SyntaxToken token)
        => BuildFromTriviaList(
            token.LeadingTrivia);

    /// <summary>
    /// As <see cref="BuildLeading(SyntaxToken)"/>, with the line break before the comments
    /// instead of after them, for a caller that supplies the line the token sits on (an
    /// <c>else</c> keyword).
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
                DocLine.Hard,
                TrimTrailingHardLine(
                    doc),
            ]);
    }

    /// <summary>
    /// Builds the comments in <paramref name="precedingToken"/>'s trailing trivia with the
    /// line break before them instead of after, for a caller that supplies the line the next
    /// construct sits on.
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

        // The next construct emits its own leading line, so the trailing one would double.
        return new DocConcat(
            [
                DocLine.Hard,
                TrimTrailingHardLine(
                    doc),
            ]);
    }

    private static Doc BuildFromTriviaList(
        IEnumerable<SyntaxTrivia> triviaList)
    {
        List<Doc> items
            = new();

        foreach (var trivia in triviaList)
        {
            if (CommentTrivia.IsAny(
                trivia))
            {
                AppendCommentLines(
                    items,
                    trivia);
            }
            else if (IsDirective(
                trivia))
            {
                AppendDirective(
                    items,
                    trivia);
            }
            else if (trivia
                .IsKind(
                    SyntaxKind.DisabledTextTrivia))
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
        // Roslyn groups consecutive `///` lines into one trivia with the source indent baked
        // into the continuation lines, so those are re-indented at the current level; a
        // block comment's inner lines keep their absolute columns, since their alignment
        // is the author's.
        var isBlockComment
            = CommentTrivia.IsBlock(
                trivia);

        var commentText
            = trivia.ToFullString();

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
                    DocLine.Hard);

            items
                .Add(
                    new DocText(
                        line.TrimStart()));
        }

        items
            .Add(
                DocLine.Hard);
    }

    private static void AppendDirective(
        List<Doc> items,
        SyntaxTrivia trivia)
    {
        // A directive line goes at column 0 whatever the indent (spec § 14).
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
                DocLine.Hard);
    }

    private static void AppendDisabledText(
        List<Doc> items,
        SyntaxTrivia trivia)
    {
        // Roslyn moves an inactive branch's code out of the tree into DisabledTextTrivia; it
        // goes out byte for byte as one DocText with bare `\n` breaks, which the renderer's
        // text passes leave alone. Emitted line by line, those passes would collapse blank
        // lines and strip trailing spaces inside it, changing a string literal's value in the
        // build where the branch is active. The next directive writes the final line break.
        var lines
            = trivia
                .ToFullString()
                .Split(
                    '\n');

        var lineCount
            = lines[^1].Length == 0
            ? lines.Length - 1
            : lines.Length;

        if (lineCount > 0)
        {
            items
                .Add(
                    DocColumnZeroLine.Instance);

            items
                .Add(
                    new DocText(
                        string.Join(
                            '\n',
                            lines
                                .Take(
                                    lineCount)
                                .Select(
                                    static line => line
                                        .TrimEnd(
                                            '\r')))));
        }

        items
            .Add(
                DocLine.Hard);
    }

    private static Doc TrimTrailingHardLine(
        Doc comments)
    {
        if (comments is not DocConcat concat
            || concat
                .Items
                .Count
                == 0)
        {
            return comments;
        }

        if (concat.Items[^1] is not DocLine
        {
            Mode: LineMode.Hard,
        })
        {
            return comments;
        }

        return new DocConcat(
            concat
                .Items
                .Take(
                    concat
                        .Items
                        .Count
                        - 1)
                .ToList());
    }

    /// <summary>
    /// Builds the comments on <paramref name="token"/>'s own line in its trailing trivia, a
    /// space before each and no line break; a comment after the line break is left to
    /// <see cref="BuildBetween"/>.
    /// </summary>
    public static Doc BuildSameLineTrailing(
        SyntaxToken token)
    {
        List<Doc> docList
            = new();

        foreach (var trivia in token.TrailingTrivia)
        {
            if (trivia
                .IsKind(
                    SyntaxKind.EndOfLineTrivia))
            {
                break;
            }

            if (CommentTrivia.IsAny(
                trivia))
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
    /// Builds the comments in the trailing trivia of <paramref name="node"/>'s last token, a
    /// space before each and no line break.
    /// </summary>
    public static Doc BuildTrailing(
        SyntaxNode node)
        => BuildTrailingFromTriviaList(
            node.GetTrailingTrivia());

    /// <summary>
    /// As <see cref="BuildTrailing(SyntaxNode)"/>, for a token's trailing trivia (a list
    /// separator's <c>, // note</c>).
    /// </summary>
    public static Doc BuildTrailing(
        SyntaxToken token)
        => BuildTrailingFromTriviaList(
            token.TrailingTrivia);

    // Every comment, not only the first: `A = 1, /* x */ // y` is a shape one pass of the
    // formatter makes, and the next pass must keep it.
    private static Doc BuildTrailingFromTriviaList(
        SyntaxTriviaList triviaList)
    {
        List<Doc> docList
            = new();

        foreach (var trivia in triviaList)
        {
            if (CommentTrivia.IsAny(
                trivia))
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

    private static void AddSpaceThenComment(
        List<Doc> docList,
        SyntaxTrivia trivia)
    {
        docList
            .Add(
                DocText.Space);

        docList
            .Add(
                new DocText(
                    CommentText(
                        trivia)));
    }

    /// <summary>
    /// As <see cref="BuildTrailing(SyntaxToken)"/>, leaving out a same-line block comment
    /// (<c>first, /* y: */ second</c>): that is the next argument's label, emitted with the
    /// argument.
    /// </summary>
    public static Doc BuildTrailingExcludingInlineBlock(
        SyntaxToken token)
    {
        var seenEndOfLine
            = false;

        foreach (var trivia in token.TrailingTrivia)
        {
            if (trivia
                .IsKind(
                    SyntaxKind.EndOfLineTrivia))
            {
                seenEndOfLine
                    = true;

                continue;
            }

            if (trivia
                .IsKind(
                    SyntaxKind.MultiLineCommentTrivia)
                && !seenEndOfLine)
            {
                continue;
            }

            if (CommentTrivia.IsAny(
                trivia))
            {
                return SpaceThenComment(
                    trivia);
            }
        }

        return DocEmpty.Instance;
    }

    // The comment is its own DocText: the renderer knows a `//` comment by its text's start
    // and leaves its width out of the line's measure, which one " //…" text would defeat.
    private static DocConcat SpaceThenComment(
        SyntaxTrivia trivia)
        => new(
            [
                DocText.Space,
                new DocText(
                    CommentText(
                        trivia)),
            ]);

    /// <summary>
    /// True when a <c>//</c> comment ends <paramref name="token"/>'s line, so that nothing
    /// may follow on it.
    /// </summary>
    public static bool EndsWithLineComment(
        SyntaxToken token)
        => token
            .TrailingTrivia
            .Any(
                static trivia => trivia
                    .IsKind(
                        SyntaxKind.SingleLineCommentTrivia));

    /// <summary>
    /// True when a block comment sits on the same line as <paramref name="node"/>'s first
    /// token, in its leading trivia (<c>/* checkOnly: */ false</c>).
    /// </summary>
    public static bool HasInlineLeadingBlockComment(
        SyntaxNode node)
        => HasInlineLeadingBlockComment(
            node.GetLeadingTrivia());

    private static bool HasInlineLeadingBlockComment(
        SyntaxTriviaList leadingTrivia)
        => InlineTailTrivia(
            leadingTrivia)
            .Any(
                static trivia => trivia
                    .IsKind(
                        SyntaxKind.MultiLineCommentTrivia));

    private static IEnumerable<SyntaxTrivia> InlineTailTrivia(
        SyntaxTriviaList leadingTrivia)
    {
        var lastEndOfLineIndex
            = LastEndOfLineIndex(
                leadingTrivia);

        for (
            var index = lastEndOfLineIndex + 1;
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
            if (leadingTrivia[index]
                .IsKind(
                    SyntaxKind.EndOfLineTrivia))
            {
                lastEndOfLineIndex
                    = index;
            }
        }

        return lastEndOfLineIndex;
    }

    /// <summary>
    /// True when a block comment sits on <paramref name="token"/>'s line in its trailing
    /// trivia (the <c>( /* x: */ first</c> label Roslyn parks on the paren).
    /// </summary>
    public static bool HasInlineTrailingBlockComment(
        SyntaxToken token)
        => SameLineLeadingTrivia(
            token.TrailingTrivia)
            .Any(
                static trivia => trivia
                    .IsKind(
                        SyntaxKind.MultiLineCommentTrivia));

    /// <summary>
    /// True when <see cref="BuildLeading(SyntaxToken)"/> would place anything from
    /// <paramref name="token"/>'s leading trivia.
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
        => CommentTrivia.IsAny(
            trivia)
        || IsDirective(
            trivia)
        || trivia
            .IsKind(
                SyntaxKind.DisabledTextTrivia);

    private static bool IsDirective(
        SyntaxTrivia trivia)
        => trivia.IsDirective;

    /// <summary>
    /// True when no comment, directive or disabled text sits inside
    /// <paramref name="pattern"/>; the outer trivia of its first and last token belongs to
    /// what holds it.
    /// </summary>
    /// <remarks>
    /// A form rebuilt from a node's tokens places nothing else, so a node holding more keeps
    /// its one-line text.
    /// </remarks>
    internal static bool HasNothingButWhitespaceInside(
        SyntaxNode pattern)
        => HasNothingButWhitespaceInside(
            pattern,
            []);

    /// <summary>
    /// As <see cref="HasNothingButWhitespaceInside(SyntaxNode)"/>, ignoring what sits inside
    /// <paramref name="except"/>, a child whose layout places its own comments (a lambda's
    /// parameter list); the child's outer trivia still counts.
    /// </summary>
    internal static bool HasNothingButWhitespaceInside(
        SyntaxNode? except,
        SyntaxNode node)
        => except is null
        ? HasNothingButWhitespaceInside(
            node,
            [])
        : HasNothingButWhitespaceInside(
            node,
            [
                except,
            ]);

    /// <summary>
    /// As <see cref="HasNothingButWhitespaceInside(SyntaxNode)"/>, ignoring what sits inside
    /// each of <paramref name="placedByTheirOwnLayout"/>, children whose layouts place their
    /// own comments (a lambda's parameter list and its body); a child's outer trivia still
    /// counts.
    /// </summary>
    internal static bool HasNothingButWhitespaceInside(
        SyntaxNode node,
        ReadOnlySpan<SyntaxNode> placedByTheirOwnLayout)
    {
        var first
            = node.GetFirstToken();

        var last
            = node.GetLastToken();

        foreach (var token in node.DescendantTokens())
        {
            var owner
                = OwnerOf(
                    placedByTheirOwnLayout,
                    token);

            if (token != first
                && !(owner is not null
                    && token != owner.GetFirstToken())
                && !OnlyWhitespace(
                    token.LeadingTrivia))
            {
                return false;
            }

            if (token != last
                && !(owner is not null
                    && token != owner.GetLastToken())
                && !OnlyWhitespace(
                    token.TrailingTrivia))
            {
                return false;
            }
        }

        return true;
    }

    private static SyntaxNode? OwnerOf(
        ReadOnlySpan<SyntaxNode> candidates,
        SyntaxToken token)
    {
        foreach (var candidate in candidates)
        {
            if (candidate
                .Span
                .Contains(
                    token.Span))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// True when <see cref="BuildSameLineTrailing"/> would place a comment from
    /// <paramref name="token"/>'s trailing trivia.
    /// </summary>
    public static bool HasSameLineTrailingComment(
        SyntaxToken token)
        => SameLineLeadingTrivia(
            token.TrailingTrivia)
            .Any(
                CommentTrivia.IsAny);

    /// <summary>
    /// True when a <c>//</c> comment sits on <paramref name="token"/>'s line in its trailing
    /// trivia; unlike a block comment it ends the line, so a caller that would put more on
    /// that line must break first.
    /// </summary>
    public static bool HasSameLineTrailingLineComment(
        SyntaxToken token)
        => SameLineLeadingTrivia(
            token.TrailingTrivia)
            .Any(
                static trivia => trivia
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
    /// Gets the block comments on <paramref name="token"/>'s line as text, a space after each,
    /// for a layout that renders the token and what follows as one text. A <c>//</c> comment
    /// cannot sit inside text; a caller checks <see cref="HasSameLineTrailingLineComment"/>
    /// first.
    /// </summary>
    public static string InlineBlockCommentsAfter(
        SyntaxToken token)
        => string.Concat(
            SameLineLeadingTrivia(
                token.TrailingTrivia)
                .Where(
                    CommentTrivia.IsBlock)
                .Select(
                    static trivia => trivia.ToFullString() + " "));

    /// <summary>True when <paramref name="triviaList"/> holds only whitespace and line breaks.</summary>
    internal static bool OnlyWhitespace(
        SyntaxTriviaList triviaList)
        => triviaList
            .All(
                trivia => trivia
                    .IsKind(
                        SyntaxKind.WhitespaceTrivia)
                    || trivia
                        .IsKind(
                            SyntaxKind.EndOfLineTrivia));

    /// <summary>
    /// Renders <paramref name="operatorText"/>, the comments between the operator and its
    /// value, then <paramref name="valueDoc"/>, each comment where it was written: a block
    /// comment inline; after a <c>//</c> comment, or below a comment on its own line, the value
    /// goes one level in on the next line. A collection expression with elements opens
    /// its own line (<see cref="CollectionExpressionVisitor.OpensBelow"/>), so its doc follows
    /// the comments as it follows the operator.
    /// </summary>
    public static Doc OperatorThen(
        string operatorText,
        SyntaxToken operatorToken,
        SyntaxNode value,
        Doc valueDoc)
    {
        List<Doc> parts
            =
            [
                new DocText(
                    operatorText),
            ];

        foreach (var trivia in operatorToken.TrailingTrivia)
        {
            if (!CommentTrivia.IsAny(
                trivia))
            {
                continue;
            }

            parts
                .Add(
                    new DocText(
                        " "
                            + CommentText(
                                trivia)));
        }

        if (!ValueStartsItsOwnLine(
            operatorToken,
            value))
        {
            parts
                .Add(
                    DocText.Space);

            parts
                .Add(
                    valueDoc);

            return new DocConcat(
                parts);
        }

        var ownLine
            = value
                .GetLeadingTrivia()
                .Any(
                    CommentTrivia.IsAny)
            ? BuildLeading(
                value)
            : DocEmpty.Instance;

        if (value is ExpressionSyntax expression
            && CollectionExpressionVisitor.OpensBelow(
                expression))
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
                            DocLine.Hard,
                            ownLine,
                            valueDoc,
                        ])));

        return new DocConcat(
            parts);
    }

    /// <summary>
    /// Builds the same-line comments after <paramref name="expression"/>'s last token when the
    /// expression owns them (<see cref="OwnsTrailingComment"/>), a line break one level in
    /// after a <c>//</c> comment so the <c>;</c> or <c>)</c> that follows is not swallowed.
    /// <see cref="ExpressionVisitor"/> adds it to every layout it builds; a layout made as
    /// text adds it itself.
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
    /// As <see cref="OwnedTrailingComment"/>, for a layout that renders an assignment as text:
    /// the comment belongs to its right side.
    /// </summary>
    public static Doc OwnedTrailingCommentOfText(
        ExpressionSyntax expression)
    {
        while (expression is AssignmentExpressionSyntax assignment)
        {
            expression
                = assignment.Right;
        }

        return OwnedTrailingComment(
            expression);
    }

    /// <summary>
    /// True when the same-line comment after <paramref name="expression"/>'s last token is the
    /// expression's own to print. The comment has exactly one printer: a parent that lays the
    /// expression out as one of its items (an argument, a tuple element, an initializer
    /// element, a switch arm's result, a binary operand, a query clause's value) splices it
    /// after its own separator; an enclosing expression that ends at the same token owns it
    /// instead, except an assignment, which hands it to its right side as a declaration's
    /// <c>=</c> clause does; anywhere else the expression's own layout carries it.
    /// </summary>
    public static bool OwnsTrailingComment(
        ExpressionSyntax expression)
    {
        var lastToken
            = expression.GetLastToken();

        if (expression is AssignmentExpressionSyntax
            || !HasSameLineTrailingComment(
                lastToken))
        {
            return false;
        }

        SyntaxNode node
            = expression;

        while (node.Parent is { } parent)
        {
            if (PrintsTrailingCommentOf(
                child: node,
                parent: parent))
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

    // A binary's or a ternary's last operand ends where the whole expression ends, so the
    // answer for it changes nothing: the enclosing expression owns that comment either way.
    private static bool PrintsTrailingCommentOf(
        SyntaxNode child,
        SyntaxNode parent)
        => parent switch
        {
            BinaryExpressionSyntax => true,
            ArgumentSyntax argument => argument.Parent is ArgumentListSyntax or TupleExpressionSyntax,
            AttributeArgumentSyntax
                or InitializerExpressionSyntax
                or CollectionElementSyntax
                or EnumDeclarationSyntax => true,
            SwitchExpressionArmSyntax arm => child == arm.Expression,
            ConditionalExpressionSyntax => true,
            QueryClauseSyntax
                or SelectOrGroupClauseSyntax
                or OrderingSyntax => true,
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

        foreach (var trivia in SameLineLeadingTrivia(
            token.TrailingTrivia))
        {
            if (CommentTrivia.IsAny(
                trivia))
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
    /// Renders <paramref name="tokenText"/>, the comments on the token's line, then
    /// <paramref name="rest"/>: a block comment stays inline (<c>(/* why */ value)</c>); after a
    /// <c>//</c> comment the rest goes one level in on the next line so the comment does not
    /// swallow it. When <paramref name="restOpensItsOwnLine"/> the comments hang on the
    /// token's line and the rest follows as it would without them. A visitor that emits a
    /// token as text drops the token's trailing trivia, so this is how it keeps the comments.
    /// </summary>
    public static Doc TokenThen(
        string tokenText,
        SyntaxToken token,
        Doc rest,
        bool restOpensItsOwnLine = false)
    {
        List<SyntaxTrivia> comments
            = [];

        foreach (var trivia in SameLineLeadingTrivia(
            token.TrailingTrivia))
        {
            if (CommentTrivia.IsAny(
                trivia))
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
                    rest,
                ]);
        }

        List<Doc> parts
            =
            [
                new DocText(
                    tokenText),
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
                        DocText.Space);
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
            = CommentTrivia.EndsTheLine(
                comments[^1]);

        if (endsTheLine)
        {
            parts
                .Add(
                    new DocIndent(
                        1,
                        new DocConcat(
                            [
                                DocLine.Hard,
                                rest,
                            ])));

            return new DocConcat(
                parts);
        }

        parts
            .Add(
                DocText.Space);

        parts
            .Add(
                rest);

        return new DocConcat(
            parts);
    }

    private static IEnumerable<SyntaxTrivia> SameLineLeadingTrivia(
        SyntaxTriviaList trailingTrivia)
    {
        foreach (var trivia in trailingTrivia)
        {
            if (trivia
                .IsKind(
                    SyntaxKind.EndOfLineTrivia))
            {
                yield break;
            }

            yield return trivia;
        }
    }

    // A `///` comment's trivia ends with its line break; a `//` comment's does not.
    private static string CommentText(
        SyntaxTrivia trivia)
        => trivia
            .ToFullString()
            .TrimEnd(
                '\r',
                '\n');

    /// <summary>
    /// Builds every same-line comment after <paramref name="token"/>, with a line break one
    /// level in after a <c>//</c> comment so the <c>;</c>, <c>)</c> or <c>:</c> that follows is
    /// not swallowed by it.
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
                        DocLine.Hard)
                    : DocEmpty.Instance,
            ])
        : DocEmpty.Instance;

    /// <summary>
    /// True when <see cref="OperatorThen"/> puts <paramref name="value"/> on a line of its own
    /// below <paramref name="operatorToken"/>: a <c>//</c> comment after the operator ends its
    /// line, or a comment stands before the value and keeps its own line.
    /// </summary>
    public static bool ValueStartsItsOwnLine(
        SyntaxToken operatorToken,
        SyntaxNode value)
        => LastTrailingCommentEndsTheLine(
            operatorToken)
        || value
            .GetLeadingTrivia()
            .Any(
                CommentTrivia.IsAny);

    private static bool LastTrailingCommentEndsTheLine(
        SyntaxToken token)
    {
        var endsTheLine
            = false;

        foreach (var trivia in token.TrailingTrivia)
        {
            if (CommentTrivia.IsAny(
                trivia))
            {
                endsTheLine
                    = CommentTrivia.EndsTheLine(
                        trivia);
            }
        }

        return endsTheLine;
    }
}
