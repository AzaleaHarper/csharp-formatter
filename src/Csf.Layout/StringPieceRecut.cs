using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Layout;

/// <summary>
/// Re-cuts a string the source already cut into <c>+</c> pieces where a piece's line came
/// out past the line limit (spec § 4.12). csf lays a chain out at its own indent, often
/// deeper than the one the pieces were cut for: the words that no longer fit move to the
/// start of the next piece, and past the last piece into a new one. A string that is not
/// in pieces is never cut and no two pieces are ever joined, so the source's cuts stay
/// wherever its pieces still fit.
/// </summary>
/// <remarks>
/// <para>
/// It runs on rendered text, between the passes of FormatRunner's fixed-point loop, since
/// only rendered text tells the column a piece starts at; the next pass lays the new pieces
/// out.
/// </para>
/// <para>
/// Only a chain's leading run qualifies: the string literals that start a <c>+</c> chain,
/// up to its first operand that is not one (an interpolated or UTF-8 string ends it). Up to
/// there the chain's value is one constant string, so moving text between those literals
/// cannot change what any operator receives; past another operand a user-defined <c>+</c>
/// could. Only the run's regular literals are cut or grow: a verbatim or raw piece stays as
/// written, and text a regular piece hands on before one goes into a new piece. The chain
/// must be laid out one operand per line, the pieces on consecutive lines, each followed by
/// nothing but closing punctuation, so no comment or directive is ever moved.
/// </para>
/// <para>
/// A piece is cut where its own text breaks: at one of its line breaks (a <c>\n</c>
/// escape) when one is within reach, so text of several lines keeps a line to a piece, and
/// otherwise after a space that ends a word (never in the indent that opens a text line).
/// A line break stays on the side of a cut the source keeps its breaks: at the start of a
/// piece when its pieces open with them, else at the end, and no piece is left holding
/// nothing but a line break. The words that no longer fit go to the start of the next piece
/// only when the source cut the two between words, with a space on either side of the cut,
/// and the next piece goes on with the same text line. A cut the source made inside a word
/// (between two tags, before a path's next part) or at a line break stays where it is, and
/// the words go to a new piece after this one. Words handed to the next piece are cut as
/// late as the line allows, so the source's cuts move least; words that need a new piece
/// are cut near an even share instead, so no piece is left with a word or two. A piece with
/// no cut within reach (a long URL) is left as it is, and the run is kept only when fewer of its lines run past
/// the limit and none further. The cut is made in the literal's source text, so escapes
/// stay as written, and a run is left alone unless the new pieces' values, joined, equal
/// the old ones.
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
            = CSharpSyntaxTree
                .ParseText(
                    text,
                    parseOptions);

        var sourceText
            = tree
                .GetText();

        List<(TextSpan Span, string Replacement)> edits
            = [];

        foreach (var chain in tree
                .GetRoot()
                .DescendantNodes()
                .OfType<BinaryExpressionSyntax>()
                .Where(
                    IsChainRoot))
        {
            if (Recut(
                    chain,
                    lineLimit,
                    sourceText) is { } edit)
            {
                edits
                    .Add(
                        edit);
            }
        }

        if (edits.Count == 0)
        {
            return text;
        }

        StringBuilder result
            = new(
                text);

        foreach (var (span, replacement) in edits
                .OrderByDescending(
                    edit =>
                        edit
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

        return result
            .ToString();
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
                && line
                    .Contains(
                        '"'))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsChainRoot(
        BinaryExpressionSyntax binaryExpression)
        => binaryExpression
            .IsKind(
                SyntaxKind.AddExpression)
            && binaryExpression
                .Parent is not BinaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.AddExpression
            };

    private static (TextSpan Span, string Replacement)? Recut(
        BinaryExpressionSyntax chain,
        int lineLimit,
        SourceText sourceText)
    {
        var operands
            = Operands(
                chain);

        var run
            = operands
                .TakeWhile(
                    IsStringLiteral)
                .Cast<LiteralExpressionSyntax>()
                .ToList();

        if (run.Count == 0
            || operands.Count < 2
            || !run
                .Any(
                    IsRegular))
        {
            return null;
        }

        var endsChain
            = run.Count == operands.Count;

        var lines
            = run
                .Select(piece => LineOf(piece, sourceText))
                .ToList();

        // Laid out one operand per line, each piece on the line after the one before: every
        // piece but the first opens its line with `+`, and nothing but closing punctuation
        // follows a piece (nothing at all when another operand follows it). So the chain's
        // layout is csf's chopped one, and no comment or directive sits among the pieces.
        for (
            var index = 0;
            index < run.Count;
            index++)
        {
            if (index > 0
                && !ContinuesOnTheNextLine(
                    line: lines[index],
                    piece: run[index],
                    previous: run[index - 1],
                    sourceText: sourceText))
            {
                return null;
            }

            var lastOfChain
                = endsChain
                    && index == run.Count - 1;

            if (lastOfChain
                ? !IsClosingPunctuation(
                    lines[index].Suffix)
                : !string
                    .IsNullOrWhiteSpace(
                        lines[index].Suffix))
            {
                return null;
            }
        }

        // A new piece opens its line as the chain's second operand does.
        var secondLine
            = LineOf(
                operands[1],
                sourceText);

        if (!IsContinuationPrefix(
            secondLine.Prefix))
        {
            return null;
        }

        var newPrefix
            = secondLine.Prefix[..(secondLine.Prefix.IndexOf('+') + 1)] + " ";

        var suffixLength
            = endsChain
                ? lines[^1]
                    .Suffix
                    .TrimEnd()
                    .Length
                : 0;

        List<Piece> original =
        [
            ..run
                .Select(
                    (literal, index) =>
                        new Piece(
                            Prefix: lines[index].Prefix,
                            Regular: IsRegular(
                                literal),
                            Text: IsRegular(
                                literal)
                                ? literal
                                    .Token
                                    .Text[1..^1]
                                : literal
                                    .Token
                                    .Text))
        ];

        List<Piece> pieces =
        [
            ..original
        ];

        // A line break stays on the side of a cut the source keeps its breaks: at the start of
        // a piece when its pieces open with them, else at the end.
        var leadingLineBreaks
            = KeepsBreaksAtPieceStarts(
                original);

        // Each regular piece in turn: one past the limit keeps what fits and hands the rest on,
        // to the start of the next piece when that is regular, goes on with the same text line
        // and was cut from this one between two words (a space on either side of the cut), or
        // else to a new piece after it. So a cut the source made inside a word or at a line
        // break stays where it is.
        for (
            var index = 0;
            index < pieces.Count;
            index++)
        {
            var piece
                = pieces[index];

            if (!piece
                    .Regular
                || LineLength(
                    index: index,
                    pieces: pieces,
                    suffixLength: suffixLength)
                    <= lineLimit)
            {
                continue;
            }

            var next
                = index + 1
                    < pieces
                        .Count
                    ? pieces[index + 1]
                    : null;

            var newPiece
                = RestOpensANewPiece(
                    next: next,
                    piece: piece);

            // The suffix moves on with the rest, so the kept part has the line to itself.
            var cut
                = CutWithin(
                    balanced: newPiece,
                    leadingLineBreaks: leadingLineBreaks,
                    room: lineLimit - piece.Prefix.Length - 2,
                    roomAfter: lineLimit
                        - newPrefix
                            .Length
                        - 2
                        - (index
                            == pieces.Count - 1
                            ? suffixLength
                            : 0),
                    text: piece.Text);

            if (cut <= 0)
            {
                continue;
            }

            var rest
                = piece
                    .Text[cut..];

            pieces[index]
                = piece with
                {
                    Text
                        = piece
                            .Text[..cut],
                };

            if (newPiece)
            {
                pieces
                    .Insert(
                        index + 1,
                        new Piece(
                            Prefix: newPrefix,
                            Regular: true,
                            Text: rest));
            }
            else
            {
                pieces[index + 1]
                    = pieces[index + 1] with
                    {
                        Text
                            = rest + pieces[index + 1].Text,
                    };
            }
        }

        // Kept only when fewer lines run past the limit and none runs further past it than
        // before: a word too long for any line (a URL) handed on would only move the overrun.
        var before
            = Overrun(
                lineLimit,
                original,
                suffixLength);

        var after
            = Overrun(
                lineLimit,
                pieces,
                suffixLength);

        if (after.Lines >= before.Lines
            || after.Longest > before.Longest
            || !SameValue(pieces, run))
        {
            return null;
        }

        return (
            TextSpan
                .FromBounds(
                    run[0].SpanStart,
                    run[^1]
                        .Span
                        .End),
            string
                .Concat(
                    pieces
                        .Select(
                            (piece, index) =>
                                index == 0
                                    ? piece
                                        .Literal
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
                RawKind: (int)SyntaxKind.AddExpression
            } addExpression)
        {
            operands
                .Add(
                    addExpression.Right);

            current
                = addExpression
                    .Left;
        }

        operands
            .Add(
                current);

        operands
            .Reverse();

        return operands;
    }

    private static bool IsStringLiteral(
        ExpressionSyntax operand)
        => operand is LiteralExpressionSyntax
        {
            RawKind: (int)SyntaxKind.StringLiteralExpression
        } literal
            && !literal
                .Token
                .ContainsDiagnostics;

    // A regular literal: not verbatim (`@"`) nor raw (`"""`).
    private static bool IsRegular(
        LiteralExpressionSyntax literal)
        => literal
            .Token
            .IsKind(
                SyntaxKind.StringLiteralToken)
            && literal
                .Token
                .Text is [
                '"',
                _,
                ..
            ]
                    and not [
                        '"',
                        '"',
                        '"',
                        ..
                    ];

    private static PieceLine LineOf(
        SyntaxNode node,
        SourceText sourceText)
    {
        var line
            = sourceText
                .Lines
                .GetLineFromPosition(
                    node.SpanStart);

        return new PieceLine(
            Prefix: sourceText
                .ToString(
                    TextSpan
                        .FromBounds(
                            line.Start,
                            node.SpanStart)),
            Suffix: node.Span.End <= line.End
                ? sourceText
                    .ToString(
                        TextSpan
                            .FromBounds(
                                node
                                    .Span
                                    .End,
                                line.End))
                : "\n");
    }

    // A piece after the first opens its line with `+`, on the line after the piece before.
    private static bool ContinuesOnTheNextLine(
        PieceLine line,
        LiteralExpressionSyntax piece,
        LiteralExpressionSyntax previous,
        SourceText sourceText)
        => IsContinuationPrefix(
            line.Prefix)
            && LineNumber(
                piece,
                sourceText)
                == LineNumber(previous, sourceText) + 1;

    private static bool IsContinuationPrefix(
        string prefix)
        => prefix.TrimStart(' ', '\t') is ['+', ' ', ..] or "+";

    private static int LineNumber(
        SyntaxNode node,
        SourceText sourceText)
        => sourceText
            .Lines
            .GetLineFromPosition(
                node.SpanStart)
            .LineNumber;

    private static bool IsClosingPunctuation(
        string suffix)
        => suffix
            .All(
                character =>
                    character is ' '
                        or '\t'
                        or ','
                        or ';'
                        or ')'
                        or ']'
                        or '}');

    // True when the source keeps its line breaks at the start of a piece: a piece after the
    // first opens with one and no piece before the last ends with one.
    private static bool KeepsBreaksAtPieceStarts(
        List<Piece> original)
        => AnyLaterPieceOpensWithLineBreak(
            original)
            && !AnyEarlierPieceEndsWithLineBreak(
                original);

    // True when a regular piece after the first starts with a line break.
    private static bool AnyLaterPieceOpensWithLineBreak(
        List<Piece> original)
    {
        for (
            var index = 1;
            index < original.Count;
            index++)
        {
            if (original[index]
                    .Regular
                && StartsWithLineBreak(original[index].Text))
            {
                return true;
            }
        }

        return false;
    }

    // True when a regular piece before the last ends with a line break.
    private static bool AnyEarlierPieceEndsWithLineBreak(
        List<Piece> original)
    {
        for (
            var index = 0;
            index
                < original.Count - 1;
            index++)
        {
            if (original[index]
                    .Regular
                && EndsWithLineBreak(original[index].Text))
            {
                return true;
            }
        }

        return false;
    }

    // Where the rest a piece past the limit hands on goes: to the start of the next piece
    // when that is regular, goes on with the same text line and was cut from this one
    // between two words (a space on either side of the cut); else to a new piece after it.
    private static bool RestOpensANewPiece(
        Piece? next,
        Piece piece)
        => next is not
        {
            Regular: true
        }
            || EndsWithLineBreak(
                piece.Text)
            || StartsWithLineBreak(
                next.Text)
            || !(piece.Text.EndsWith(' ') || next.Text.StartsWith(' '));

    private static bool EndsWithLineBreak(
        string text)
    {
        var endsWithLineBreak
            = false;

        for (
            var index = 0;
            index < text.Length;
            index++)
        {
            endsWithLineBreak
                = false;

            if (text[index] == '\\'
                && index + 1
                    < text
                        .Length)
            {
                endsWithLineBreak
                    = text[index + 1] == 'n';

                index++;
            }
        }

        return endsWithLineBreak;
    }

    private static bool StartsWithLineBreak(
        string text)
        => text
            .StartsWith(
                "\\n",
                StringComparison.Ordinal)
            || text
                .StartsWith(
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
        var (
            lineCuts,
            wordCuts)
            = CutsOf(
                leadingLineBreaks: leadingLineBreaks,
                text: text);

        var lineCut
            = lineCuts
                .LastOrDefault(cut => cut <= room);

        if (lineCut > 0)
        {
            return lineCut;
        }

        var fitting
            = wordCuts
                .Where(cut => cut <= room)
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
            = (double)text
                .Length
                / PartsNeeded(
                    text.Length,
                    room,
                    roomAfter,
                    wordCuts);

        return fitting
            .MinBy(cut => Math.Abs(cut - share));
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

        for (
            var index = 0;
            index < text.Length;
            index++)
        {
            switch (text[index])
            {
                case '\\' when index + 1 < text.Length:
                {
                    var escapeStart
                        = index;

                    var lineBreak
                        = text[index + 1] == 'n';

                    // Past the escaped character: `\\` and `\"` start nothing, and what
                    // follows `\x`, `\u` or `\U` is hex digits, which neither break a line
                    // nor end a word.
                    index++;

                    if (lineBreak)
                    {
                        lineCuts
                            .Add(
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
                            < text
                                .Length)
                    {
                        wordCuts
                            .Add(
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

        lineCuts
            .RemoveAll(
                cut =>
                    !HasTextBesidesLineBreaks(
                        text[..cut])
                    || !HasTextBesidesLineBreaks(
                        text[cut..]));

        return (
            lineCuts,
            wordCuts);
    }

    // Where a `\n` escape cuts the text: after it, or, `leadingLineBreaks`, before the
    // break, which begins at the `\r` escape ending just before it when there is one.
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

    // Whether `text` holds anything but line breaks (`\n` and `\r` escapes).
    private static bool HasTextBesidesLineBreaks(
        string text)
    {
        for (
            var index = 0;
            index < text.Length;
            index++)
        {
            if (text[index] != '\\'
                || index + 1
                    >= text
                        .Length
                || text[index + 1] is not ('n' or 'r'))
            {
                return true;
            }

            index++;
        }

        return false;
    }

    // How many parts `length` characters need, cut after words as late as each part
    // allows: the first part has `room`, the rest `roomAfter`. At least two, since a part
    // is cut off only from a piece that does not fit.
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

        while (length - start > partRoom)
        {
            var next
                = wordCuts
                    .LastOrDefault(
                        cut =>
                            cut > start
                            && cut - start <= partRoom);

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

        return Math
            .Max(
                parts,
                2);
    }

    // How many of the pieces' lines run past the limit, and the longest line's length.
    private static (int Lines, int Longest) Overrun(
        int lineLimit,
        List<Piece> pieces,
        int suffixLength)
    {
        var lines
            = 0;

        var longest
            = 0;

        for (
            var index = 0;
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
                = Math
                    .Max(
                        longest,
                        length);
        }

        return (
            lines,
            longest);
    }

    // The length of piece `index`'s line: its prefix, the literal and, on the run's last
    // piece, what follows the chain on its line.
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
            if (SyntaxFactory
                    .ParseExpression(
                        piece.Literal) is not LiteralExpressionSyntax
                {
                    RawKind: (int)SyntaxKind.StringLiteralExpression
                } literal
                || literal
                    .ContainsDiagnostics)
            {
                return false;
            }

            after
                .Append(
                    literal
                        .Token
                        .ValueText);
        }

        return string
            .Equals(
                string
                    .Concat(
                        run
                            .Select(
                                piece =>
                                    piece
                                        .Token
                                        .ValueText)),
                after.ToString(),
                StringComparison.Ordinal);
    }

    // One piece of a run as the re-cut sees it: what opens its line, and its text, which for
    // a regular piece is the body between its quotes and for any other the whole token.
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

    // One piece's line: what comes before the literal on it (its indent, and `+ ` on a
    // continuation line) and what comes after.
    private readonly record struct PieceLine(
        string Prefix,
        string Suffix);
}
