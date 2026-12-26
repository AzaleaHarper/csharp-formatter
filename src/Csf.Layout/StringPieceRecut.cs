using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Layout;

/// <summary>
/// Re-cuts a string the source already cut into <c>+</c> pieces where a piece's line runs
/// past the line limit (spec § 12): the words that no longer fit move to the start of the
/// next piece, or past the last piece into a new one. A string not in pieces is never cut
/// and no two pieces are ever joined.
/// </summary>
/// <remarks>
/// <para>
/// It runs on rendered text, between the passes of the fixed-point loop, because only
/// rendered text tells the column a piece starts at; the next pass lays the new pieces out.
/// </para>
/// <para>
/// Only a chain's leading run of string literals qualifies: up to the first other operand
/// the chain's value is one constant string, so moving text between the literals cannot
/// change what any operator receives, whereas past another operand a user-defined <c>+</c>
/// could. A verbatim or raw piece is never cut or grown, and the pieces must sit on
/// consecutive lines with nothing but closing punctuation after them, so no comment or
/// directive is ever moved.
/// </para>
/// <para>
/// Words handed to the next piece are cut as late as the line allows, so the source's cuts
/// move least; words that need a new piece are cut near an even share instead, so no piece
/// is left with a word or two. The cut is made in the literal's source text, so escapes stay
/// as written, and a run is left alone unless the new pieces' values, joined, equal the old.
/// </para>
/// </remarks>
public static class StringPieceRecut
{
    /// <summary>The rule's id: <c>csf_rule_recut_string_pieces = false</c> switches it off.</summary>
    public const string RuleId
        = "recut_string_pieces";

    /// <summary>
    /// Returns <paramref name="text"/> with every qualifying run re-cut so its pieces fit
    /// within <paramref name="lineLimit"/>, or <paramref name="text"/> itself when nothing
    /// changes. A line is measured as the renderer measures it, a character to a column.
    /// <paramref name="parseOptions"/> are the ones the pass parsed with, so a branch pass
    /// re-cuts its own branch.
    /// </summary>
    public static string Apply(
        int lineLimit,
        CSharpParseOptions? parseOptions,
        string text)
    {
        if (!AnyStringLinePastTheLimit(
            lineLimit,
            text))
        {
            return text;
        }

        var tree
            = CSharpSyntaxTree.ParseText(
                text,
                parseOptions);

        var sourceText
            = tree.GetText();

        List<(TextSpan Span, string Replacement)> edits
            = [];

        foreach (var chain in tree
            .GetRoot()
            .DescendantNodes()
            .OfType<BinaryExpressionSyntax>()
            .Where(IsChainRoot))
        {
            if (Recut(
                chain,
                lineLimit,
                sourceText) is { } edit)
            {
                edits.Add(edit);
            }
        }

        if (edits.Count == 0)
        {
            return text;
        }

        StringBuilder result
            = new(text);

        foreach (var (span, replacement) in edits.OrderByDescending(
            edit => edit
                .Span
                .Start))
        {
            result
                .Remove(
                    span.Start,
                    span.Length)
                .Insert(
                    span.Start,
                    replacement);
        }

        return result.ToString();
    }

