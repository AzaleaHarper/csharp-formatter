using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.GoldenTests;

/// <summary>
/// The two comments the sweep writes: <c>/* c */</c> and <c>// c</c>.
/// </summary>
internal enum SweepComment
{
    Block,
    Line,
}

/// <summary>
/// What became of one placement.
/// </summary>
internal enum SweepOutcome
{
    /// <summary>Formatted, the comment there once more than before, a second pass the same.</summary>
    Formatted,
    /// <summary>The formatter refused the text (csf's round-trip check, or a parse error).</summary>
    Refused,
    /// <summary>The output holds the comment more or less often than the input plus one.</summary>
    CommentCountChanged,
    /// <summary>The output does not parse.</summary>
    OutputDoesNotParse,
    /// <summary>The formatter refused its own output.</summary>
    SecondPassRefused,
    /// <summary>Formatting the output again changed it.</summary>
    SecondPassChanged,
}

/// <summary>
/// One comment in one gap of a source text: <paramref name="Gap"/> is the index, in Roslyn's
/// token list of the text, of the token the comment follows; <paramref name="Text"/> is the
/// text with the comment in it.
/// </summary>
internal sealed record SweepPlacement(
    SweepComment Comment,
    int CommentsBefore,
    string Context,
    bool EndsItsLine,
    int Gap,
    int Line,
    string Text);

/// <summary>
/// One run of a formatter over a text: the text it made, or why it refused.
/// </summary>
internal sealed record SweepAttempt(
    string? Refusal,
    string Text);

internal sealed record SweepVerdict(
    string Detail,
    SweepOutcome Outcome);

/// <summary>
/// One judged placement of the golden case <paramref name="Case"/>.
/// </summary>
internal sealed record SweepResult(
    string Case,
    SweepPlacement Placement,
    SweepVerdict Verdict);

/// <summary>
/// The parts of the comment-placement sweep (<see cref="CommentSweepTests"/>): every place
/// one comment can go between two tokens of a source text, and the verdict on what a
/// formatter makes of each.
/// </summary>
internal static class CommentSweep
{
    public const string BlockText
        = "/* c */";

    // Of a thousand placements at the end of a line, how many a plain test run judges. The
    // end of a line is where a comment is ordinarily written, so there the sample is dense.
    private const int EndOfLinePerMille
        = 50;

    public const string LineText
        = "// c";

    // Of a thousand placements in the middle of a line, how many a plain test run judges.
    private const int MidLinePerMille
        = 5;

    /// <summary>
    /// True for the placements a plain test run judges: a fixed share, chosen by a hash of
    /// the case's name, the comment and the gap, so the sample is the same on every machine
    /// and a new golden case leaves the sample of the others as it was.
    /// </summary>
    public static bool IsInSample(
        string caseName,
        SweepComment comment,
        bool endsItsLine,
        int gap)
    {
        // FNV-1a, 32 bits: string.GetHashCode differs from process to process.
        var hash
            = 2166136261;

        foreach (var character in $"{caseName} {(int)comment} {gap}")
        {
            hash
                = (hash ^ character)
                * 16777619;
        }

        return hash % 1000
            < (endsItsLine
                ? EndOfLinePerMille
                : MidLinePerMille);
    }

    /// <summary>
    /// What <paramref name="format"/> makes of <paramref name="placement"/>: formatted
    /// means not refused, the comment in the output exactly once more than the source had
    /// it, and a second run over the output leaving it as it is.
    /// </summary>
    public static SweepVerdict Judge(
        Func<string, SweepAttempt> format,
        SweepPlacement placement)
    {
        var first
            = format(placement.Text);

        if (first.Refusal is not null)
        {
            return new SweepVerdict(
                first.Refusal,
                SweepOutcome.Refused);
        }

        var output
            = CSharpSyntaxTree.ParseText(first.Text);

        if (HasErrors(output))
        {
            return new SweepVerdict(
                "the output has parse errors",
                SweepOutcome.OutputDoesNotParse);
        }

        var comments
            = CountOf(
                TextOf(placement.Comment),
                output.GetRoot());

        if (comments
            != placement.CommentsBefore + 1)
        {
            return new SweepVerdict(
                $"the output holds the comment {comments} times, expected {placement.CommentsBefore + 1}",
                SweepOutcome.CommentCountChanged);
        }

        var second
            = format(first.Text);

        if (second.Refusal is not null)
        {
            return new SweepVerdict(
                second.Refusal,
                SweepOutcome.SecondPassRefused);
        }

        return second.Text == first.Text
            ? new SweepVerdict(
                "",
                SweepOutcome.Formatted)
            : new SweepVerdict(
                "a second pass changed the output",
                SweepOutcome.SecondPassChanged);
    }

