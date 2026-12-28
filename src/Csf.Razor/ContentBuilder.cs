using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Razor;

/// <summary>
/// Collects the nodes between two tags or braces, and the whitespace between them.
/// <paramref name="dropsLineBreaks"/> says that a script takes a gap between two elements away
/// when there is a line break in it, as Vue does.
/// </summary>
internal sealed partial class ContentBuilder(
    bool dropsLineBreaks,
    string source)
{
    private Gap _gap;

    private readonly ImmutableArray<ViewItem>.Builder _items
        = ImmutableArray.CreateBuilder<ViewItem>();

    private int _wordEnd;

    // Where the word being read started, or -1 between words.
    private int _wordStart
        = -1;

    public bool IsEmpty
        => _items.Count == 0
        && _wordStart < 0;

    /// <summary>
    /// What stands in front of <paramref name="end"/> is read already: the parser cut it into
    /// pieces that csf keeps as one.
    /// </summary>
    public int ReadUpTo { get; private set; }

    public void Add(
        ViewNode node)
    {
        if (node
            .Span
            .Start
            < ReadUpTo)
        {
            return;
        }

        EndWord();

        _items.Add(
            new ViewItem(
                _gap,
                node));

        _gap
            = Gap.None;
    }

    /// <summary>Takes a declaration whole, up to where it ends in the file.</summary>
    public void AddDeclaration(
        int end,
        int start)
    {
        Add(
            new OpaqueNode(
                TextSpan.FromBounds(
                    start,
                    end),
                OpaqueKind.Declaration));

        ReadUpTo
            = end;
    }

    /// <summary>
    /// Adds the page's own text in <paramref name="span"/>, cut into words. Text that is not
    /// output is whitespace, or the first <c>@</c> of an escaped <c>@@</c>.
    /// </summary>
    public void AddText(
        TextSpan span,
        bool isOutput)
    {
        for (var position
                 = Math.Max(
                     span.Start,
                     ReadUpTo);
             position < span.End;
             position++)
        {
            if (HtmlNames.IsWhitespace(source[position]))
            {
                EndWord();

                _gap
                    = new Gap(
                        IsOutput: _gap.IsOutput || isOutput,
                        IsThere: true,
                        LineBreaks: _gap.LineBreaks
                            + (source[position] == '\n'
                                ? 1
                                : 0));

                continue;
            }

            if (_wordStart < 0
                && DeclarationEnd(position) is { } end)
            {
                AddDeclaration(
                    end,
                    position);

                position
                    = end - 1;

                continue;
            }

            if (_wordStart < 0)
            {
                _wordStart
                    = position;
            }

            _wordEnd
                = position + 1;
        }
    }

    // `<!doctype ...>`, `<?xml ...?>`, `<![CDATA[ ... ]]>`: the parser hands them out as text.
    private int? DeclarationEnd(
        int position)
    {
        var rest
            = source.AsSpan(position);

        var terminator
            = rest.StartsWith("<![CDATA[")
            ? "]]>"
            : rest.StartsWith("<?")
                || rest.StartsWith("<!")
                    && rest.Length > 2
                    && char.IsAsciiLetter(rest[2])
                ? ">"
                : null;

        if (terminator is null)
        {
            return null;
        }

        var length
            = rest.IndexOf(terminator);

        return length < 0
            ? source.Length
            : position
                + length
                + terminator.Length;
    }

    public void AddWhitespace(
        bool isOutput,
        TextSpan span)
    {
        if (span.End <= ReadUpTo)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(source[span.Start..span.End]))
        {
            Add(
                new OpaqueNode(
                    span,
                    OpaqueKind.Unknown));

            return;
        }

        AddText(
            span,
            isOutput);
    }

    public ViewContent Build()
    {
        EndWord();

        KeepInterpolations();

        if (dropsLineBreaks)
        {
            KeepBlocksOnOneLine();
        }

        KeepGapsThatCount();

        return new ViewContent(
            _items.ToImmutable(),
            _gap);
    }

    private void EndWord()
    {
        if (_wordStart < 0)
        {
            return;
        }

        _items.Add(
            new ViewItem(
                _gap,
                new WordNode(
                    TextSpan.FromBounds(
                        _wordStart,
                        _wordEnd),
                    source[_wordStart.._wordEnd])));

        _gap
            = Gap.None;

        _wordStart
            = -1;
    }

    // `{{ isOpen ? 'We are open' : '' }}` is code to a script that reads the page: a line break
    // in its string is an error. One that is not closed beside it is text.
    private void KeepInterpolations()
    {
        for (var index = 0;
             index < _items.Count;
             index++)
        {
            if (_items[index].Node is not WordNode word)
            {
                continue;
            }

            var start
                = source.IndexOf(
                    "{{",
                    word
                        .Span
                        .Start,
                    word
                        .Span
                        .Length,
                    StringComparison.Ordinal);

            while (start >= 0
                && EndOfInterpolation(
                    index,
                    start + 2) is { } end)
            {
                var span
                    = TextSpan.FromBounds(
                        _items[index]
                            .Node
                            .Span
                            .Start,
                        _items[end.Item]
                            .Node
                            .Span
                            .End);

                _items[index]
                    = _items[index] with
                    {
                        Node
                            = new WordNode(
                                span,
                                source[span.Start..span.End]),
                    };

                for (var other = end.Item;
                     other > index;
                     other--)
                {
                    _items.RemoveAt(other);
                }

                start
                    = source.IndexOf(
                        "{{",
                        end.Position,
                        span.End - end.Position,
                        StringComparison.Ordinal);
            }
        }
    }

    // What C# writes is not in the file, and the braces of a script or a style sheet are its own.
    private (int Item, int Position)? EndOfInterpolation(
        int index,
        int position)
    {
        for (;
             index < _items.Count;
             index++)
        {
            var node
                = _items[index].Node;

            if (node is not (WordNode
                or ElementNode
                or OpaqueNode)
                || node is ElementNode element
                    && HtmlNames.IsVerbatim(element.Name))
            {
                continue;
            }

            var from
                = Math.Max(
                    position,
                    node
                        .Span
                        .Start);

            var end
                = from
                >= node
                    .Span
                    .End
                ? -1
                : source.IndexOf(
                    "}}",
                    from,
                    node
                        .Span
                        .End
                        - from,
                    StringComparison.Ordinal);

            if (end >= 0)
            {
                return (index,
                        end + 2);
            }
        }

        return null;
    }

    // `@if (...) { <b>@name</b> }` on one line writes a space behind the element, which would be
    // a line break: in front of another element, and in a loop of itself. The first line break
    // behind the `}` is not written.
    private void KeepBlocksOnOneLine()
    {
        for (var index = 0;
             index < _items.Count;
             index++)
        {
            if (_items[index].Node is CodeNode code
                && EndsInSpace(code)
                && (Loop()
                    .IsMatch(code.Code)
                    || index + 1
                        < _items.Count
                        && _items[
                            index + 1] is
                        {
                            Before.LineBreaks: < 2,
                        } next
                        && MayBeElementInLine(next.Node)))
            {
                _items[index]
                    = _items[index] with
                    {
                        Node
                            = new OpaqueNode(
                                code.Span,
                                OpaqueKind.Unknown),
                    };
            }
        }
    }

    // A block of C# whose markup ends in an element and a space on the line of its `}`.
    private static bool EndsInSpace(
        ViewNode node)
        => node is CodeNode code
        && code
            .Markup
            .Any(
                static markup => markup is
                {
                    Items: [
                        ..,

                        {
                            Node: var last,
                        },
                    ],
                    Trailing.LineBreaks: 0,
                }
                    && (markup
                        .Trailing
                        .IsThere
                        && MayBeElementInLine(last)
                        || EndsInSpace(last)));

    [GeneratedRegex(@"\b(do|for|foreach|while)\b")]
    private static partial Regex Loop();

    // A space may not become a line break where a browser or a script drops the one and shows
    // the other, nor the other way round: the two beside it are one part. Between two words the
    // layout sees to it.
    private void KeepGapsThatCount()
    {
        var isWhole
            = new bool[_items.Count];

        for (var index = 1;
             index < isWhole.Length;
             index++)
        {
            isWhole[index]
                = IsGapThatCounts(
                    _items[index],
                    _items[
                        index - 1]
                        .Node);
        }

        // Two words are kept together too where one of them is a part of something whole.
        for (var index = 1;
             index < isWhole.Length;
             index++)
        {
            isWhole[index]
                |= isWhole[
                    index - 1]
                && AreJoinedWords(index);
        }

        for (var index = isWhole.Length - 2;
             index > 0;
             index--)
        {
            isWhole[index]
                |= isWhole[
                    index + 1]
                && AreJoinedWords(index);
        }

        for (var index = isWhole.Length - 1;
             index > 0;
             index--)
        {
            if (!isWhole[index])
            {
                continue;
            }

            var before
                = _items[
                    index - 1];

            _items[
                index - 1]
                = before with
                {
                    Node
                        = new OpaqueNode(
                            TextSpan.FromBounds(
                                before
                                    .Node
                                    .Span
                                    .Start,
                                _items[index]
                                    .Node
                                    .Span
                                    .End),
                            OpaqueKind.Unknown),
                };

            _items.RemoveAt(index);
        }
    }

    private bool IsGapThatCounts(
        ViewItem item,
        ViewNode before)
        => item
            .Before
            .IsThere
        && !(item.Node is WordNode && before is WordNode)
        && (IsJoinedOverALineBreak(
            before,
            item.Node)
            || dropsLineBreaks
                && item
                    .Before
                    .LineBreaks
                    == 0
                && MayBeElementInLine(before)
                && MayBeElementInLine(item.Node));

    // One of a block starts a line of its own, and beside a `<br>` no gap is displayed.
    private static bool MayBeElementInLine(
        ViewNode node)
        => node switch
        {
            ElementNode element => !element.IsBlock
                && !element
                    .Name
                    .Equals(
                        "br",
                        StringComparison.OrdinalIgnoreCase),
            // A comment is nothing to the script, and may stand between two.
            CodeNode
                or CommentNode
                or OpaqueNode
                {
                    Kind: OpaqueKind.Unknown,
                } => true,
            ExpressionNode
            {
                Code: { } code,
            } => WrittenMarkup.IsWrittenBy(code),
            ExpressionNode => true,
            _ => false,
        };

    private bool AreJoinedWords(
        int index)
        => _items[index] is
        {
            Before.IsThere: true,
            Node: WordNode word,
        }
        && _items[
            index - 1]
            .Node is WordNode before
        && IsJoinedOverALineBreak(
            before,
            word);

    private static bool IsJoinedOverALineBreak(
        ViewNode before,
        ViewNode after)
    {
        var last
            = Edge(
                isLast: true,
                before);

        var first
            = Edge(
                isLast: false,
                after);

        return last == HtmlNames.ZeroWidthSpace
            && !IsBlock(after)
            || first == HtmlNames.ZeroWidthSpace
                && !IsBlock(before)
            || last is { } one
                && first is { } other
                && HtmlNames.JoinsOverALineBreak(
                    one,
                    other);
    }

    // The first or last character a node shows, or null when the file does not say.
    private static char? Edge(
        bool isLast,
        ViewNode node)
        => node switch
        {
            WordNode word => HtmlNames.EdgeOf(
                isLast,
                word.Text),
            // It counts as the character.
            ElementNode
            {
                Name: var name,
            }
                when name.Equals(
                    "wbr",
                    StringComparison.OrdinalIgnoreCase)
                => HtmlNames.ZeroWidthSpace,
            ElementNode
            {
                IsBlock: false,
                Content.Items: [
                    var first,
                    ..,
                ] items,
            } => Edge(
                isLast,
                isLast
                    ? items[^1].Node
                    : first.Node),
            _ => null,
        };

    private static bool IsBlock(
        ViewNode node)
        => node is ElementNode
        {
            IsBlock: true,
        };
}
