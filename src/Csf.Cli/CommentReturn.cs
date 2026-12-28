using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Cli;

/// <summary>
/// Puts back what a layout has no place for. Most comments are laid out by the visitor of the
/// construct they stand in; a comment (or a directive) in a gap no visitor looks at would be
/// lost, written twice, or, as a <c>//</c> comment, swallow the token after it. For those gaps
/// the file is laid out as if they held nothing, and their comments are then written between
/// the same two tokens they stood between.
/// </summary>
/// <remarks>
/// <para>
/// Where a comment goes: at the end of the line of the token before it when it stood there,
/// above the token after it when it stood on a line of its own and that token starts a line.
/// Between two tokens that share a line a block comment stays inline; after a <c>//</c>
/// comment the rest of the line goes on one level in on the next (a <c>{</c> under the line's
/// start), so that nothing is swallowed. A
/// directive keeps a line of its own from column 0, and disabled text its bytes (spec § 14).
/// </para>
/// <para>
/// Called only for a file whose output has failed <see cref="RoundTripCheck"/> or may hold an
/// indented directive, and its result goes through that same check: what is not put back whole is still refused.
/// </para>
/// </remarks>
internal static class CommentReturn
{
    // Hiding one gap can bring another to light (a swallowed token hides what follows it).
    // After this many rounds every gap that holds something is laid out as empty.
    private const int MaxRounds
        = 12;

    /// <summary>
    /// The text of <paramref name="root"/> with every comment and directive in its own gap,
    /// given <paramref name="formatted"/>, the output that failed the check. Null when the
    /// layout changes the tokens even with no comment left in the file.
    /// </summary>
    public static string? LayOut(
        string formatted,
        Func<CompilationUnitSyntax, string> layOut,
        CSharpParseOptions? parseOptions,
        CompilationUnitSyntax root)
    {
        var gaps
            = GapsOf(root);

        HashSet<int> hidden
            = [];

        for (var round = 1;
             round
                 <= MaxRounds + 1;
             round++)
        {
            var output
                = CSharpSyntaxTree.ParseText(
                    formatted,
                    parseOptions);

            var faulty
                = FaultyGaps(
                    gaps,
                    hidden,
                    output);

            if (faulty.Count == 0)
            {
                return WithThePutBack(
                    formatted,
                    gaps,
                    hidden,
                    output);
            }

            if (round == MaxRounds)
            {
                faulty
                    = Enumerable.Range(
                        0,
                        gaps.Count)
                        .Where(
                            gap => gaps[gap]
                                .Items
                                .Count
                                > 0)
                        .ToHashSet();
            }

            var before
                = hidden.Count;

            hidden.UnionWith(
                WithRelatedDirectives(
                    faulty,
                    gaps));

            if (hidden.Count == before)
            {
                return null;
            }

            formatted
                = layOut(
                    Without(
                        gaps,
                        hidden,
                        root));
        }

        return null;
    }

    // The gaps, not hidden yet, whose comments the output does not hold as the source does.
    private static HashSet<int> FaultyGaps(
        List<Gap> gaps,
        HashSet<int> hidden,
        SyntaxTree output)
    {
        var outputGaps
            = GapsOf((CompilationUnitSyntax)output.GetRoot());

        var expected
            = ItemsOf(
                gaps,
                hidden);

        for (var index = 0;
             index
                 < Math.Max(
                     gaps.Count,
                     outputGaps.Count);
             index++)
        {
            if (index >= gaps.Count
                || index >= outputGaps.Count
                || !SameToken(
                    gaps[index].Token,
                    outputGaps[index].Token))
            {
                return NearestTo(
                    index,
                    expected);
            }
        }

        if (MalformedTreeDiagnostics.AnyIn(output))
        {
            return expected
                .Select(item => item.Gap)
                .ToHashSet();
        }

        var found
            = ItemsOf(
                outputGaps,
                []);

        var differing
            = Differing(
                expected,
                found);

        differing.UnionWith(
            outputGaps
                .Select(
                    (gap,
                     index) => (gap,
                                index))
                .Where(
                    at => at
                        .gap
                        .Items
                        .Any(
                            item => IsIndentedDirective(
                                item.Trivia,
                                output)))
                .Select(at => at.index));

        // A layout may write a comment a token further on; a directive has to stay between its
        // two tokens, or a branch would hold other code.
        return differing.Count > 0
            ? differing
            : expected
                .Zip(found)
                .Where(
                    pair => pair
                        .First
                        .Gap
                        != pair
                            .Second
                            .Gap
                        && pair
                            .First
                            .Body
                            .StartsWith('#'))
                .Select(
                    pair => pair
                        .First
                        .Gap)
                .ToHashSet();
    }

