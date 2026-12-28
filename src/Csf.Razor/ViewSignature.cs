using System.Collections.Immutable;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using RazorNode = Microsoft.AspNetCore.Razor.Language.Syntax.SyntaxNode;

namespace Csf.Razor;

/// <summary>What differs between two views, and where in the first.</summary>
internal sealed record ViewDifference(
    string What,
    TextSpan Span);

/// <summary>
/// Everything of a view that formatting must keep, in order: every character that is not
/// whitespace, and between them whether the page gets whitespace there. Two texts with the same
/// signature give the same page. It is read from the characters Razor writes
/// (<see cref="ViewStream"/>, <see cref="ViewLexer"/>) and from the C# around them
/// (<see cref="ViewFlow"/>), without <see cref="ViewReader"/>, the layout or what those two
/// take for granted of elements, so that where they are wrong it is not.
/// </summary>
/// <remarks>
/// What csf may change is listed here and nowhere else: the order of plain attributes
/// (<see cref="AreTheSameAttributes"/>), that of directives (<see cref="WithDirectivesInOrder"/>),
/// brackets around an expression, the <c>/</c> of a void element, quotes around the value in
/// front of a <c>/&gt;</c> (<see cref="WithQuotes(Entry, EntryAttribute)"/>), C# into csf's own form of the
/// same C#, more or less whitespace where there is some, and new whitespace beside the tag of a
/// block element. What a page has to be for that to be harmless is in <see cref="ViewFacts"/>
/// and, for those csf cannot see, in docs/formatting-spec.md.
/// </remarks>
internal sealed partial class ViewSignature
{
    private readonly ImmutableArray<Entry> _entries;

    private readonly bool _isOfVue;

    private readonly WrittenMarkup _markup;

    private readonly ICSharpPieces _pieces;

    private ViewSignature(
        ImmutableArray<Entry> entries,
        WrittenMarkup markup,
        ICSharpPieces pieces)
    {
        _entries
            = entries;

        _isOfVue
            = IsOfVue(entries);

        _markup
            = markup;

        _pieces
            = pieces;
    }

    /// <summary>
    /// The places in the first text where the two views are not the same. Gaps are told one by
    /// one; behind something that is lost or new nothing more is.
    /// <paramref name="mayReorder"/> says whether attributes may have been sorted.
    /// </summary>
    public static IReadOnlyList<ViewDifference> Differences(
        ViewSignature before,
        ViewSignature after,
        bool mayReorder)
    {
        Comparison comparison
            = new(
                before,
                after,
                mayReorder);

        comparison.Compare(
            before._entries,
            after._entries);

        return comparison.Differences();
    }

    public static ViewSignature Read(
        RazorNode root,
        string source,
        ICSharpPieces pieces)
    {
        ViewStream stream
            = new(source);

        stream.Read(root);

        var (entries,
             _)
            = ViewLexer.Read(
                stream,
                PageState.Behind(
                    stream.Id,
                    LastOutput.Start,
                    stream
                        .Facts
                        .CountsEveryCharacter
                        ? ViewLexer.PlainText
                        : null));

        // Whitespace alone is no page: such a view only sets something up.
        return new ViewSignature(
            entries.Any(IsWritten)
                ? entries
                : entries[..^1],
            new WrittenMarkup(source),
            pieces);
    }

    private static bool IsWritten(
        Entry entry)
        => entry.Kind is EntryKind.Expression
        or EntryKind.Tag
        or EntryKind.Verbatim
        or EntryKind.Word
        || !entry
            .Writes
            .IsEmpty
        || entry
            .Runs
            .Any(
                static run => run.Any(IsWritten));