    /// <summary>
    /// The placements of <paramref name="source"/> that <paramref name="include"/> takes:
    /// after each token of Roslyn's token list but the last (the end of the file), once as
    /// a block comment and once as a line comment with the rest of the line moved down. A
    /// gap where the comment would not be a comment (inside a string's text) or would
    /// change a token is no placement. A source Roslyn reports an error in (a syntax error,
    /// an <c>#error</c> directive, a construct only an <c>#if</c> branch closes) has none.
    /// </summary>
    public static IReadOnlyList<SweepPlacement> PlacementsIn(
        Func<SweepComment, bool, int, bool> include,
        string source)
    {
        var tree
            = CSharpSyntaxTree.ParseText(source);

        if (HasErrors(tree))
        {
            return [];
        }

        var root
            = tree.GetRoot();

        var tokens
            = root
                .DescendantTokens()
                .ToList();

        var signature
            = SignatureOf(tokens);

        var newline
            = source.Contains(
                "\r\n",
                StringComparison.Ordinal)
            ? "\r\n"
            : "\n";

        List<SweepPlacement> placements
            = [];

        for (var gap = 0;
             gap
                 < tokens.Count - 1;
             gap++)
        {
            var token
                = tokens[gap];

            // A token of no width (an omitted array size or type argument) ends where the
            // token before it ends: its gap is that token's gap again.
            if (token
                .Span
                .Length
                == 0)
            {
                continue;
            }

            foreach (var comment in (SweepComment[])[
                SweepComment.Block,
                SweepComment.Line,
            ])
            {
                var commentText
                    = TextOf(comment);

                var commentsBefore
                    = CountOf(
                        commentText,
                        root);

                var endsItsLine
                    = EndsItsLine(
                        source,
                        token
                            .Span
                            .End);

                if (!include(
                    comment,
                    endsItsLine,
                    gap))
                {
                    continue;
                }

                var text
                    = WithComment(
                        comment,
                        token
                            .Span
                            .End,
                        endsItsLine,
                        newline,
                        source);

                var variant
                    = CSharpSyntaxTree.ParseText(text);

                if (HasErrors(variant))
                {
                    continue;
                }

                var variantRoot
                    = variant.GetRoot();

                if (CountOf(
                    commentText,
                    variantRoot)
                    != commentsBefore + 1
                    || SignatureOf(variantRoot.DescendantTokens())
                        != signature)
                {
                    continue;
                }

                var next
                    = tokens[
                        gap + 1];

                placements.Add(
                    new SweepPlacement(
                        Comment: comment,
                        CommentsBefore: commentsBefore,
                        Context: $"{token.Parent?.Kind()}.{token.Kind()} > {next.Parent?.Kind()}.{next.Kind()}",
                        EndsItsLine: endsItsLine,
                        Gap: gap,
                        Line: tree
                            .GetLineSpan(token.Span)
                            .EndLinePosition
                            .Line
                            + 1,
                        Text: text));
            }
        }

        return placements;
    }