    // The gap before each token, the end-of-file token's included: what stands between the
    // token before it and the token itself, which Roslyn splits over the two.
    private static List<Gap> GapsOf(
        CompilationUnitSyntax root)
    {
        List<Gap> gaps
            = [];

        SyntaxToken previous
            = default;

        foreach (var token in root.DescendantTokens())
        {
            List<Item> items
                = [];

            var startsLine
                = gaps.Count == 0;

            var trailing
                = gaps.Count == 0
                ? default
                : previous.TrailingTrivia;

            foreach (var trivia in trailing.Concat(token.LeadingTrivia))
            {
                if (trivia.IsKind(SyntaxKind.EndOfLineTrivia))
                {
                    startsLine
                        = true;
                }
                else if (RoundTripCheck.IsSignificant(trivia))
                {
                    items.Add(
                        new Item(
                            RoundTripCheck.BodyOf(trivia),
                            startsLine,
                            trivia));

                    startsLine
                        = EndsItsLine(trivia)
                        && !trivia.IsKind(SyntaxKind.SingleLineCommentTrivia);
                }
            }

            gaps.Add(
                new Gap(
                    items,
                    startsLine,
                    token));

            previous
                = token;
        }

        return gaps;
    }

    private static List<(int Gap, string Body)> ItemsOf(
        List<Gap> gaps,
        HashSet<int> hidden)
        => gaps
            .SelectMany(
                (gap,
                 index) => hidden.Contains(index)
                     ? []
                     : gap
                         .Items
                         .Select(
                             item => (index,
                                      item.Body)))
            .ToList();

    private static bool SameToken(
        SyntaxToken left,
        SyntaxToken right)
        => left.RawKind == right.RawKind
        && left.Text == right.Text;

    // The gaps of the items the two lists differ over, by their longest common subsequence: an item
    // the output lacks, and for one it has too many the nearest item with the same text.
    private static HashSet<int> Differing(
        List<(int Gap, string Body)> expected,
        List<(int Gap, string Body)> found)
    {
        var start
            = 0;

        while (start < expected.Count
            && start < found.Count
            && expected[start].Body == found[start].Body)
        {
            start++;
        }

        var end
            = 0;

        while (end
            < expected.Count - start
            && end
                < found.Count - start
            && expected[
                ^(end + 1)]
                .Body
                == found[
                    ^(end + 1)]
                    .Body)
        {
            end++;
        }

        var rows
            = expected.Count
            - start
            - end;

        var columns
            = found.Count
            - start
            - end;

        var common
            = new int[rows + 1, columns + 1];

        for (var row = rows - 1;
             row >= 0;
             row--)
        {
            for (var column = columns - 1;
                 column >= 0;
                 column--)
            {
                common[row, column]
                    = expected[
                        start + row]
                        .Body
                    == found[
                        start + column]
                        .Body
                    ? common[
                        row + 1,
                        column + 1]
                        + 1
                    : Math.Max(
                        common[
                            row + 1,
                            column],
                        common[
                            row,
                            column + 1]);
            }
        }

        HashSet<int> gaps
            = [];

        var atRow
            = 0;

        var atColumn
            = 0;

        while (atRow < rows
            || atColumn < columns)
        {
            if (atRow < rows
                && atColumn < columns
                && expected[
                    start + atRow]
                    .Body
                    == found[
                        start + atColumn]
                        .Body)
            {
                atRow++;

                atColumn++;
            }
            else if (atColumn == columns
                || atRow < rows
                    && common[
                        atRow + 1,
                        atColumn]
                        >= common[
                            atRow,
                            atColumn + 1])
            {
                gaps.Add(
                    expected[
                        start + atRow]
                        .Gap);

                atRow++;
            }
            else
            {
                gaps.Add(
                    GapOfTheCopied(
                        found[
                            start + atColumn]
                            .Body,
                        expected,
                        start + atRow));

                atColumn++;
            }
        }

        return gaps;
    }