    // The C# of a block in csf's form, which stand-ins without their numbers in it, what those
    // stand for, and the numbers of its runs in the order the C# has them.
    private (string Text, IReadOnlyList<string> Pieces, IReadOnlyList<int> Runs) Canonical(
        StreamItem item)
    {
        var code
            = Canonical(
                item.Code,
                item.PieceKind);

        StringBuilder text
            = new(item.Shell);

        List<string> pieces
            = [];

        List<int> runs
            = [];

        var start
            = 0;

        while (CodeText.Next(
            code,
            start) is { } next)
        {
            text
                .Append(
                    code[
                        start..next
                            .Span
                            .Start]
                        .Trim())
                .Append(' ')
                .Append(
                    next
                        .Kind
                        .ToString())
                .Append(' ');

            switch (next.Kind)
            {
                case CodeTextKind.Comment:
                {
                    pieces.Add(item.Comments[next.Index]);

                    break;
                }
                case CodeTextKind.Template:
                {
                    pieces.Add(item.Templates[next.Index]);

                    break;
                }
                default:
                {
                    runs.Add(next.Index);

                    break;
                }
            }

            start
                = next
                    .Span
                    .End;
        }

        return (text
                    .Append(code[start..].Trim())
                    .ToString(),
                pieces,
                runs);
    }

    private bool IsKept(
        ViewSignature after,
        Entry entry,
        Entry kept,
        bool mayReorder)
        => entry.Kind == kept.Kind
        && entry.Kind switch
        {
            EntryKind.Directive => Directive(entry)
                == after.Directive(kept),
            EntryKind.Expression => IsKept(
                entry.Item!,
                after,
                kept.Item!),
            EntryKind.Tag => entry.Text == kept.Text
                && (entry
                    .OpenEnd
                    .TrimEnd()
                    == kept
                        .OpenEnd
                        .TrimEnd()
                    && (entry.IsClosed == kept.IsClosed
                        || kept.IsClosed && entry.MayClose)
                    && AreTheSameAttributes(
                        entry.Attributes,
                        kept.Attributes,
                        mayReorder)
                    || kept is
                    {
                        Attributes.Length: > 0,
                        IsClosed: true,
                        OpenEnd: "",
                    }
                        && (entry.IsClosed || entry.IsVoid)
                        && AreTheSameAttributes(
                            WithQuotes(
                                entry,
                                kept.Attributes[^1]),
                            kept.Attributes,
                            mayReorder)),
            _ => entry.Text == kept.Text,
        };

    // An expression may gain brackets, not lose them.
    private bool IsKept(
        StreamItem expression,
        ViewSignature after,
        StreamItem kept)
        => (expression.Shell == kept.Shell
            || (expression.Shell,
                kept.Shell) is ("@",
                                "@()"))
        && (expression.Code == kept.Code
            || Canonical(
                expression.Code,
                PieceKind.Expression)
                == after.Canonical(
                    kept.Code,
                    PieceKind.Expression));

    private string Canonical(
        string code,
        PieceKind kind)
    {
        try
        {
            return _pieces.LayOut(
                code,
                kind,
                margin: 0,
                prefix: "",
                suffix: 0);
        }
        catch (UnreadableViewException)
        {
            return code;
        }
    }