    // Cheap exit for the common case: no line past the limit holds a string.
    private static bool AnyStringLinePastTheLimit(
        int lineLimit,
        string text)
    {
        foreach (var line in text
            .AsSpan()
            .EnumerateLines())
        {
            if (line.Length > lineLimit
                && line.Contains('"'))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsChainRoot(
        BinaryExpressionSyntax binaryExpression)
        => binaryExpression.IsKind(SyntaxKind.AddExpression)
        && binaryExpression.Parent is not BinaryExpressionSyntax
        {
            RawKind: (int)SyntaxKind.AddExpression,
        };

    private static (TextSpan Span, string Replacement)? Recut(
        BinaryExpressionSyntax chain,
        int lineLimit,
        SourceText sourceText)
    {
        var operands
            = Operands(chain);

        if (RunOf(
            operands,
            sourceText) is not { } run
            || !IsLaidOutAsCsfDoes(
                run,
                sourceText)
            || NewPiecePrefix(
                run
                    .Lines[0]
                    .Prefix,
                operands[1],
                run.SharesOneLine,
                sourceText) is not { } newPrefix)
        {
            return null;
        }

        var original
            = PiecesOf(run);

        var pieces
            = CutToFit(
                lineLimit,
                newPrefix,
                original,
                run);

        if (run.SharesOneLine
            && pieces.Count < 3)
        {
            return null;
        }

        // Kept only when fewer lines run past the limit and none runs further past it than
        // before: a word too long for any line (a URL) handed on would only move the overrun.
        var before
            = Overrun(
                lineLimit,
                original,
                run.SuffixLength);

        var after
            = Overrun(
                lineLimit,
                pieces,
                run.SuffixLength);

        if (after.Lines >= before.Lines
            || after.Longest > before.Longest
            || !SameValue(
                pieces,
                run.Literals))
        {
            return null;
        }

        return (TextSpan.FromBounds(
                    run
                        .Literals[0]
                        .SpanStart,
                    run
                        .Literals[^1]
                        .Span
                        .End),
                string.Concat(
                    pieces.Select(
                        (piece,
                         index) => index == 0
                             ? piece.Literal
                             : $"\n{piece.Prefix}{piece.Literal}")));
    }

    private static List<ExpressionSyntax> Operands(
        BinaryExpressionSyntax chain)
    {
        List<ExpressionSyntax> operands
            = [];

        ExpressionSyntax current
            = chain;

        while (current is BinaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.AddExpression,
            } addExpression)
        {
            operands.Add(addExpression.Right);

            current
                = addExpression.Left;
        }

        operands.Add(current);

        operands.Reverse();

        return operands;
    }

    // The chain's leading string literals; null when there is none or it is the only
    // operand, or when none of them may be cut.
    private static Run? RunOf(
        List<ExpressionSyntax> operands,
        SourceText sourceText)
    {
        var literals
            = operands
                .TakeWhile(IsStringLiteral)
                .Cast<LiteralExpressionSyntax>()
                .ToList();

        if (literals.Count == 0
            || operands.Count < 2
            || !literals.Any(IsRegular))
        {
            return null;
        }

        var endsChain
            = literals.Count == operands.Count;

        return new Run(
            EndsChain: endsChain,
            Lines: literals
                .Select(
                    literal => LineOf(
                        literal,
                        sourceText))
                .ToList(),
            Literals: literals,
            SharesOneLine: literals.Count == 2
                && endsChain
                && LineNumber(
                    literals[0],
                    sourceText)
                    == LineNumber(
                        literals[1],
                        sourceText));
    }

    private static bool IsStringLiteral(
        ExpressionSyntax operand)
        => operand is LiteralExpressionSyntax
        {
            RawKind: (int)SyntaxKind.StringLiteralExpression,
        } literal
        && !literal
            .Token
            .ContainsDiagnostics;

    // Only csf's own layout qualifies: anything but closing punctuation after a piece,
    // or anything but `+` between the pieces of a pair, could be a comment or directive,
    // which must not move.
    private static bool IsLaidOutAsCsfDoes(
        Run run,
        SourceText sourceText)
    {
        if (run.SharesOneLine)
        {
            return sourceText
                .ToString(
                    TextSpan.FromBounds(
                        run
                            .Literals[0]
                            .Span
                            .End,
                        run
                            .Literals[1]
                            .SpanStart))
                .Trim()
                == "+"
                && IsClosingPunctuation(
                    run
                        .Lines[1]
                        .Suffix);
        }

        for (var index = 0;
             index
                 < run
                     .Literals
                     .Count;
             index++)
        {
            if (index > 0
                && !ContinuesOnTheNextLine(
                    line: run.Lines[index],
                    piece: run.Literals[index],
                    previous: run.Literals[
                        index - 1],
                    sourceText: sourceText))
            {
                return false;
            }

            var lastOfChain
                = run.EndsChain
                && index
                    == run
                        .Literals
                        .Count
                        - 1;

            if (lastOfChain
                ? !IsClosingPunctuation(
                    run
                        .Lines[index]
                        .Suffix)
                : !string.IsNullOrWhiteSpace(
                    run
                        .Lines[index]
                        .Suffix))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsClosingPunctuation(
        string suffix)
        => suffix.All(
            character => character is ' '
                or '\t'
                or ','
                or ';'
                or ')'
                or ']'
                or '}');

    private static bool ContinuesOnTheNextLine(
        PieceLine line,
        LiteralExpressionSyntax piece,
        LiteralExpressionSyntax previous,
        SourceText sourceText)
        => IsContinuationPrefix(line.Prefix)
        && LineNumber(
            piece,
            sourceText)
            == LineNumber(
                previous,
                sourceText)
                + 1;

    private static int LineNumber(
        SyntaxNode node,
        SourceText sourceText)
        => sourceText
            .Lines
            .GetLineFromPosition(node.SpanStart)
            .LineNumber;

    // A new piece opens its line as the chain's second operand does. A pair's second piece
    // has no line yet: its `+` line will sit one level past the line the pair starts on, or
    // at that line's level after `=`, so the deeper guess only ever cuts a piece shorter.
    private static string? NewPiecePrefix(
        string firstLinePrefix,
        ExpressionSyntax secondOperand,
        bool sharesOneLine,
        SourceText sourceText)
    {
        if (sharesOneLine)
        {
            return $"{firstLinePrefix[..(firstLinePrefix.Length - firstLinePrefix.TrimStart(' ', '\t').Length)]}    + ";
        }

        var secondLine
            = LineOf(
                secondOperand,
                sourceText);

        return IsContinuationPrefix(secondLine.Prefix)
            ? secondLine.Prefix[
                ..(secondLine
                    .Prefix
                    .IndexOf('+')
                    + 1)]
                + " "
            : null;
    }

    private static PieceLine LineOf(
        SyntaxNode node,
        SourceText sourceText)
    {
        var line
            = sourceText
                .Lines
                .GetLineFromPosition(node.SpanStart);

        return new PieceLine(
            Prefix: sourceText.ToString(
                TextSpan.FromBounds(
                    line.Start,
                    node.SpanStart)),
            Suffix: node
                .Span
                .End
                <= line.End
                ? sourceText.ToString(
                    TextSpan.FromBounds(
                        node
                            .Span
                            .End,
                        line.End))
                : "\n");
    }

    private static bool IsContinuationPrefix(
        string prefix)
        => prefix.TrimStart(
            ' ',
            '\t') is [
            '+',
            ' ',
            ..,
        ]
        or "+";

    private static List<Piece> PiecesOf(
        Run run)
        =>
        [
            ..run
                .Literals
                .Select(
                    (literal,
                     index) => new Piece(
                         Prefix: run
                             .Lines[index]
                             .Prefix,
                         Regular: IsRegular(literal),
                         Text: IsRegular(literal)
                             ? literal
                                 .Token
                                 .Text[1..^1]
                             : literal
                                 .Token
                                 .Text)),
        ];

    private static bool IsRegular(
        LiteralExpressionSyntax literal)
        => literal
            .Token
            .IsKind(SyntaxKind.StringLiteralToken)
        && literal
            .Token
            .Text is [
            '"',
            _,
            ..,
        ]
            and not [
                '"',
                '"',
                '"',
                ..,
            ];

    // The pieces with every line past the limit cut, its rest handed to the next piece or to
    // a new one that opens with `newPrefix`; a piece nothing can be cut from stays as it is.
    private static List<Piece> CutToFit(
        int lineLimit,
        string newPrefix,
        List<Piece> original,
        Run run)
    {
        List<Piece> pieces
            =
            [
                ..original,
            ];

        if (run.SharesOneLine)
        {
            pieces[1]
                = pieces[1] with
                {
                    Prefix = newPrefix,
                };
        }

        var leadingLineBreaks
            = KeepsBreaksAtPieceStarts(original);

        for (var index = 0;
             index < pieces.Count;
             index++)
        {
            var piece
                = pieces[index];

            if (!piece.Regular
                || LineLength(
                    index: index,
                    pieces: pieces,
                    suffixLength: run.SuffixLength)
                    <= lineLimit)
            {
                continue;
            }

            var next
                = index + 1
                < pieces.Count
                ? pieces[
                    index + 1]
                : null;

            // Handing the first piece's words to the second would leave a pair, which the
            // next pass puts back on one line.
            var newPiece
                = RestOpensANewPiece(
                    next: run.SharesOneLine
                        ? null
                        : next,
                    piece: piece);

            // The suffix moves on with the rest, so the kept part has the line to itself.
            var cut
                = CutWithin(
                    balanced: newPiece,
                    leadingLineBreaks: leadingLineBreaks,
                    room: lineLimit
                        - piece
                            .Prefix
                            .Length
                        - 2,
                    roomAfter: lineLimit
                        - newPrefix.Length
                        - 2
                        - (index
                            == pieces.Count - 1
                            ? run.SuffixLength
                            : 0),
                    text: piece.Text);

            if (cut <= 0)
            {
                continue;
            }

            var rest
                = piece.Text[cut..];

            pieces[index]
                = piece with
                {
                    Text = piece.Text[..cut],
                };

            if (newPiece || next is null)
            {
                pieces.Insert(
                    index + 1,
                    new Piece(
                        Prefix: newPrefix,
                        Regular: true,
                        Text: rest));
            }
            else
            {
                pieces[
                    index + 1]
                    = next with
                    {
                        Text = $"{rest}{next.Text}",
                    };
            }
        }

        return pieces;
    }

    private static bool KeepsBreaksAtPieceStarts(
        List<Piece> original)
        => AnyLaterPieceOpensWithLineBreak(original)
        && !AnyEarlierPieceEndsWithLineBreak(original);

    private static bool AnyLaterPieceOpensWithLineBreak(
        List<Piece> original)
    {
        for (var index = 1;
             index < original.Count;
             index++)
        {
            if (original[index].Regular
                && StartsWithLineBreak(original[index].Text))
            {
                return true;
            }
        }

        return false;
    }

    private static bool AnyEarlierPieceEndsWithLineBreak(
        List<Piece> original)
    {
        for (var index = 0;
             index
                 < original.Count - 1;
             index++)
        {
            if (original[index].Regular
                && EndsWithLineBreak(original[index].Text))
            {
                return true;
            }
        }

        return false;
    }

    // The rest joins the next piece only where the source cut between two words of one
    // text line; a cut inside a word or at a line break stays where it is.
    private static bool RestOpensANewPiece(
        Piece? next,
        Piece piece)
        => next is not
        {
            Regular: true,
        }
        || EndsWithLineBreak(piece.Text)
        || StartsWithLineBreak(next.Text)
        || !(piece
            .Text
            .EndsWith(' ')
            || next
                .Text
                .StartsWith(' '));

    private static bool EndsWithLineBreak(
        string text)
    {
        var endsWithLineBreak
            = false;

        for (var index = 0;
             index < text.Length;
             index++)
        {
            endsWithLineBreak
                = false;

            if (text[index] == '\\'
                && index + 1
                    < text.Length)
            {
                endsWithLineBreak
                    = text[
                        index + 1]
                    == 'n';

                index++;
            }
        }

        return endsWithLineBreak;
    }

    private static bool StartsWithLineBreak(
        string text)
        => text.StartsWith(
            "\\n",
            StringComparison.Ordinal)
        || text.StartsWith(
            "\\r\\n",
            StringComparison.Ordinal);

    // Where to cut `text` so its first part fits in `room`: at the last of its own line
    // breaks that fits (before it when `leadingLineBreaks`, else after it), else after a
    // word, the last that fits or, `balanced`, the one nearest an even share of the parts
    // the text needs (later parts having `roomAfter`); 0 when nothing fits.
    private static int CutWithin(
        bool balanced,
        bool leadingLineBreaks,
        int room,
        int roomAfter,
        string text)
    {
        var (lineCuts,
             wordCuts)
            = CutsOf(
                leadingLineBreaks: leadingLineBreaks,
                text: text);

        var lineCut
            = lineCuts.LastOrDefault(
                cut => cut <= room);

        if (lineCut > 0)
        {
            return lineCut;
        }

        var fitting
            = wordCuts
                .Where(
                    cut => cut <= room)
                .ToList();

        if (fitting.Count == 0)
        {
            return 0;
        }

        if (!balanced)
        {
            return fitting[^1];
        }

        var share
            = (double)text.Length
            / PartsNeeded(
                text.Length,
                room,
                roomAfter,
                wordCuts);

        return fitting.MinBy(
            cut => Math.Abs(
                cut - share));
    }

    // The places `text` may be cut: at one of its own line breaks (a `\n` escape, with the
    // `\r` before it), after it or, `leadingLineBreaks`, before it, where neither part is
    // left with nothing but line breaks; and after a space that ends a word, not in the
    // indent that opens a text line, never at its very end.
    private static (List<int> LineCuts, List<int> WordCuts) CutsOf(
        bool leadingLineBreaks,
        string text)
    {
        List<int> lineCuts
            = [];

        List<int> wordCuts
            = [];

        var wordOnLine
            = false;

        // Where a `\r` escape that ends just here began, so `\r\n` is cut as one break.
        var carriageReturnStart
            = -1;

        for (var index = 0;
             index < text.Length;
             index++)
        {
            switch (text[index])
            {
                case '\\'
                    when index + 1
                        < text.Length:
                {
                    var escapeStart
                        = index;

                    var lineBreak
                        = text[
                            index + 1]
                        == 'n';

                    // Past the escaped character: `\\` and `\"` start nothing, and what
                    // follows `\x`, `\u` or `\U` is hex digits, which neither break a line
                    // nor end a word.
                    index++;

                    if (lineBreak)
                    {
                        lineCuts.Add(
                            LineCutIndex(
                                afterBreak: index + 1,
                                carriageReturnStart: carriageReturnStart,
                                escapeStart: escapeStart,
                                leadingLineBreaks: leadingLineBreaks));
                    }

                    carriageReturnStart
                        = text[index] == 'r'
                        ? escapeStart
                        : -1;

                    wordOnLine
                        = !lineBreak;

                    break;
                }
                case ' ':
                {
                    carriageReturnStart
                        = -1;

                    if (wordOnLine
                        && index + 1
                            < text.Length)
                    {
                        wordCuts.Add(
                            index + 1);
                    }

                    break;
                }
                default:
                {
                    carriageReturnStart
                        = -1;

                    wordOnLine
                        = true;

                    break;
                }
            }
        }

        lineCuts.RemoveAll(
            cut => !HasTextBesidesLineBreaks(text[..cut])
                || !HasTextBesidesLineBreaks(text[cut..]));

        return (lineCuts,
                wordCuts);
    }

    private static int LineCutIndex(
        int afterBreak,
        int carriageReturnStart,
        int escapeStart,
        bool leadingLineBreaks)
    {
        if (!leadingLineBreaks)
        {
            return afterBreak;
        }

        return carriageReturnStart >= 0
            ? carriageReturnStart
            : escapeStart;
    }

    private static bool HasTextBesidesLineBreaks(
        string text)
    {
        for (var index = 0;
             index < text.Length;
             index++)
        {
            if (text[index] != '\\'
                || index + 1
                    >= text.Length
                || text[
                    index + 1] is not ('n' or 'r'))
            {
                return true;
            }

            index++;
        }

        return false;
    }

    // At least two: a part is cut off only from a piece that does not fit.
    private static int PartsNeeded(
        int length,
        int room,
        int roomAfter,
        List<int> wordCuts)
    {
        var parts
            = 1;

        var start
            = 0;

        var partRoom
            = room;

        while (length - start
            > partRoom)
        {
            var next
                = wordCuts.LastOrDefault(
                    cut => cut > start
                        && cut - start
                            <= partRoom);

            if (next == 0)
            {
                break;
            }

            parts++;

            start
                = next;

            partRoom
                = roomAfter;
        }

        return Math.Max(
            parts,
            2);
    }

    private static (int Lines, int Longest) Overrun(
        int lineLimit,
        List<Piece> pieces,
        int suffixLength)
    {
        var lines
            = 0;

        var longest
            = 0;

        for (var index = 0;
             index < pieces.Count;
             index++)
        {
            var length
                = LineLength(
                    index: index,
                    pieces: pieces,
                    suffixLength: suffixLength);

            if (length > lineLimit)
            {
                lines++;
            }

            longest
                = Math.Max(
                    longest,
                    length);
        }

        return (lines,
                longest);
    }

    private static int LineLength(
        int index,
        List<Piece> pieces,
        int suffixLength)
        => pieces[index]
            .Prefix
            .Length
        + pieces[index]
            .Literal
            .Length
        + (index
            == pieces.Count - 1
            ? suffixLength
            : 0);

    private static bool SameValue(
        List<Piece> pieces,
        List<LiteralExpressionSyntax> run)
    {
        StringBuilder after
            = new();

        foreach (var piece in pieces)
        {
            if (SyntaxFactory.ParseExpression(
                piece.Literal) is not LiteralExpressionSyntax
            {
                RawKind: (int)SyntaxKind.StringLiteralExpression,
            } literal
                || literal.ContainsDiagnostics)
            {
                return false;
            }

            after.Append(
                literal
                    .Token
                    .ValueText);
        }

        return string.Equals(
            string.Concat(
                run.Select(
                    piece => piece
                        .Token
                        .ValueText)),
            after.ToString(),
            StringComparison.Ordinal);
    }

    // Text is the body between the quotes of a regular piece and the whole token of any
    // other, so a verbatim or raw piece round-trips untouched.
    private sealed record Piece(
        string Prefix,
        bool Regular,
        string Text)
    {
        public string Literal
            => Regular
            ? $"\"{Text}\""
            : Text;
    }

    private readonly record struct PieceLine(
        string Prefix,
        string Suffix);

    /// <summary>
    /// A chain's leading run of string literals, each with its line, and whether the chain
    /// ends with it. Two pieces are a pair (spec § 3) and may share one line
    /// (<paramref name="SharesOneLine"/>): each is judged as if it had the line a cut would
    /// give it, and a cut leaves three or more pieces, which the next pass breaks one per
    /// line; two pieces that each fit a line of their own stay together on theirs.
    /// </summary>
    private sealed record Run(
        bool EndsChain,
        List<PieceLine> Lines,
        List<LiteralExpressionSyntax> Literals,
        bool SharesOneLine)
    {
        // The closing punctuation behind the last piece, which shares its line.
        public int SuffixLength { get; }
            = EndsChain
            ? Lines[^1]
                .Suffix
                .TrimEnd()
                .Length
            : 0;
    }
}