    private static int GapOfTheCopied(
        string body,
        List<(int Gap, string Body)> expected,
        int index)
    {
        var nearest
            = Enumerable.Range(
                0,
                expected.Count)
                .Where(
                    at => expected[at].Body == body)
                .OrderBy(
                    at => Math.Abs(
                        at - index))
                .Select(at => (int?)expected[at].Gap)
                .FirstOrDefault();

        return nearest
            ?? NearestTo(
                index,
                expected)
                .First();
    }

    // The output parts from the source at the token `index`: the last comment before it is
    // the one that swallowed it, or that stands where the token cannot follow.
    private static HashSet<int> NearestTo(
        int index,
        List<(int Gap, string Body)> items)
    {
        if (items.Count == 0)
        {
            return
                [
                    -1,
                ];
        }

        var before
            = items.FindLastIndex(
                item => item.Gap <= index);

        return
            [
                items[
                    Math.Max(
                        before,
                        0)]
                    .Gap,
            ];
    }

    private static bool IsIndentedDirective(
        SyntaxTrivia trivia,
        SyntaxTree output)
        => trivia.IsDirective
        && trivia.SpanStart > 0
        && output.GetText()[
            trivia.SpanStart - 1]
            != '\n';

    private static string WithThePutBack(
        string formatted,
        List<Gap> gaps,
        HashSet<int> hidden,
        SyntaxTree output)
    {
        var tokens
            = output
                .GetRoot()
                .DescendantTokens()
                .ToList();

        StringBuilder text
            = new(
                formatted.Length + 256);

        var written
            = 0;

        for (var gap = 0;
             gap < gaps.Count;
             gap++)
        {
            if (!hidden.Contains(gap))
            {
                continue;
            }

            var from
                = gap == 0
                ? 0
                : tokens[
                    gap - 1]
                    .Span
                    .End;

            var to
                = tokens[gap].SpanStart;

            text.Append(
                formatted,
                written,
                from - written);

            AppendGap(
                formatted[from..to],
                gaps[gap],
                LineIndentAt(
                    formatted,
                    from),
                gap == 0
                    ? default
                    : tokens[
                        gap - 1],
                text,
                tokens[gap]);

            written
                = to;
        }

        return text
            .Append(
                formatted,
                written,
                formatted.Length - written)
            .ToString();
    }