    // Plain attributes may change places: each has a name and only one of its name, none is
    // glued to another or may go on in the next, none stands for more than itself, no value that
    // may do more than read stands beside another with C#, and the entries of a dictionary stay
    // in order.
    private static bool AreTheSameAttributes(
        ImmutableArray<EntryAttribute> attributes,
        ImmutableArray<EntryAttribute> kept,
        bool mayReorder)
        => attributes.SequenceEqual(kept)
        || mayReorder
            && attributes.All(
                static attribute => attribute is
                {
                    IsGlued: false,
                    IsOpen: false,
                    Name: not (":"
                        or "v-bind"
                        or "x-bind"),
                }
                    && !attribute
                        .Name
                        .StartsWith(
                            "v-bind.",
                            StringComparison.Ordinal)
                    && !attribute
                        .Code
                        .Contains(
                            ".Raw(",
                            StringComparison.Ordinal)
                    && (!attribute
                        .Name
                        .Contains('@')
                        || attribute
                            .Name
                            .StartsWith(
                                "@@",
                                StringComparison.Ordinal)))
            && attributes
                .DistinctBy(
                    static attribute => attribute.Name,
                    StringComparer.OrdinalIgnoreCase)
                .Count()
                == attributes.Length
            && (attributes.Count(
                static attribute => attribute
                    .Code
                    .Length
                    > 0)
                < 2
                || !attributes.Any(
                    static attribute => DoesMoreThanRead()
                        .IsMatch(attribute.Code)))
            && attributes
                .Select(static attribute => attribute.Name)
                .Where(IsDictionaryEntry)
                .SequenceEqual(
                    kept
                        .Select(static attribute => attribute.Name)
                        .Where(IsDictionaryEntry))
            && attributes
                .OrderBy(
                    static attribute => attribute.Text,
                    StringComparer.Ordinal)
                .SequenceEqual(
                    kept.OrderBy(
                        static attribute => attribute.Text,
                        StringComparer.Ordinal));

    [GeneratedRegex(
        """(?<!\bnameof\s*)(?<=[\w>]\s*)\(|\+\+|--|[^=!<>]=[^=>"']|\bawait\b""")]
    private static partial Regex DoesMoreThanRead();

    // A tag helper puts these in a dictionary one by one: the last one of a key counts, and a
    // link shows them in that order.
    private static bool IsDictionaryEntry(
        string name)
        => DictionaryEntry()
            .IsMatch(name);

