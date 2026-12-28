using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Razor;

internal enum GapKind
{
    None,
    /// <summary>On some of the ways that lead there.</summary>
    Sometimes,
    Always,
}

/// <summary>
/// What may have been written last where a place in the page is reached, and whether whitespace
/// was written behind it: an entry by the stream it is in and its number there, C# that may
/// write by its block, or the start of the page.
/// </summary>
/// <param name="IsBlock">
/// It is the tag of a block element, behind which whitespace may be added.
/// </param>
internal sealed record LastOutput(
    int Stream,
    int Number,
    GapKind Gap,
    bool IsBlock)
{
    /// <summary>Nothing has been written.</summary>
    public const int Start
        = -1;
}

/// <summary>
/// The page at a place: what may stand in front of it, one for each way through the C# that
/// ends in another output.
/// </summary>
/// <param name="Open">
/// What is still open, where every character counts: an element that keeps its whitespace, by
/// its name, with the number of open ones of that name in front of it if an attribute says so;
/// <see cref="ViewLexer.Tag"/> or <see cref="ViewLexer.PlainText"/>; else null.
/// </param>
internal sealed record PageState(
    ImmutableArray<LastOutput> Last,
    string? Open)
{
    /// <summary>
    /// The <c>svg</c>, <c>math</c> or <c>title</c> that is open, in which the names of HTML mean
    /// nothing.
    /// </summary>
    public string? Foreign { get; init; }

    /// <summary>On some way that leads there <see cref="Open"/> is not: a gap counts.</summary>
    public bool MayBeClosed { get; init; }

    public static PageState Behind(
        int stream,
        int number,
        string? open,
        bool isBlock = false)
        => new(
            [
                new LastOutput(
                    stream,
                    number,
                    GapKind.None,
                    isBlock),
            ],
            open);

    public bool IsTheSameAs(
        PageState other)
        => Open == other.Open
        && Foreign == other.Foreign
        && MayBeClosed == other.MayBeClosed
        && Last.SequenceEqual(other.Last);

    /// <summary>The state where this way and the other come together.</summary>
    public PageState With(
        PageState other)
    {
        var last
            = Last.ToBuilder();

        foreach (var output in other.Last)
        {
            var index
                = 0;

            while (index < last.Count
                && (last[index].Stream,
                    last[index].Number)
                    != (output.Stream,
                        output.Number))
            {
                index++;
            }

            if (index == last.Count)
            {
                last.Add(output);
            }
            else if (last[index].Gap != output.Gap)
            {
                last[index]
                    = output with
                    {
                        Gap = GapKind.Sometimes,
                    };
            }
        }

        return new PageState(
            last.Count == Last.Length
                && last.SequenceEqual(Last)
                ? Last
                : last.ToImmutable(),
            Deeper(
                Open,
                other.Open))
        {
            Foreign
                = Foreign ?? other.Foreign,
            MayBeClosed
                = MayBeClosed
                || other.MayBeClosed
                || Open is null != other.Open is null,
        };
    }

    // The number in front of a name is one digit.
    private static string? Deeper(
        string? open,
        string? other)
        => open is not null
        && other is not null
        && !open.Contains(ViewLexer.In)
        && other.Contains(ViewLexer.In)
        ? other
        : open is not null
            && other is not null
            && char.IsAsciiDigit(open[0])
            && open
                .AsSpan(1)
                .SequenceEqual(
                    other.AsSpan(1))
            && other[0] > open[0]
            ? other
            : open ?? other;

    public PageState WithGap()
        => Last.All(
            static output => output.Gap == GapKind.Always)
        ? this
        : this with
        {
            Last
                =
                [
                    ..Last.Select(
                        static output => output with
                        {
                            Gap = GapKind.Always,
                        }),
                ],
        };
}

internal enum EntryKind
{
    /// <summary>C#, whose runs of markup are entries of their own.</summary>
    Code,
    Comment,
    Directive,
    /// <summary>The end of a page, a section or a run of markup.</summary>
    End,
    Expression,
    Mark,
    Section,
    /// <summary>A tag, whose attributes are parts of their own.</summary>
    Tag,
    /// <summary>Characters that count one by one: a script, an HTML comment.</summary>
    Verbatim,
    Word,
}

/// <summary>One attribute as written, or what stands between attributes.</summary>
/// <param name="Code">All the C# in it.</param>
/// <param name="IsBare">
/// It has a value without quotes, or is C# with a string that may end in one: what stands right
/// behind it is a part of it.
/// </param>
/// <param name="IsGlued">No whitespace parts it from what stands in front of it.</param>
/// <param name="IsOpen">
/// What stands behind it may become a part of it: a value without quotes whose C# writes
/// nothing, or a <c>/</c> or <c>=</c> at its end.
/// </param>
/// <param name="Plain">It with <see cref="ViewFacts.Code"/> for each piece of C#.</param>
internal sealed record EntryAttribute(
    string Code,
    bool IsBare,
    bool IsGlued,
    bool IsOpen,
    string Name,
    string Plain,
    string Text);