    // `between` is the whitespace the layout wrote in the gap, `lineIndent` the indent of the
    // line it starts on.
    private static void AppendGap(
        string between,
        Gap gap,
        string lineIndent,
        SyntaxToken previous,
        StringBuilder text,
        SyntaxToken token)
    {
        var lastBreak
            = between.LastIndexOf('\n');

        var isFirst
            = previous.RawKind == 0;

        var tokenStartsLine
            = lastBreak >= 0
            || isFirst;

        // The breaks the layout wrote, a blank line's included: they go before the first thing that
        // starts a line, so a comment above a token takes the blank line above it.
        var breaks
            = lastBreak >= 0
            ? between[
                ..(lastBreak + 1)]
            : "\n";

        // A gap that starts by ending a branch: the blank line belongs below the `#endif`.
        var blankBelow
            = breaks.Count(
                character => character == '\n')
            > 1
            && gap.Items is
            [

                {
                    Trivia: var first,
                },
                ..,
            ]
            && first.Kind() is SyntaxKind.ElifDirectiveTrivia
                or SyntaxKind.ElseDirectiveTrivia
                or SyntaxKind.EndIfDirectiveTrivia;

        if (blankBelow)
        {
            breaks
                = "\n";
        }

        var indent
            = tokenStartsLine
            ? between[
                (lastBreak + 1)..]
            : token.IsKind(SyntaxKind.OpenBraceToken)
                || IsModifier(previous)
                    && gap
                        .Items
                        .Any(
                            item => item
                                .Trivia
                                .IsDirective)
                ? lineIndent
                : $"{lineIndent}    ";

        var atLineStart
            = isFirst;

        var mustBreak
            = false;

        var endsInline
            = false;

        var previousKind
            = SyntaxKind.None;

        void Break()
        {
            if (!atLineStart)
            {
                text.Append(breaks);

                breaks
                    = "\n";
            }

            atLineStart
                = true;

            mustBreak
                = false;
        }

        foreach (var item in gap.Items)
        {
            var trivia
                = item.Trivia;

            if (trivia.IsDirective
                || trivia.IsKind(SyntaxKind.DisabledTextTrivia))
            {
                previousKind
                    = SyntaxKind.None;

                Break();

                var verbatim
                    = trivia
                        .ToFullString()
                        .Replace(
                            "\r\n",
                            "\n",
                            StringComparison.Ordinal);

                text.Append(
                    trivia.IsDirective
                        ? verbatim.TrimEnd() + "\n"
                        : verbatim);

                if (blankBelow
                    && trivia.IsKind(SyntaxKind.EndIfDirectiveTrivia))
                {
                    text.Append('\n');

                    blankBelow
                        = false;
                }

                atLineStart
                    = true;

                endsInline
                    = false;

                continue;
            }

            var isDocumentation
                = trivia.HasStructure;

            if (mustBreak
                || isDocumentation
                || item.StartsLine && tokenStartsLine)
            {
                Break();
            }

            // Two `///` comments in a row are two only with the blank line between them.
            if (previousKind == SyntaxKind.SingleLineDocumentationCommentTrivia
                && trivia.IsKind(previousKind))
            {
                text.Append('\n');
            }

            previousKind
                = trivia.Kind();

            if (atLineStart)
            {
                text.Append(indent);
            }
            else if (!OpensTight(
                between,
                previous))
            {
                text.Append(' ');
            }
            else if (endsInline)
            {
                text.Append(' ');
            }

            AppendComment(
                indent,
                text,
                trivia);

            atLineStart
                = false;

            mustBreak
                = EndsItsLine(trivia);

            endsInline
                = !mustBreak;
        }

        bool atTheTokensLine(
            Gap of)
            => of
                .Items[^1]
                .StartsLine
            && !of.TokenStartsLine;

        if (mustBreak
            || tokenStartsLine
                && !(endsInline
                    && atTheTokensLine(gap)))
        {
            Break();
        }

        if (atLineStart)
        {
            text.Append(indent);
        }
        else if (!ClosesTight(
            between,
            token))
        {
            text.Append(' ');
        }
    }

    // What an `#if` cuts out of a declaration's modifiers, and the rest of it, start at the
    // declaration's own indent.
    private static bool IsModifier(
        SyntaxToken token)
        => token.Parent switch
        {
            MemberDeclarationSyntax member => member
                .Modifiers
                .Contains(token),
            LocalFunctionStatementSyntax function => function
                .Modifiers
                .Contains(token),
            _ => false,
        };

    private static bool OpensTight(
        string between,
        SyntaxToken token)
        => between.Length == 0
        && token.Kind() is SyntaxKind.OpenParenToken
            or SyntaxKind.OpenBracketToken
            or SyntaxKind.OpenBraceToken
            or SyntaxKind.LessThanToken
            or SyntaxKind.DotToken;

    private static void AppendComment(
        string indent,
        StringBuilder text,
        SyntaxTrivia trivia)
    {
        var lines
            = trivia
                .ToFullString()
                .TrimEnd(
                    '\r',
                    '\n')
                .Split('\n');

        for (var index = 0;
             index < lines.Length;
             index++)
        {
            var line
                = lines[index].TrimEnd('\r');

            if (index > 0)
            {
                text.Append('\n');
            }

            // A block comment's inner lines keep their columns, a `///` comment's are re-indented.
            if (index > 0
                && trivia.IsKind(
                    SyntaxKind.SingleLineDocumentationCommentTrivia))
            {
                text
                    .Append(indent)
                    .Append(line.TrimStart());
            }
            else
            {
                text.Append(line);
            }
        }
    }

    private static bool EndsItsLine(
        SyntaxTrivia trivia)
        => trivia.IsDirective
        || trivia.Kind() is SyntaxKind.SingleLineCommentTrivia
            or SyntaxKind.SingleLineDocumentationCommentTrivia
            or SyntaxKind.DisabledTextTrivia;

    private static bool ClosesTight(
        string between,
        SyntaxToken token)
        => between.Length == 0
        && token.Kind() is SyntaxKind.CloseParenToken
            or SyntaxKind.CloseBracketToken
            or SyntaxKind.CloseBraceToken
            or SyntaxKind.GreaterThanToken
            or SyntaxKind.DotToken
            or SyntaxKind.CommaToken
            or SyntaxKind.SemicolonToken
            or SyntaxKind.EndOfFileToken;