    [GeneratedRegex(
        "^(asp-all-route-data$|asp-route-|params?(-|$)|view-data(-|$))",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex DictionaryEntry();

    // In front of a `/>` a value gets quotes: the last one, and one that was sorted there. With
    // C# in it that changes what a browser reads where the C# writes nothing, or a space.
    private ImmutableArray<EntryAttribute> WithQuotes(
        Entry tag,
        EntryAttribute lastKept)
        =>
        [
            ..tag
                .Attributes
                .Select(
                    (attribute,
                     index) => index
                         == tag
                             .Attributes
                             .Length
                             - 1
                         || attribute
                             .Code
                             .Length
                             == 0
                             && attribute.Name == lastKept.Name
                         ? WithQuotes(
                             attribute,
                             // The `/` of `value=a/>` is a part of the value to a browser alone.
                             isGlued: tag
                                 .OpenEnd
                                 .Length
                                 == 0
                                 && attribute
                                     .Text
                                     .EndsWith('/'))
                         : attribute),
        ];

    private EntryAttribute WithQuotes(
        EntryAttribute attribute,
        bool isGlued)
        => !isGlued
        && ValueWithoutQuotes()
            .IsMatch(attribute.Plain)
        // With C# in the name it is as long as it is written, in the text and not in `Plain`.
        && attribute
            .Plain
            .StartsWith(
                attribute.Name,
                StringComparison.Ordinal)
        && !NoExpression()
            .IsMatch(attribute.Code)
        && !_markup.IsIn(attribute.Code)
        ? attribute with
        {
            IsBare = false,
            IsOpen = false,
            Plain
                = Quoted(
                    attribute.Name,
                    attribute.Plain),
            Text
                = Quoted(
                    attribute.Name,
                    attribute.Text),
        }
        : attribute;

    [GeneratedRegex("""^[^=\s]+\s*=\s*[^\s"'][^\s"]*$""")]
    private static partial Regex ValueWithoutQuotes();

    // A comment, a statement, markup.
    [GeneratedRegex(
        @"@(\*|\{|<|:|(do|for|foreach|if|lock|switch|try|using|while)\b)")]
    private static partial Regex NoExpression();

    private static string Quoted(
        string name,
        string attribute)
    {
        var value
            = attribute.IndexOf(
                '=',
                name.Length)
            + 1;

        while (HtmlNames.IsWhitespace(attribute[value]))
        {
            value++;
        }

        return $"{attribute[..value]}\"{attribute[value..]}\"";
    }

    private static bool IsNothingToAScript(
        Entry entry)
        => entry.Kind is EntryKind.Comment
        or EntryKind.Directive
        or EntryKind.End
        or EntryKind.Mark
        || entry.Kind == EntryKind.Verbatim
            && entry
                .Text
                .StartsWith(
                    "<!--",
                    StringComparison.Ordinal);

    // `{{ }}` or an attribute that only Vue has.
    private static bool IsOfVue(
        IEnumerable<Entry> entries)
        => entries.Any(
            static entry => entry.Kind == EntryKind.Verbatim
                && entry
                    .Text
                    .StartsWith(
                        "{{",
                        StringComparison.Ordinal)
                || entry.Kind == EntryKind.Tag
                    && entry
                        .Attributes
                        .Any(
                            static attribute => DirectiveOfVue()
                                .IsMatch(attribute.Name))
                || entry
                    .Runs
                    .Any(
                        static run => IsOfVue(run)));

    [GeneratedRegex(
        "^(v-|:|@@)",
        RegexOptions.IgnoreCase)]
    private static partial Regex DirectiveOfVue();

    [GeneratedRegex(@"\b(foreach|for|while|do)\b")]
    private static partial Regex Loop();

    private static bool MayEndAnElement(
        Entry entry)
        => IsWritingElements(entry)
        || entry is
        {
            IsFreeBehind: false,
            Kind: EntryKind.Tag,
        }
            && (entry.Name[0] == '/'
                || entry.IsClosed
                || entry.IsVoid)
            && !IsLineBreak(entry);

    private static bool MayStartAnElement(
        Entry entry)
        => IsWritingElements(entry)
        || entry is
        {
            IsFreeBefore: false,
            Kind: EntryKind.Tag,
        }
            && entry.Name[0] != '/'
            && !IsLineBreak(entry);

    private static bool IsWritingElements(
        Entry entry)
        => entry.Kind == EntryKind.Code
        || entry.Kind == EntryKind.Expression
            && WrittenMarkup.IsWrittenBy(entry.Text);

    private static bool IsLineBreak(
        Entry entry)
        => entry
            .Name
            .Equals(
                "br",
                StringComparison.OrdinalIgnoreCase);

    private static string Shown(
        Entry? entry)
        => (entry?.Kind switch
        {
            EntryKind.Code => "a block of C#",
            EntryKind.End => "the end",
            EntryKind.Tag => string.Join(
                ' ',
                [
                    entry!.Text,
                    ..entry
                        .Attributes
                        .Select(static attribute => attribute.Text),
                ])
                + ">",
            null => "nothing",
            _ => entry!.Text,
        })
            .ReplaceLineEndings(" ");

    // Directives in a row may change places, but for those that act on the ones before them and
    // two `@inject` of one name, where the last counts.
    private ImmutableArray<Entry> WithDirectivesInOrder(
        ImmutableArray<Entry> entries)
    {
        var ordered
            = ImmutableArray.CreateBuilder<Entry>(entries.Length);

        for (var index = 0;
             index < entries.Length;)
        {
            var run
                = entries
                    .Skip(index)
                    .TakeWhile(
                        static entry => entry.Kind == EntryKind.Directive)
                    .ToList();

            if (run.Count == 0)
            {
                ordered.Add(entries[index]);

                index++;

                continue;
            }

            static string Injected(
                Entry directive)
                => directive
                    .Text
                    .StartsWith(
                        "@inject",
                        StringComparison.Ordinal)
                ? directive
                    .Text
                    .TrimEnd()
                    .Split()[^1]
                : "";

            bool ActsOnOthers(
                Entry directive)
                => directive
                    .Text
                    .Contains(
                        "agHelper",
                        StringComparison.Ordinal)
                || Injected(directive) is
                {
                    Length: > 0,
                } name
                    && run.Count(
                        other => Injected(other)
                            == name)
                        > 1;

            ordered.AddRange(
                run.Where(ActsOnOthers));

            ordered.AddRange(
                run
                    .Where(
                        directive => !ActsOnOthers(directive))
                    .OrderBy(
                        Directive,
                        StringComparer.Ordinal));

            index
                += run.Count;
        }

        return ordered.ToImmutable();
    }

    // Its tokens, a space where there was whitespace; a string is one token.
    private string Directive(
        Entry directive)
    {
        StringBuilder text
            = new();

        foreach (var token in SyntaxFactory.ParseTokens(directive.Text))
        {
            text
                .Append(
                    token.HasLeadingTrivia
                        ? $" {token.LeadingTrivia.ToString().Trim()}"
                        : "")
                .Append(token.Text)
                .Append(
                    token.HasTrailingTrivia
                        ? $" {token.TrailingTrivia.ToString().Trim()}"
                        : "");
        }

        return text
            .ToString()
            .TrimEnd();
    }

    // First what the two hold, one by one; then the gaps, since what stood in front of a place
    // may stand elsewhere in the second text.
    private sealed class Comparison(
        ViewSignature before,
        ViewSignature after,
        bool mayReorder)
    {
        private readonly List<ViewDifference> _differences
            = [];

        // The two texts between the last word and the place that is compared.
        private WordGap _gap;

        // Of the runs of markup of the block that is compared.
        private ElementGaps _gapsAtEnd;

        private readonly List<(Entry Before, Entry After)> _kept
            = [];

        private WordGap _keptGap;

        // The number of a stream or a block in the second text, by the one in the first.
        private readonly Dictionary<int, int> _streams
            = new()
            {
                [0] = 0,
            };

        // Whether all of the two is the same but for gaps.
        public bool Compare(
            ImmutableArray<Entry> entries,
            ImmutableArray<Entry> kept)
        {
            entries
                = before.WithDirectivesInOrder(entries);

            kept
                = after.WithDirectivesInOrder(kept);

            var gaps
                = ElementGaps.None;

            for (var index = 0;
                 index
                     < Math.Max(
                         entries.Length,
                         kept.Length);
                 index++)
            {
                var entry
                    = index < entries.Length
                    ? entries[index]
                    : null;

                var other
                    = index < kept.Length
                    ? kept[index]
                    : null;

                if (entry is null
                    || other is null
                    || !before.IsKept(
                        after,
                        entry,
                        other,
                        mayReorder))
                {
                    _differences.Add(
                        new ViewDifference(
                            $"{Shown(entry)} became {Shown(other)}",
                            entry?.Span
                                ?? entries.LastOrDefault()?.Span
                                ?? default));

                    return false;
                }

                _kept.Add(
                    (entry,
                     other));

                gaps
                    = Behind(
                        gaps,
                        entry.IsBehindLineBreak,
                        other.IsBehindLineBreak);

                if (gaps.HasFlag(ElementGaps.Changed)
                    && MayStartAnElement(entry)
                    && before._isOfVue)
                {
                    _differences.Add(
                        new ViewDifference(
                            $"the gap before {Shown(entry)} has a line break or no longer has",
                            entry.Span));
                }

                _gap
                    = _gap.With(entry);

                _keptGap
                    = _keptGap.With(other);

                if (WordGap.IsShown(entry))
                {
                    if (_gap.IsJoined(entry)
                        != _keptGap.IsJoined(other))
                    {
                        _differences.Add(
                            new ViewDifference(
                                $"the whitespace before {Shown(entry)} joins the words or no longer does",
                                entry.Span));
                    }

                    _gap
                        = WordGap.Behind(entry);

                    _keptGap
                        = WordGap.Behind(other);
                }

                var gapsAtEnd
                    = entry.Kind == EntryKind.End
                    ? _gapsAtEnd | gaps
                    : _gapsAtEnd;

                _gapsAtEnd
                    = ElementGaps.None;

                if (!CompareRuns(
                    entry,
                    other))
                {
                    return false;
                }

                if (entry.Kind == EntryKind.Code)
                {
                    // What is behind the block may be behind an element in it, or behind what
                    // stands in front of the block when that writes nothing.
                    gaps
                        |= _gapsAtEnd
                        | (entry
                            .Writes
                            .IsEmpty
                            ? ElementGaps.None
                            : ElementGaps.Without);

                    if (_gapsAtEnd.HasFlag(ElementGaps.Changed)
                        && before._isOfVue
                        && Loop()
                            .IsMatch(
                                entry
                                    .Item!
                                    .Code))
                    {
                        _differences.Add(
                            new ViewDifference(
                                "the gap at the end of a loop has a line break or no longer has",
                                entry.Span));
                    }
                }
                else if (!IsNothingToAScript(entry))
                {
                    gaps
                        = MayEndAnElement(entry)
                        ? ElementGaps.Without
                        : ElementGaps.None;
                }

                _gapsAtEnd
                    = gapsAtEnd;
            }

            return true;
        }

        // More whitespace behind an element, on each way that leads there.
        private static ElementGaps Behind(
            ElementGaps gaps,
            bool hasLineBreak,
            bool keepsLineBreak)
            => (hasLineBreak,
                keepsLineBreak) switch
            {
                (false,
                 false) => gaps,
                _ when gaps == ElementGaps.None => gaps,
                (true,
                 true) => ElementGaps.With,
                // One of the two has a line break now, whatever stood in front.
                _ => (gaps.HasFlag(ElementGaps.Without)
                    || gaps.HasFlag(ElementGaps.Changed)
                    ? ElementGaps.Changed
                    : ElementGaps.None)
                    | (gaps.HasFlag(ElementGaps.With)
                        ? ElementGaps.With
                        : ElementGaps.None),
            };

        private bool CompareRuns(
            Entry entry,
            Entry kept)
        {
            if (entry.Kind is not (EntryKind.Code or EntryKind.Section))
            {
                return true;
            }

            _streams[
                entry
                    .Item!
                    .Id]
                = kept
                    .Item!
                    .Id;

            // csf's rewrites may have moved the runs with the C# around them.
            List<(int Run, int KeptRun)> runs
                =
                [
                    (0,
                     0),
                ];

            if (entry.Kind == EntryKind.Code)
            {
                var code
                    = before.Canonical(entry.Item);

                var keptCode
                    = after.Canonical(kept.Item);

                if (code.Text != keptCode.Text
                    || !code
                        .Pieces
                        .SequenceEqual(keptCode.Pieces))
                {
                    _differences.Add(
                        new ViewDifference(
                            "the C# changed",
                            entry.Span));

                    return false;
                }

                runs
                    =
                    [
                        ..code
                            .Runs
                            .Zip(keptCode.Runs),
                    ];
            }

            foreach (var (run, keptRun) in runs)
            {
                _streams[
                    entry
                        .Item
                        .Runs[run]
                        .Id]
                    = kept
                        .Item
                        .Runs[keptRun]
                        .Id;
            }

            return runs.TrueForAll(
                pair => Compare(
                    entry.Runs[pair.Run],
                    kept.Runs[pair.KeptRun]));
        }

        public List<ViewDifference> Differences()
        {
            foreach (var (entry, other) in _kept)
            {
                if (GapDifference(
                    entry,
                    other) is { } gap)
                {
                    _differences.Add(
                        new ViewDifference(
                            $"the whitespace before {Shown(entry)} {gap}",
                            entry.Span));
                }
            }

            return _differences;
        }

        // Null when both have a gap, or neither.
        private string? GapDifference(
            Entry entry,
            Entry kept)
            => entry.Kind switch
            {
                EntryKind.Code => entry
                    .Writes
                    .Select(
                        write => kept
                            .Writes
                            .TryGetValue(
                                write.Key,
                                out var state)
                            ? GapDifference(
                                write.Value,
                                state,
                                isBlock: false)
                            : "changed")
                    .FirstOrDefault(
                        static difference => difference is not null),
                EntryKind.Comment
                    or EntryKind.Directive
                    or EntryKind.Mark
                    or EntryKind.Section => null,
                _ => GapDifference(
                    entry.State,
                    kept.State,
                    isBlock: entry.IsFreeBefore),
            };

        // For each way that leads there. A block element starts a line of its own whatever is
        // written beside it, so whitespace may be added there.
        private string? GapDifference(
            PageState state,
            PageState kept,
            bool isBlock)
        {
            if (state is
                {
                    MayBeClosed: false,
                    Open: not null,
                })
            {
                return null;
            }

            if (state
                .Last
                .Length
                != kept
                    .Last
                    .Length)
            {
                return "changed";
            }

            foreach (var last in state.Last)
            {
                var stream
                    = _streams.GetValueOrDefault(
                        last.Stream,
                        -1);

                if (kept
                    .Last
                    .FirstOrDefault(
                        other => other.Stream == stream
                            && other.Number == last.Number) is not { } keptLast)
                {
                    return "changed";
                }

                var isFree
                    = (last.IsBlock || isBlock)
                    && keptLast.Gap > last.Gap;

                if (last.Gap != keptLast.Gap
                    && !isFree)
                {
                    return keptLast.Gap > last.Gap
                        ? "is new"
                        : "is lost";
                }
            }

            return null;
        }
    }

    // The whitespace between an element and a place behind it, in both texts: a script such as Vue
    // drops it where there is a line break in it.
    [Flags]
    private enum ElementGaps
    {
        None = 0,
        Without = 1,
        With = 2,
        Changed = 4,
    }

    /// <summary>
    /// What stands between two words: a browser shows a space between two characters of
    /// Chinese, and drops a line break there.
    /// </summary>
    private readonly partial record struct WordGap(
        char Last,
        bool HasLineBreak)
    {
        public static WordGap Behind(
            Entry word)
            => new(
                TextOf(word)[^1],
                HasLineBreak: false);

        public bool IsJoined(
            Entry word)
            => HasLineBreak
            && Last != default
            && HtmlNames.JoinsOverALineBreak(
                Last,
                TextOf(word)[0]);

        private static string TextOf(
            Entry entry)
            => IsBreak(entry)
            ? "\u200B"
            : entry.Kind == EntryKind.Expression
                ? "\uFFFC"
                : WebUtility.HtmlDecode(
                    ZeroWidthName()
                        .Replace(
                            entry.Text,
                            "\u200B"));

        [GeneratedRegex("&(ZeroWidth|Negative[A-Z][A-Za-z]+)Space;")]
        private static partial Regex ZeroWidthName();

        // C# writes some text, and a `<wbr>` is a character to a browser.
        public static bool IsShown(
            Entry entry)
            => entry.Kind is EntryKind.Expression or EntryKind.Word
            || IsBreak(entry);

        private static bool IsBreak(
            Entry entry)
            => entry.Kind == EntryKind.Tag
            && entry
                .Name
                .Equals(
                    "wbr",
                    StringComparison.OrdinalIgnoreCase);

        // A tag in a sentence is passed over; anything else shows, or may.
        public WordGap With(
            Entry entry)
            => entry.Kind is EntryKind.Word
            or EntryKind.Comment
            or EntryKind.Expression
            or EntryKind.Directive
            or EntryKind.Mark
            || entry is
            {
                Kind: EntryKind.Tag,
                IsFreeBefore: false,
            }
            ? this with
            {
                HasLineBreak
                    = HasLineBreak || entry.IsBehindLineBreak,
            }
            : default;
    }
}