/// <summary>One thing the page or the C# holds.</summary>
/// <param name="IsBehindLineBreak">There is a line break in the whitespace in front of it.</param>
/// <param name="IsClosed">A tag that ends in <c>/&gt;</c>.</param>
/// <param name="IsFreeBefore">Whitespace may be added in front of it.</param>
/// <param name="IsFreeBehind">Whitespace may be added behind it.</param>
/// <param name="IsVoid">It has no content and no end tag.</param>
/// <param name="MayClose">A <c>/</c> in front of its <c>&gt;</c> says nothing.</param>
/// <param name="Name">A tag's name, with the <c>/</c> of an end tag.</param>
/// <param name="OpenEnd">
/// What stands between its last attribute and its <c>&gt;</c>, where a value may go on in it.
/// </param>
/// <param name="State">The page in front of it.</param>
internal sealed record Entry(
    EntryKind Kind,
    TextSpan Span,
    PageState State,
    string Text,
    ImmutableArray<EntryAttribute> Attributes = default,
    bool IsBehindLineBreak = false,
    bool IsClosed = false,
    bool IsFreeBefore = false,
    bool IsFreeBehind = false,
    StreamItem? Item = null,
    bool IsVoid = false,
    bool MayClose = false,
    string Name = "",
    string OpenEnd = "")
{
    /// <summary>The runs of C#, the one body of a section.</summary>
    public ImmutableArray<ImmutableArray<Entry>> Runs { get; init; }
        = [];

    /// <summary>The page at each place where C# may write to it itself, by its number.</summary>
    public ImmutableSortedDictionary<int, PageState> Writes { get; init; }
        = ImmutableSortedDictionary<int, PageState>.Empty;
}

/// <summary>
/// Reads what Razor writes as a browser does: tags from <c>&lt;</c> to <c>&gt;</c>, whatever
/// the parser took them for, words, gaps, and the elements whose content counts character by
/// character, from the start tag to the first end tag of that name, wherever the two stand.
/// </summary>
internal sealed partial class ViewLexer
{
    /// <summary>In front of the name of a text element in the open one.</summary>
    public const char In
        = '|';

    /// <summary>A page without any tag: its line breaks are its layout.</summary>
    public const string PlainText
        = "*";

    /// <summary>A tag that a run of markup leaves open.</summary>
    public const string Tag
        = "<";

    // Tags in them are text to a browser.
    private static readonly ImmutableArray<string> Texts
        =
        [
            "iframe",
            "noembed",
            "noframes",
            "noscript",
            "script",
            "style",
            "textarea",
            "title",
            "xmp",
        ];

    private readonly List<(string Name, TagFacts Facts)> _elements
        = [];

    private readonly ImmutableArray<Entry>.Builder _entries
        = ImmutableArray.CreateBuilder<Entry>();

    private readonly ViewFacts _facts;

    private bool _isBehindLineBreak;

    private readonly string _source;

    private PageState _state;

    private readonly int _stream;

    private readonly StringBuilder _word
        = new();

    private int _wordStart;

    private ViewLexer(
        ViewStream stream,
        PageState state)
    {
        _facts
            = stream.Facts;

        _source
            = stream.Source;

        _state
            = state;

        _stream
            = stream.Id;
    }

    /// <summary>
    /// What is open behind C# that may write to the page: a string in it may hold the start tag
    /// of an element that keeps its whitespace, or the end tag.
    /// </summary>
    public static string? OpenBehind(
        string code,
        string? open)
    {
        foreach (Match tag in TagInCode()
            .Matches(code))
        {
            var name
                = tag
                    .Groups["name"]
                    .Value;

            if (tag
                .Groups["end"]
                .Success)
            {
                // One that nests in itself has the number of open ones in front of its name.
                open
                    = open is null
                    || !name.Equals(
                        open.TrimStart('1'),
                        StringComparison.OrdinalIgnoreCase)
                    ? open
                    : null;
            }
            else if (tag
                .Groups["style"]
                .Success)
            {
                open
                    ??= $"1{name}";
            }
            else if (HtmlNames.IsVerbatim(name))
            {
                open
                    ??= name;
            }
        }

        return open;
    }