    private static string LineIndentAt(
        string text,
        int position)
    {
        var lineStart
            = position == 0
            ? 0
            : text.LastIndexOf(
                '\n',
                position - 1)
                + 1;

        var end
            = lineStart;

        while (end < text.Length
            && text[end] == ' ')
        {
            end++;
        }

        return text[lineStart..end];
    }

    // An `#if` cannot be laid out without its `#endif`: a hidden one takes the others with it.
    private static HashSet<int> WithRelatedDirectives(
        HashSet<int> faulty,
        List<Gap> gaps)
    {
        Dictionary<DirectiveTriviaSyntax, int> gapOf
            = [];

        for (var gap = 0;
             gap < gaps.Count;
             gap++)
        {
            foreach (var item in gaps[gap].Items)
            {
                if (item
                    .Trivia
                    .GetStructure() is DirectiveTriviaSyntax directive)
                {
                    gapOf[directive]
                        = gap;
                }
            }
        }

        HashSet<int> all
            =
            [
                ..faulty,
            ];

        Queue<int> open
            = new(
                faulty.Where(
                    gap => gap >= 0));

        while (open.TryDequeue(out var gap))
        {
            foreach (var related in gaps[gap]
                .Items
                .Select(
                    item => item
                        .Trivia
                        .GetStructure())
                .OfType<DirectiveTriviaSyntax>()
                .SelectMany(directive => directive.GetRelatedDirectives()))
            {
                if (gapOf.TryGetValue(
                    related,
                    out var relatedGap)
                    && all.Add(relatedGap))
                {
                    open.Enqueue(relatedGap);
                }
            }
        }

        return all;
    }

    private static CompilationUnitSyntax Without(
        List<Gap> gaps,
        HashSet<int> hidden,
        CompilationUnitSyntax root)
    {
        Dictionary<SyntaxToken, int> indexOf
            = [];

        for (var gap = 0;
             gap < gaps.Count;
             gap++)
        {
            indexOf[gaps[gap].Token]
                = gap;
        }

        var rewritten
            = root.ReplaceTokens(
                hidden
                    .Where(
                        gap => gap >= 0)
                    .SelectMany(
                        gap => gap == 0
                            ? (IEnumerable<SyntaxToken>)[
                                gaps[gap].Token,
                            ]
                            : [
                                gaps[
                                    gap - 1]
                                    .Token,
                                gaps[gap].Token,
                            ])
                    .Distinct(),
                (original,
                 _) =>
                {
                    var gap
                        = indexOf[original];

                    var token
                        = original;

                    if (hidden.Contains(gap))
                    {
                        token
                            = token.WithLeadingTrivia();
                    }

                    // A line break is enough to keep any two tokens apart.
                    return hidden.Contains(
                        gap + 1)
                        ? token.WithTrailingTrivia(SyntaxFactory.LineFeed)
                        : token;
                });

        return (CompilationUnitSyntax)root
            .SyntaxTree
            .WithRootAndOptions(
                rewritten,
                root
                    .SyntaxTree
                    .Options)
            .GetRoot();
    }

    /// <summary>
    /// Whether a line of <paramref name="formatted"/> may be an indented directive, which goes
    /// back to column 0 (spec § 14): a cheap look, which a line of a raw string can trip too.
    /// </summary>
    public static bool MayHoldAnIndentedDirective(
        string formatted)
    {
        for (var at
                 = formatted.IndexOf(
                     "\n ",
                     StringComparison.Ordinal);
             at >= 0;
             at
                 = formatted.IndexOf(
                     "\n ",
                     at + 1,
                     StringComparison.Ordinal))
        {
            var text
                = at + 1;

            while (text < formatted.Length
                && formatted[text] == ' ')
            {
                text++;
            }

            if (text < formatted.Length
                && formatted[text] == '#')
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What stands before <paramref name="Token"/>.</summary>
    /// <param name="TokenStartsLine">True when a line break stands between the last item and the
    /// token.</param>
    private sealed record Gap(
        IReadOnlyList<Item> Items,
        bool TokenStartsLine,
        SyntaxToken Token);

    /// <summary>A comment, a directive or disabled text, and whether it starts its line.</summary>
    private readonly record struct Item(
        string Body,
        bool StartsLine,
        SyntaxTrivia Trivia);
}