    private static bool HasErrors(
        SyntaxTree tree)
        => tree
            .GetDiagnostics()
            .Any(
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

    private static string SignatureOf(
        IEnumerable<SyntaxToken> tokens)
        => string.Join(
            '\u0001',
            tokens.Select(token => $"{(int)token.Kind()}:{token.Text}"));

    private static int CountOf(
        string commentText,
        SyntaxNode root)
        => root
            .DescendantTrivia(descendIntoTrivia: true)
            .Count(
                trivia => trivia.Kind() is SyntaxKind.SingleLineCommentTrivia
                    or SyntaxKind.MultiLineCommentTrivia
                    && trivia.ToString() == commentText);

    private static bool EndsItsLine(
        string source,
        int position)
    {
        for (var index = position;
             index < source.Length;
             index++)
        {
            if (source[index] is '\n' or '\r')
            {
                return true;
            }

            if (source[index] is not (' ' or '\t'))
            {
                return false;
            }
        }

        return true;
    }

    // The block comment goes between the two tokens where they stand. The line comment ends
    // the line: where the token ended its line already nothing else moves; elsewhere the
    // rest of the line goes down, one level in from its line.
    private static string WithComment(
        SweepComment comment,
        int position,
        bool endsItsLine,
        string newline,
        string source)
    {
        var before
            = source[..position];

        var after
            = source[position..];

        if (endsItsLine)
        {
            return $"{before} {TextOf(comment)}{after}";
        }

        return comment == SweepComment.Block
            ? $"{before} {BlockText} {after.TrimStart(' ', '\t')}"
            : $"{before} {LineText}{newline}{IndentOfLineAt(position, source)}    {after.TrimStart(' ', '\t')}";
    }

    private static string IndentOfLineAt(
        int position,
        string source)
    {
        var start
            = source.LastIndexOf(
                '\n',
                Math.Max(
                    position - 1,
                    0))
            + 1;

        var end
            = start;

        while (end < source.Length
            && source[end] is ' ' or '\t')
        {
            end++;
        }

        return source[start..end];
    }

    /// <summary>
    /// Where <paramref name="results"/> and the list <paramref name="known"/> disagree,
    /// one line each: a refusal that is not listed, a listed placement that formats, and a
    /// placement that is neither formatted nor refused (a comment lost or copied, output
    /// that does not parse or changes on a second pass), which no list excuses. When
    /// <paramref name="full"/>, the results are every placement, so an entry none of them
    /// matches names a placement that does not exist.
    /// </summary>
    public static IReadOnlyList<string> Problems(
        bool full,
        CommentSweepKnownRefusals known,
        IReadOnlyList<SweepResult> results)
    {
        List<string> problems
            = [];

        foreach (var result in results)
        {
            var listed
                = known.Contains(
                    result.Case,
                    result
                        .Placement
                        .Comment,
                    result
                        .Placement
                        .Gap);

            var problem
                = result
                    .Verdict
                    .Outcome switch
                {
                    SweepOutcome.Formatted => listed
                        ? "is on the list and formats now"
                        : null,
                    SweepOutcome.Refused => listed
                        ? null
                        : $"is refused and not on the list: {result.Verdict.Detail}",
                    _ => $"{result.Verdict.Outcome}: {result.Verdict.Detail}",
                };

            if (problem is not null)
            {
                problems.Add($"{Describe(result)} {problem}");
            }
        }

        if (!full)
        {
            return problems;
        }

        var judged
            = results
                .Select(
                    result => (result.Case,
                               result
                                   .Placement
                                   .Comment,
                               result
                                   .Placement
                                   .Gap))
                .ToHashSet();

        foreach (var entry in known.Entries)
        {
            if (!judged.Contains(entry))
            {
                problems.Add(
                    $"{entry.Case} {NameOf(entry.Comment)} gap {entry.Gap} is on the list and is no placement of that case");
            }
        }

        return problems;
    }

    private static string Describe(
        SweepResult result)
        => $"{result.Case} {NameOf(result.Placement.Comment)} gap {result.Placement.Gap} (line {result.Placement.Line}, {(result.Placement.EndsItsLine ? "the end of the line" : "mid-line")}, {result.Placement.Context})";

    private static string NameOf(
        SweepComment comment)
        => comment == SweepComment.Block
        ? "block"
        : "line";

    public static string TextOf(
        SweepComment comment)
        => comment == SweepComment.Block
        ? BlockText
        : LineText;
}