    // The end tag of any element, and a start tag that keeps its whitespace by its name or says so.
    [GeneratedRegex(
        """<(?<end>/)(?<name>[a-z][\w:-]*)|<(?<name>[a-z][\w:-]*)\b([^<>]*(?<style>white-space)\s*:(?!\s*(normal|nowrap)\b))?""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex TagInCode();

    /// <summary>The entries of a stream, and the page behind it.</summary>
    public static (ImmutableArray<Entry> Entries, PageState End) Read(
        ViewStream stream,
        PageState start)
    {
        ViewLexer lexer
            = new(
                stream,
                start);

        lexer.Read(stream.Items);

        lexer
            ._entries
            .Add(
                new Entry(
                    EntryKind.End,
                    new TextSpan(
                        stream
                            .Items
                            .Count
                            == 0
                            ? 0
                            : stream
                                .Items[^1]
                                .Span
                                .End,
                        0),
                    lexer._state,
                    "the end",
                    IsBehindLineBreak: lexer._isBehindLineBreak));

        return (lexer
                    ._entries
                    .ToImmutable(),
                lexer._state);
    }

    private void Read(
        IReadOnlyList<StreamItem> items)
    {
        // Where the next character is: a tag or a comment may end inside a later item.
        var place
            = (Item: 0,
               Position: items.Count == 0
                   ? 0
                   : items[0]
                       .Span
                       .Start);

        while (place.Item < items.Count)
        {
            var item
                = items[place.Item];

            if (item.Kind == StreamItemKind.Text
                && place.Position
                    < item
                        .Span
                        .End)
            {
                place
                    = ReadCharacter(
                        items,
                        place);

                continue;
            }

            if (item.Kind is not (StreamItemKind.Text
                or StreamItemKind.Whitespace))
            {
                if (_state.Open?[0]
                    == Tag[0])
                {
                    place
                        = ReadRestOfTag(
                            items,
                            place);

                    continue;
                }

                // A directive writes nothing, so the text around it is one.
                if (_state.Open is null
                    || item.Kind != StreamItemKind.Directive)
                {
                    EndWord();
                }

                ReadItem(item);
            }

            place
                = Behind(
                    items,
                    place);
        }

        EndWord();
    }

    private (int Item, int Position) ReadCharacter(
        IReadOnlyList<StreamItem> items,
        (int Item, int Position) place)
    {
        var span
            = items[place.Item].Span;

        var position
            = place.Position;

        if (_state.Open?[0]
            == Tag[0])
        {
            return ReadRestOfTag(
                items,
                place);
        }

        if (_state.Open is { } open)
        {
            // In an element that keeps its whitespace, one whose content is text to a browser: an
            // end tag there is none.
            if (open.IndexOf(In) is >= 0 and var inner)
            {
                if (IsTag(
                    $"</{open[(inner + 1)..]}",
                    position,
                    span))
                {
                    _state
                        = _state with
                        {
                            Open = open[..inner],
                        };
                }

                AddToWord(position);

                return (place.Item,
                        position + 1);
            }

            var isCounted
                = char.IsAsciiDigit(open[0]);

            var name
                = isCounted
                ? open[1..]
                : open;

            // The first end tag of its name closes it, whatever stands around that tag. C# in
            // the name of an end tag is text to Razor, and to a browser no end.
            var isEnd
                = open != PlainText
                && !name.Contains('@')
                && IsTag(
                    $"</{name}",
                    position,
                    span)
                && EndsName(
                    position
                        + 2
                        + name.Length);

            if (isEnd
                && open[0] is not (> '1' and <= '9'))
            {
                EndWord();

                _state
                    = _state with
                    {
                        MayBeClosed = false,
                        Open = null,
                    };

                return ReadTag(
                    items,
                    place);
            }

            if (isCounted
                && _source[position] == '<'
                && Texts.FirstOrDefault(
                    text => IsTag(
                        $"<{text}",
                        position,
                        span)) is { } textName)
            {
                _state
                    = _state with
                    {
                        Open = $"{open}{In}{textName}",
                    };
            }

            // Behind nine open ones no more are counted, and it stays open.
            if (isCounted
                && open[0] < '9'
                && (isEnd
                    || IsTag(
                        $"<{name}",
                        position,
                        span)))
            {
                _state
                    = _state with
                    {
                        Open = $"{(char)(open[0] + (isEnd ? -1 : 1))}{name}",
                    };
            }

            AddToWord(position);

            return (place.Item,
                    position + 1);
        }

        if (HtmlNames.IsWhitespace(_source[position]))
        {
            EndWord();

            _isBehindLineBreak
                |= _source[position] == '\n';

            _state
                = _state.WithGap();

            return (place.Item,
                    position + 1);
        }

        var terminator
            = StartsWith(
                position,
                span,
                "<!--")
            ? "-->"
            : StartsWith(
                position,
                span,
                "<![CDATA[")
                ? "]]>"
                : StartsWith(
                    position,
                    span,
                    "<?")
                    || StartsWith(
                        position,
                        span,
                        "<!doctype")
                    ? ">"
                    : null;

        if (terminator is not null)
        {
            return ReadUpTo(
                items,
                place,
                terminator);
        }

        if (StartsWith(
            position,
            span,
            "{{")
            && EndOfInterpolation(
                items,
                place) is { } end)
        {
            EndWord();

            Add(
                EntryKind.Verbatim,
                TextSpan.FromBounds(
                    position,
                    end.Position),
                _source[position..end.Position]);

            Written();

            return end;
        }

        if (IsTagStart(
            _source,
            span.End,
            position))
        {
            return ReadTag(
                items,
                place);
        }

        // `</ x` and `<! x` are comments to a browser, whatever tag gives the `>` they end at.
        if (StartsWith(
            position,
            span,
            "</")
            || StartsWith(
                position,
                span,
                "<!"))
        {
            return ReadUpTo(
                items,
                place,
                ">");
        }

        AddToWord(position);

        return (place.Item,
                position + 1);
    }

    // What a run of markup left of a tag goes on in the next.
    private (int Item, int Position) ReadRestOfTag(
        IReadOnlyList<StreamItem> items,
        (int Item, int Position) place)
    {
        var quote
            = _state
                .Open!
                .Length
            > 1
            ? _state.Open[1]
            : '\0';

        var start
            = place.Position;

        for (;
             place.Item < items.Count;
             place
                 = Behind(
                     items,
                     place))
        {
            var item
                = items[place.Item];

            if (item.Kind != StreamItemKind.Text)
            {
                continue;
            }

            for (var position
                     = Math.Max(
                         item
                             .Span
                             .Start,
                         start);
                 position
                     < item
                         .Span
                         .End;
                 position++)
            {
                var character
                    = _source[position];

                if (quote != '\0')
                {
                    quote
                        = character == quote
                        ? '\0'
                        : quote;
                }
                else if (character is '"' or '\'')
                {
                    quote
                        = character;
                }
                else if (character == '>')
                {
                    Add(
                        EntryKind.Verbatim,
                        TextSpan.FromBounds(
                            start,
                            position + 1),
                        _source[
                            start..(position + 1)]);

                    _state
                        = _state with
                        {
                            MayBeClosed = false,
                            Open = null,
                        };

                    Written();

                    return (place.Item,
                            position + 1);
                }
            }
        }

        Add(
            EntryKind.Verbatim,
            TextSpan.FromBounds(
                start,
                place.Position),
            _source[start..place.Position].TrimEnd());

        _state
            = _state with
            {
                Open
                    = quote == '\0'
                    ? Tag
                    : $"{Tag}{quote}",
            };

        Written();

        return place;
    }

    private void AddToWord(
        int position)
    {
        if (_word.Length == 0)
        {
            _wordStart
                = position;
        }

        _word.Append(_source[position]);
    }

    private (int Item, int Position) ReadTag(
        IReadOnlyList<StreamItem> items,
        (int Item, int Position) place)
    {
        EndWord();

        TagReader tag
            = new(_source);

        var start
            = place.Position;

        // Behind the `<`.
        place
            = (place.Item,
               start + 1);

        var isWhole
            = false;

        var holdsTag
            = false;

        // `<p@* 1 *@re>` is a `<pre>`.
        var isCut
            = false;

        for (;
             place.Item < items.Count
                 && !isWhole;)
        {
            var item
                = items[place.Item];

            if (item.Kind == StreamItemKind.Text)
            {
                while (place.Position
                    < item
                        .Span
                        .End
                    && !isWhole)
                {
                    isWhole
                        = tag.Read(_source[place.Position]);

                    place
                        = (place.Item,
                           place.Position + 1);
                }

                if (isWhole)
                {
                    break;
                }
            }
            // Whitespace Razor drops, as behind a block of C#, sets nothing apart in the tag.
            else if (item.Kind != StreamItemKind.Whitespace)
            {
                isCut
                    |= item.Kind == StreamItemKind.Comment
                    && item
                        .Span
                        .Start
                        == start
                            + 1
                            + tag
                                .Name
                                .Length
                    && !EndsName(
                        item
                            .Span
                            .End);

                tag.ReadCode(item.Span);

                holdsTag
                    |= HoldsTag(item);
            }

            place
                = Behind(
                    items,
                    place);
        }

        tag.EndAttribute();

        var name
            = tag
                .Name
                .TrimStart('/');

        var isEnd
            = tag
                .Name
                .StartsWith('/');

        // The end tag of the element that is foreign stands in the page around it.
        if (isEnd
            && name.Equals(
                _state.Foreign,
                StringComparison.OrdinalIgnoreCase))
        {
            _state
                = _state with
                {
                    Foreign = null,
                };
        }

        var facts
            = isEnd
            ? FactsOfEnd(name)
            : _facts.OfStartTag(
                tag.Attributes,
                tag.IsClosed,
                name);

        var isVoid
            = _state.Foreign is null
            && _facts.IsVoid(name);

        if (!isWhole
            || isCut
            || _state.Foreign is not null)
        {
            facts
                = facts with
                {
                    IsFreeBeside = false,
                    IsFreeInside = false,
                    KeepsContent
                        = facts.KeepsContent || isCut,
                };
        }

        if (!isEnd
            && !isVoid
            && !tag.IsClosed)
        {
            _elements.Add(
                (name,
                 facts));
        }

        var isOpenEnd
            = IsOpenEnd(tag.Attributes);

        var isFreeBehind
            = isEnd || isVoid
            ? facts.IsFreeBeside
            : facts.IsFreeInside;

        _entries.Add(
            new Entry(
                EntryKind.Tag,
                TextSpan.FromBounds(
                    start,
                    place.Position),
                _state,
                holdsTag
                    ? _source[start..place.Position]
                    : $"<{tag.Name}{(isWhole ? "" : " without its end")}",
                [
                    ..tag.Attributes,
                ],
                _isBehindLineBreak,
                tag.IsClosed,
                IsFreeBefore: isEnd
                    ? facts.IsFreeInside
                    : facts.IsFreeBeside,
                IsFreeBehind: isFreeBehind,
                IsVoid: isVoid,
                MayClose: isVoid && !isOpenEnd,
                Name: tag.Name,
                OpenEnd: isOpenEnd
                    ? tag.End
                    : ""));

        Written(isBlock: isFreeBehind);

        if (!isWhole)
        {
            _state
                = _state with
                {
                    Open
                        = tag.Quote == '\0'
                        ? Tag
                        : $"{Tag}{tag.Quote}",
                };

            return place;
        }

        if (isEnd)
        {
            _state
                = _state with
                {
                    Foreign
                        = name.Equals(
                            "foreignObject",
                            StringComparison.OrdinalIgnoreCase)
                        ? "svg"
                        : _state.Foreign,
                };

            return place;
        }

        if (tag.IsClosed || isVoid)
        {
            return place;
        }

        _state
            = _state with
            {
                Foreign
                    = name.ToUpperInvariant() switch
                    {
                        "MATH"
                            or "SVG"
                            or "TITLE" => _state.Foreign ?? name,
                        "FOREIGNOBJECT" => null,
                        _ => _state.Foreign,
                    },
                Open
                    = !facts.KeepsContent
                    ? null
                    : HtmlNames.IsVerbatim(name)
                        || name.Equals(
                            "option",
                            StringComparison.OrdinalIgnoreCase)
                        ? name
                        : $"1{name}",
            };

        return place;
    }

    // Behind the name of an end tag: with C# or a comment there, the name may go on in what
    // follows.
    private bool EndsName(
        int position)
        => position >= _source.Length
        || _source[position] is '>' or '/'
        || HtmlNames.IsWhitespace(_source[position]);

    // Markup in the C# of a tag that holds a tag itself: its `>` ends the outer one, and what
    // follows is text.
    private bool HoldsTag(
        StreamItem code)
        => !code
            .Runs
            .IsDefault
        && code
            .Runs
            .Any(
                run => run
                    .Items
                    .Any(
                        item => HoldsTag(item)
                            || item.Kind == StreamItemKind.Text
                                && _source
                                    .AsSpan(
                                        item
                                            .Span
                                            .Start,
                                        item
                                            .Span
                                            .Length)
                                    .Contains('<')));

    // What the start tag said that it closes. Nothing where that stands in another run of markup
    // or nowhere: a browser passes over an end tag that closes nothing.
    private TagFacts FactsOfEnd(
        string name)
    {
        for (var index = _elements.Count - 1;
             index >= 0;
             index--)
        {
            if (!_elements[index]
                .Name
                .Equals(
                    name,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var facts
                = _elements[index].Facts;

            _elements.RemoveRange(
                index,
                _elements.Count - index);

            return facts;
        }

        return default;
    }

    // A `/` behind the last attribute may become a part of a value: of its own, of one in front
    // that takes it in since its C# writes nothing, or of one behind which Razor leaves out all
    // the others, whose values are null. So every way is followed: what is written so far may
    // end in a value without quotes, or right in front of one.
    private static bool IsOpenEnd(
        List<EntryAttribute> attributes)
    {
        var (mayEndInValue,
             mayEndBeforeValue)
            = (false,
               false);

        foreach (var attribute in attributes)
        {
            var isInValue
                = attribute.IsBare || mayEndBeforeValue;

            var isBeforeValue
                = attribute.IsBare
                && (attribute.Name == attribute.Text
                    || EmptyValue()
                        .IsMatch(attribute.Plain));

            var mayBeLeftOut
                = MayBeLeftOut(attribute);

            mayEndInValue
                = isInValue
                || mayBeLeftOut && mayEndInValue;

            mayEndBeforeValue
                = isBeforeValue
                || mayBeLeftOut && mayEndBeforeValue;
        }

        return mayEndInValue || mayEndBeforeValue;
    }

    [GeneratedRegex(@"^[^=]*=\s*\uFFFC")]
    private static partial Regex EmptyValue();

    // Razor writes an attribute whose value has a part of text, and `data-*`, whatever the C# is.
    private static bool MayBeLeftOut(
        EntryAttribute attribute)
        => attribute
            .Code
            .Length
        > 0
        && (attribute.Name == attribute.Text
            || OnlyCode()
                .IsMatch(attribute.Plain));

    [GeneratedRegex("""^(?!data-)[^=]*=\s*["']?\uFFFC""")]
    private static partial Regex OnlyCode();

    // An HTML comment or a declaration, with the C# in it.
    private (int Item, int Position) ReadUpTo(
        IReadOnlyList<StreamItem> items,
        (int Item, int Position) place,
        string terminator)
    {
        EndWord();

        var start
            = place.Position;

        var searchFrom
            = terminator.Length == 3
            ? start + 4
            : start;

        for (;
             place.Item < items.Count;
             place
                 = Behind(
                     items,
                     place))
        {
            var item
                = items[place.Item];

            var from
                = Math.Max(
                    item
                        .Span
                        .Start,
                    searchFrom);

            if (item.Kind != StreamItemKind.Text
                || from
                    >= item
                        .Span
                        .End)
            {
                continue;
            }

            var length
                = _source
                    .AsSpan(
                        from,
                        item
                            .Span
                            .End
                            - from)
                    .IndexOf(terminator);

            if (length >= 0)
            {
                place
                    = (place.Item,
                       from
                           + length
                           + terminator.Length);

                break;
            }
        }

        var span
            = TextSpan.FromBounds(
                start,
                place.Position);

        Add(
            EntryKind.Verbatim,
            span,
            _source[span.Start..span.End]);

        Written();

        return place;
    }

    private void EndWord()
    {
        if (_word.Length == 0)
        {
            return;
        }

        Add(
            _state.Open is null
                ? EntryKind.Word
                : EntryKind.Verbatim,
            new TextSpan(
                _wordStart,
                _word.Length),
            _word.ToString());

        _word.Clear();

        Written();
    }

    // Behind the `}}` that a script reads as the end of this `{{`: one in the text of the page or
    // of an element in it, not behind the end tag of the element the `{{` stands in.
    private (int Item, int Position)? EndOfInterpolation(
        IReadOnlyList<StreamItem> items,
        (int Item, int Position) place)
    {
        var from
            = place.Position + 2;

        if (_source.IndexOf(
            "}}",
            from,
            StringComparison.Ordinal)
            < 0)
        {
            return null;
        }

        var depth
            = 0;

        string? text
            = null;

        // Whether the tag being read is that of an element with an end tag.
        var isOpen
            = false;

        for (;
             place.Item < items.Count;
             place
                 = Behind(
                     items,
                     place))
        {
            var item
                = items[place.Item];

            if (item.Kind != StreamItemKind.Text)
            {
                continue;
            }

            for (var position
                     = Math.Max(
                         item
                             .Span
                             .Start,
                         from);
                 position
                     < item
                         .Span
                         .End;
                 position++)
            {
                if (_source[position] == '<'
                    && StartsWith(
                        position,
                        item.Span,
                        "</"))
                {
                    if (text is not null
                        && !IsTag(
                            $"</{text}",
                            position,
                            item.Span))
                    {
                        continue;
                    }

                    text
                        = null;

                    if (--depth < 0)
                    {
                        return null;
                    }
                }
                else if (text is not null)
                {
                    continue;
                }
                else if (IsTagStart(
                    _source,
                    item
                        .Span
                        .End,
                    position))
                {
                    var name
                        = NameAt(
                            position + 1,
                            item
                                .Span
                                .End);

                    isOpen
                        = !_facts.IsVoid(name);

                    depth
                        += isOpen
                        ? 1
                        : 0;

                    text
                        = HtmlNames.IsVerbatim(name)
                        ? name
                        : null;
                }
                else if (isOpen
                    && StartsWith(
                        position,
                        item.Span,
                        "/>"))
                {
                    isOpen
                        = false;

                    depth--;
                }
                else if (_source[position] == '>')
                {
                    isOpen
                        = false;
                }
                else if (StartsWith(
                    position,
                    item.Span,
                    "}}"))
                {
                    return (place.Item,
                            position + 2);
                }
            }
        }

        return null;
    }

    private static (int Item, int Position) Behind(
        IReadOnlyList<StreamItem> items,
        (int Item, int Position) place)
        => (place.Item + 1,
            place.Item + 1
                < items.Count
                ? items[
                    place.Item + 1]
                    .Span
                    .Start
                : items[^1]
                    .Span
                    .End);

    private bool IsTag(
        string start,
        int position,
        TextSpan span)
        => StartsWith(
            position,
            span,
            start)
        && (position + start.Length
            >= span.End
            || !(char.IsLetterOrDigit(
                _source[
                    position + start.Length])
                || _source[
                    position + start.Length] is '-' or ':'));

    private bool StartsWith(
        int position,
        TextSpan span,
        string text)
        => _source
            .AsSpan(
                position,
                span.End - position)
            .StartsWith(
                text,
                StringComparison.OrdinalIgnoreCase);

    // `<p`, `</p`, `<!p` of Razor, and a name that is C#.
    private static bool IsTagStart(
        string source,
        int end,
        int position)
    {
        if (source[position] != '<')
        {
            return false;
        }

        var name
            = position + 1;

        if (name < end
            && source[name] is '/' or '!')
        {
            name++;
        }

        return name >= end
            ? name < source.Length
                && source[name] == '@'
            : char.IsAsciiLetter(source[name]);
    }

    private string NameAt(
        int start,
        int end)
    {
        var position
            = start;

        while (position < end
            && !HtmlNames.IsWhitespace(_source[position])
            && _source[position] is not ('/' or '>'))
        {
            position++;
        }

        return _source[start..position];
    }

    private void ReadItem(
        StreamItem item)
    {
        switch (item.Kind)
        {
            case StreamItemKind.Code:
            {
                ViewFlow flow
                    = new(
                        item,
                        _state);

                _entries.Add(
                    new Entry(
                        EntryKind.Code,
                        item.Span,
                        _state,
                        flow.IsFollowed
                            ? item.Shell
                            : _source[
                                item
                                    .Span
                                    .Start..item
                                    .Span
                                    .End]
                                .Trim(),
                        IsBehindLineBreak: _isBehindLineBreak,
                        Item: item)
                    {
                        Runs = flow.Runs,
                        Writes = flow.Writes,
                    });

                _isBehindLineBreak
                    = false;

                _state
                    = flow.End;

                break;
            }
            case StreamItemKind.Expression:
            {
                _entries.Add(
                    new Entry(
                        EntryKind.Expression,
                        item.Span,
                        _state,
                        _source[
                            item
                                .Span
                                .Start..item
                                .Span
                                .End],
                        IsBehindLineBreak: _isBehindLineBreak,
                        Item: item));

                Written();

                _state
                    = _state with
                    {
                        Open
                            = OpenBehind(
                                item.Code,
                                _state.Open),
                    };

                break;
            }
            // Where the page puts a section is the layout page's to say.
            case StreamItemKind.Section:
            {
                _entries.Add(
                    new Entry(
                        EntryKind.Section,
                        item.Span,
                        _state,
                        item.Shell,
                        Item: item)
                    {
                        Runs
                            =
                            [
                                Read(
                                    item.Runs[0],
                                    PageState.Behind(
                                        item
                                            .Runs[0]
                                            .Id,
                                        LastOutput.Start,
                                        _state.Open == PlainText
                                            ? PlainText
                                            : null))
                                    .Entries,
                            ],
                    });

                break;
            }
            default:
            {
                Add(
                    item.Kind switch
                    {
                        StreamItemKind.Comment => EntryKind.Comment,
                        StreamItemKind.Directive => EntryKind.Directive,
                        _ => EntryKind.Mark,
                    },
                    item.Span,
                    item
                        .Shell
                        .Length
                        > 0
                        ? item.Shell
                        : _source[
                            item
                                .Span
                                .Start..item
                                .Span
                                .End]);

                break;
            }
        }
    }

    private void Written(
        bool isBlock = false)
    {
        _isBehindLineBreak
            = false;

        _state
            = PageState.Behind(
                _stream,
                _entries.Count,
                _state.Open,
                isBlock) with
            {
                Foreign = _state.Foreign,
                MayBeClosed = _state.MayBeClosed,
            };
    }

    private void Add(
        EntryKind kind,
        TextSpan span,
        string text)
        => _entries.Add(
            new Entry(
                kind,
                span,
                _state,
                text,
                IsBehindLineBreak: _isBehindLineBreak));

    [GeneratedRegex("""[^\s=!<>"'(]\s*=(?![=>])""")]
    private static partial Regex MarkupValue();

    [GeneratedRegex(
        @"@\*.*?\*@",
        RegexOptions.Singleline)]
    private static partial Regex RazorComment();

    [GeneratedRegex(
        """["](?:[^"\\]|\\.)*[^\s=!<>"'(]\s*=(?![=>])(?:[^"\\]|\\.)*["]""")]
    private static partial Regex StringWithAValue();

    [GeneratedRegex("""(?<![\w=])[^\s=<>"'(]+=(\\"[^"]*\\"|"[^"]*"|'[^']*')""")]
    private static partial Regex WholeAttribute();

    // A tag by the HTML standard's own steps: a name, then attributes, each with a value in
    // quotes or one up to the next whitespace or `>`, so a `/` behind a bare value is part of it.
    private sealed class TagReader(
        string source)
    {
        private readonly StringBuilder _attribute
            = new();

        private string? _attributeName;

        private readonly StringBuilder _code
            = new();

        private readonly StringBuilder _end
            = new();

        private bool _isBehindGap;

        private bool _isGlued;

        private readonly StringBuilder _name
            = new();

        private readonly StringBuilder _plain
            = new();

        private Step _step;

        public List<EntryAttribute> Attributes { get; }
            = [];

        /// <summary>What stands behind the last attribute, a space for all whitespace.</summary>
        public string End
            => _end.ToString();

        public bool IsClosed { get; private set; }

        public string Name
            => _name.ToString();

        public char Quote { get; private set; }

        public void EndAttribute()
        {
            if (_attribute.Length > 0)
            {
                var text
                    = _attribute.ToString();

                var isBare
                    = _step != Step.QuotedValue
                    && (_attributeName is not null
                        || LeavesAValueOpen(_code.ToString()));

                Attributes.Add(
                    new EntryAttribute(
                        _code.ToString(),
                        isBare,
                        _isGlued,
                        IsOpen: _step != Step.QuotedValue
                            && (_code.Length > 0
                                && _attributeName is not null
                                || text[^1] == '/'
                                || text
                                    .TrimEnd()
                                    .EndsWith('=')
                                || _attributeName is null && isBare),
                        _attributeName ?? text,
                        _plain.ToString(),
                        text));

                _attribute.Clear();

                _code.Clear();

                _end.Clear();

                _end.Append(
                    _step == Step.BehindAttributeName
                        ? " "
                        : "");

                _plain.Clear();
            }

            _attributeName
                = null;

            _isBehindGap
                = _step == Step.BehindAttributeName;

            _step
                = Step.BeforeAttribute;
        }

        // Of all strings in it, those that are compared with something too. Razor writes a quote
        // in one as `&quot;`, but for markup.
        private static bool LeavesAValueOpen(
            string code)
        {
            var isMarkup
                = code.Contains('<')
                || code.Contains(
                    ".Raw(",
                    StringComparison.Ordinal)
                || code.Contains(
                    "HtmlString",
                    StringComparison.Ordinal);

            var written
                = isMarkup
                ? WholeAttribute()
                    .Replace(
                        code,
                        " ")
                : code;

            return code.Contains('<')
                && MarkupValue()
                    .IsMatch(written)
                || StringWithAValue()
                    .IsMatch(
                        RazorComment()
                            .Replace(
                                written,
                                ""));
        }

        /// <summary>Whether the character ends the tag.</summary>
        public bool Read(
            char character)
        {
            if (_step == Step.QuotedValue)
            {
                Append(character);

                if (character == Quote)
                {
                    Quote
                        = '\0';

                    EndAttribute();

                    // What follows is another attribute, with or without whitespace.
                    _isBehindGap
                        = true;
                }

                return false;
            }

            if (character == '>')
            {
                EndAttribute();

                return true;
            }

            if (HtmlNames.IsWhitespace(character))
            {
                ReadWhitespace();
            }
            else if (_step == Step.TagName
                && (character != '/'
                    || _name.Length == 0))
            {
                _name.Append(character);
            }
            else if (character == '/'
                && _step is not (Step.BeforeValue or Step.BareValue))
            {
                EndAttribute();

                _end.Append('/');

                IsClosed
                    = true;
            }
            else if (character == '='
                && _step is Step.AttributeName or Step.BehindAttributeName)
            {
                _attributeName
                    = _attribute.ToString();

                if (_step == Step.BehindAttributeName)
                {
                    Append(' ');
                }

                Append('=');

                _step
                    = Step.BeforeValue;
            }
            else if (character is '"' or '\''
                && _step == Step.BeforeValue)
            {
                Append(character);

                Quote
                    = character;

                _step
                    = Step.QuotedValue;
            }
            else
            {
                StartPart();

                Append(character);
            }

            return false;
        }

        /// <summary>C# in a tag, all it holds with it: part of the name or value it stands in.</summary>
        public void ReadCode(
            TextSpan span)
        {
            // The line break behind the `}` of a block is not written.
            while (span.Length > 1
                && HtmlNames.IsWhitespace(
                    source[
                        span.End - 1]))
            {
                span
                    = new TextSpan(
                        span.Start,
                        span.Length - 1);
            }

            if (_step == Step.TagName)
            {
                _name.Append(
                    source,
                    span.Start,
                    span.Length);

                return;
            }

            if (_step != Step.QuotedValue)
            {
                StartPart();
            }

            _attribute.Append(
                source,
                span.Start,
                span.Length);

            _code.Append(
                source,
                span.Start,
                span.Length);

            _plain.Append(ViewFacts.Code);
        }

        private void StartPart()
        {
            if (_step == Step.BehindAttributeName)
            {
                EndAttribute();
            }

            if (_step == Step.BeforeAttribute)
            {
                _isGlued
                    = !_isBehindGap && !IsClosed;

                IsClosed
                    = false;

                _step
                    = Step.AttributeName;
            }
            else if (_step == Step.BeforeValue)
            {
                _step
                    = Step.BareValue;
            }
        }

        public void ReadWhitespace()
        {
            switch (_step)
            {
                case Step.BeforeValue when _attribute[^1] == '=':
                {
                    Append(' ');

                    break;
                }
                case Step.QuotedValue
                    or Step.BeforeValue
                    or Step.BehindAttributeName:
                {
                    break;
                }
                case Step.AttributeName:
                {
                    _step
                        = Step.BehindAttributeName;

                    break;
                }
                default:
                {
                    EndAttribute();

                    if (End is not [
                        ..,
                        ' ',
                    ])
                    {
                        _end.Append(' ');
                    }

                    _isBehindGap
                        = true;

                    break;
                }
            }
        }

        private void Append(
            char character)
        {
            _attribute.Append(character);

            _plain.Append(character);
        }

        private enum Step
        {
            TagName,
            BeforeAttribute,
            AttributeName,
            BehindAttributeName,
            BeforeValue,
            BareValue,
            QuotedValue,
        }
    }
}
