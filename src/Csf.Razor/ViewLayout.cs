using System.Collections.Immutable;
using System.Text;
using Csf.Domain;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Razor;

/// <summary>
/// Writes a page by csf's rules for views. Every method returns a node's text: its first line
/// without indent, since it may stand behind something, and every other line with it.
/// </summary>
internal sealed class ViewLayout(
    Dictionary<TextSpan, KeptConstruct> kept,
    ViewOptions options,
    ICSharpPieces pieces,
    string source)
{
    private const int IndentWidth
        = SpecConstants.IndentWidthRazor;

    private const int MaxLineLength
        = SpecConstants.MaxLineLength;

    private bool _isText;

    private readonly Dictionary<ViewNode, string?> _oneLine
        = [];

    private readonly Dictionary<ViewContent, ImmutableArray<ViewPart>> _parts
        = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Lays a page out. In one that is <paramref name="isText"/> all whitespace stays as
    /// it is and only the C# is laid out.
    /// </summary>
    public string LayOut(
        bool isText,
        ViewContent page)
    {
        _isText
            = isText;

        var written
            = page;

        page
            = DirectiveOrder.Sorted(
                page,
                options.SortSystemDirectivesFirst);

        if (isText)
        {
            return PlainText(
                page,
                written);
        }

        var text
            = Content(
                page,
                column: 0,
                depth: 0,
                isSpaced: false,
                tail: 0)
                .ToString();

        if (page
            .Items
            .IsEmpty)
        {
            return page
                .Trailing
                .IsThere
                ? "\n"
                : "";
        }

        // Whitespace in front of the first output is output itself.
        var start
            = page
                .Leading
                .IsOutput
            && page
                .Items[0]
                .Node is not DirectiveNode
            ? "\n"
            : "";

        if (page
            .Items[^1]
            .Node is not (DirectiveNode
            or CodeNode
            or SectionNode))
        {
            return page
                .Trailing
                .IsThere
                ? $"{start}{text}\n"
                : $"{start}{text}";
        }

        // The line break behind a `}` is not output; where the page needs one, a second is.
        var parts
            = PartsOf(page);

        var endsWithOutput
            = page
                .Trailing
                .IsOutput
            && !parts.Aggregate(
                false,
                static (isSpaced,
                        part) => IsSpacedBehind(
                            isSpaced,
                            part))
            && HoldsOutput(page);

        return endsWithOutput
            ? $"{start}{text}\n\n"
            : $"{start}{text}\n";
    }

    // The whitespace between two nodes stays in its place, whichever directive goes there: the
    // blank lines among them are part of the text as well.
    private string PlainText(
        ViewContent page,
        ViewContent written)
    {
        StringBuilder text
            = new();

        var position
            = 0;

        foreach (var (item, place) in page
            .Items
            .Zip(written.Items))
        {
            var gap
                = source[
                    position..place
                        .Node
                        .Span
                        .Start];

            // An expression alone on its line breaks as one by itself on a page does.
            var indent
                = gap.Length
                - gap.LastIndexOf('\n')
                - 1;

            var end
                = place
                    .Node
                    .Span
                    .End;

            var isAlone
                = (gap.Length > indent
                    || position == 0)
                && (end == source.Length
                    || source[end] == '\n');

            // The indent in front of an `@if` is not output: a whole number of steps.
            if (item.Node is CodeNode
                && gap.Length > indent
                && string.IsNullOrWhiteSpace(gap[^indent..]))
            {
                gap
                    = gap[..^indent]
                    + new string(
                        ' ',
                        (indent + 1)
                            / 2
                            * 2);
            }

            text
                .Append(gap)
                .Append(
                    item.Node is SectionNode
                        ? Raw(item.Node)
                        : Node(
                            item.Node,
                            column: indent,
                            depth: (indent + 1)
                                / 2,
                            isFree: isAlone,
                            isSpaced: false,
                            tail: 0));

            position
                = end;
        }

        return text
            .Append(
                source,
                position,
                source.Length - position)
            .ToString();
    }

    private ImmutableArray<ViewPart> PartsOf(
        ViewContent content)
    {
        if (!_parts.TryGetValue(
            content,
            out var parts))
        {
            parts
                = ViewPart.Of(content);

            _parts.Add(
                content,
                parts);
        }

        return parts;
    }

    // Whether the page outputs more than whitespace. A page that only sets something up, such
    // as `_ViewStart.cshtml`, does not.
    private static bool HoldsOutput(
        ViewContent content)
        => content
            .Items
            .Any(
                static item => item.Node switch
                {
                    CodeNode code => code
                        .Markup
                        .Any(HoldsOutput),
                    CommentNode comment => comment.IsHtml,
                    DirectiveNode or SectionNode => false,
                    _ => true,
                });

    private static string Indent(
        int depth)
        => new(
            ' ',
            depth * IndentWidth);

    private static bool IsTall(
        string text)
        => text.Contains(
            '\n',
            StringComparison.Ordinal);

    // The column behind a text that starts at `column`.
    private static int ColumnBehind(
        int column,
        LaidText text)
        => text.IsTall
        ? text.LastLineLength
        : column + text.LastLineLength;

    private string Raw(
        ViewNode node)
        => source.Substring(
            node
                .Span
                .Start,
            node
                .Span
                .Length);

    /// <summary>
    /// The parts of a content, a line for each. <paramref name="column"/> is where the first
    /// one starts, <paramref name="tail"/> the width of what stands glued behind the last one,
    /// and <paramref name="isSpaced"/> whether the page has whitespace in front of the content.
    /// </summary>
    private LaidText Content(
        ViewContent content,
        int column,
        int depth,
        bool isSpaced,
        int tail)
    {
        var parts
            = PartsOf(content);

        // An expression on its own is laid out as C#, however short it is.
        var isExpression
            = parts is
            [

                {
                    IsText: false,
                    Items: [

                        {
                            Node: ExpressionNode,
                        },
                    ],
                },
            ];

        if (!isExpression
            && OneLine(parts) is { } pair
            && column
                + pair.Length
                + tail
                <= MaxLineLength)
        {
            return pair;
        }

        var sentences
            = Sentences(parts);

        var texts
            = new LaidText[parts.Length];

        var areSpaced
            = new bool[parts.Length];

        for (var index = 0;
             index < parts.Length;
             index++)
        {
            var part
                = parts[index];

            var isLast
                = index
                == parts.Length - 1;

            // A tag glued behind another breaks one level in from the line they share.
            var isBehindATag
                = index == 0
                && column
                    != depth * IndentWidth
                && !part.IsText;

            areSpaced[index]
                = isSpaced;

            texts[index]
                = Part(
                    part,
                    index == 0
                        ? column
                        : depth * IndentWidth,
                    isBehindATag
                        ? depth - 1
                        : depth,
                    isFree: (index > 0
                        || content
                            .Leading
                            .IsThere
                        || column
                            == depth * IndentWidth)
                        && (!isLast
                            || tail == 0),
                    isSpaced
                        || part
                            .Before
                            .IsOutput,
                    isLast
                        ? tail
                        : 0);

            isSpaced
                = IsSpacedBehind(
                    isSpaced,
                    part);
        }

        var text
            = ImmutableArray.CreateBuilder<LaidText>(
                2 * parts.Length);

        for (var index = 0;
             index < parts.Length;
             index++)
        {
            if (index > 0)
            {
                text.Add(
                    IsBlankLineBefore(
                        parts,
                        index,
                        texts,
                        sentences,
                        areSpaced[index],
                        isPage: depth == 0)
                        ? $"\n\n{Indent(depth)}"
                        : $"\n{Indent(depth)}");
            }

            text.Add(texts[index]);
        }

        return LaidText.Of(text.ToImmutable());
    }

    private static bool IsBlankLineBefore(
        ImmutableArray<ViewPart> parts,
        int index,
        LaidText[] texts,
        int[] sentences,
        bool isSpaced,
        bool isPage)
    {
        var part
            = parts[index];

        var last
            = (ViewNode?)parts[
                index - 1]
                .Comment
            ?? parts[
                index - 1]
                .Items[^1]
                .Node;

        // At the left edge the line break behind a `}` or a directive is not output, the next
        // one is.
        var mustBeBlank
            = isPage
            && !isSpaced
            && part
                .Before
                .IsOutput
            && TakesTheLineBreak(last);

        // The author's blank lines between directives stay: they are output as well.
        if (last is DirectiveNode
            || part
                .Items[0]
                .Node is DirectiveNode)
        {
            return mustBeBlank
                || part.Before is
                {
                    HasBlankLine: true,
                    IsOutput: true,
                };
        }

        // A blank line in front of the first output would be the first output.
        var mayBeBlank
            = isSpaced
            || part
                .Before
                .IsOutput;

        return mustBeBlank
            || mayBeBlank
                && IsBlankBetween(
                    parts,
                    index,
                    sentences,
                    texts[
                        index - 1]
                        .IsTall,
                    texts[index].IsTall
                        || part.IsComment
                            && IsWhatFollowsTall(
                                index,
                                parts,
                                texts));
    }

    // The line break behind it is not output.
    private static bool TakesTheLineBreak(
        ViewNode node)
        => node is CodeNode
        or DirectiveNode
        or SectionNode
        or CommentNode
        {
            IsHtml: false,
        };

    private static bool IsWhatFollowsTall(
        int index,
        ImmutableArray<ViewPart> parts,
        LaidText[] texts)
    {
        while (index < parts.Length
            && parts[index].IsComment)
        {
            index++;
        }

        return index < parts.Length
            && (parts[index].IsBlockOfCode || texts[index].IsTall);
    }

    // Whether the page has whitespace behind the part, whatever its code does. A gap behind it
    // is counted where the next part begins.
    private static bool IsSpacedBehind(
        bool isSpaced,
        ViewPart part)
    {
        isSpaced
            |= part
                .Before
                .IsOutput;

        foreach (var item in part.Items)
        {
            isSpaced
                = item.Node switch
                {
                    ElementNode
                    {
                        IsBlock: true,
                    } => true,
                    CodeNode code => isSpaced
                        && (code.Kind == CodeKind.Members
                            || code
                                .Markup
                                .All(EndsSpaced)
                                && !MarkupStarts.MayWrite(code.Code)),
                    DirectiveNode
                        or SectionNode
                        or CommentNode
                        {
                            IsHtml: false,
                        } => isSpaced,
                    _ => false,
                };
        }

        return isSpaced;
    }

    private static bool EndsSpaced(
        ViewContent content)
        => content
            .Trailing
            .IsOutput
        || content.Items is
        [
            ..,

            {
                Node: ElementNode
                {
                    IsBlock: true,
                },
            },
        ];

    // The number of the sentence each part is in, or -1: words and what stands among them.
    private static int[] Sentences(
        ImmutableArray<ViewPart> parts)
    {
        var sentences
            = new int[parts.Length];

        Array.Fill(
            sentences,
            -1);

        for (var start = 0;
             start < parts.Length;)
        {
            var end
                = start;

            while (end < parts.Length
                && parts[end].IsInline)
            {
                end++;
            }

            if (parts[start..end].Any(static part => part.HoldsWords))
            {
                Array.Fill(
                    sentences,
                    start,
                    start,
                    end - start);
            }

            start
                = end + 1;
        }

        return sentences;
    }

    // Around anything taller than one line, and around a block of code; not in a sentence, and
    // not between a comment and what it is about.
    private static bool IsBlankBetween(
        ImmutableArray<ViewPart> parts,
        int index,
        int[] sentences,
        bool isPreviousTall,
        bool isTall)
    {
        if (parts[
            index - 1]
            .IsComment
            || sentences[index] >= 0
                && sentences[index]
                    == sentences[
                        index - 1])
        {
            return false;
        }

        return isTall
            || isPreviousTall
            || parts[index].IsBlockOfCode
            || parts[
                index - 1]
                .IsBlockOfCode;
    }

    private LaidText Part(
        ViewPart part,
        int column,
        int depth,
        bool isFree,
        bool isSpaced,
        int tail)
    {
        var text
            = part.IsText
            ? (LaidText)Text(
                column,
                depth,
                part,
                tail)
            : Glued(
                part.Items,
                column,
                depth,
                isFree,
                isSpaced,
                tail);

        return part.Comment is null
            ? text
            : LaidText.Of(
                text,
                $" {Raw(part.Comment)}");
    }

    // A run of text: whole while it fits, else on to the next line at a space.
    private string Text(
        int column,
        int depth,
        ViewPart part,
        int tail)
    {
        StringBuilder text
            = new();

        var previous
            = "";

        for (var index = 0;
             index
                 < part
                     .Items
                     .Length;)
        {
            var next
                = index + 1;

            while (next
                < part
                    .Items
                    .Length
                && !part
                    .Items[next]
                    .Before
                    .IsThere)
            {
                next++;
            }

            var word
                = string.Concat(
                    part
                        .Items[index..next]
                        .Select(
                            item => OneLine(item.Node)
                                ?? Raw(item.Node)));

            if (index > 0)
            {
                var gap
                    = part
                        .Items[index]
                        .Before;

                var firstLine
                    = word.IndexOf(
                        '\n',
                        StringComparison.Ordinal);

                var width
                    = 1
                    + (firstLine < 0
                        ? word.Length
                        : firstLine)
                    + (next
                        == part
                            .Items
                            .Length
                        ? tail
                        : 0);

                // A browser may drop a line break between two of these characters, not a space.
                var breaks
                    = HtmlNames.JoinsOverALineBreak(
                        HtmlNames.EdgeOf(
                            isLast: true,
                            previous),
                        HtmlNames.EdgeOf(
                            isLast: false,
                            word))
                    ? gap.LineBreaks > 0
                    : column + width
                        > MaxLineLength;

                if (breaks)
                {
                    text
                        .Append('\n')
                        .Append(
                            Indent(depth));

                    column
                        = depth * IndentWidth;
                }
                else
                {
                    text.Append(' ');

                    column++;
                }
            }

            text.Append(word);

            previous
                = word;

            column
                = ColumnBehind(
                    column,
                    word);

            index
                = next;
        }

        return text.ToString();
    }

    private LaidText Glued(
        ImmutableArray<ViewItem> items,
        int column,
        int depth,
        bool isFree,
        bool isSpaced,
        int tail)
    {
        if (items.Length == 1)
        {
            return Node(
                items[0].Node,
                column,
                depth,
                isFree,
                isSpaced,
                tail);
        }

        var flat
            = items
                .Select(
                    item => OneLine(item.Node))
                .ToList();

        if (!flat.Contains(null))
        {
            var line
                = string.Concat(flat);

            if (column
                + line.Length
                + tail
                <= MaxLineLength)
            {
                return line;
            }
        }

        var text
            = ImmutableArray.CreateBuilder<LaidText>(items.Length);

        for (var index = 0;
             index < items.Length;
             index++)
        {
            var behind
                = index
                == items.Length - 1
                ? tail
                : OneLine(
                    items[
                        index + 1]
                        .Node)
                    ?.IndexOf(
                        ' ',
                        StringComparison.Ordinal)
                    ?? 0;

            var node
                = Node(
                    items[index].Node,
                    column,
                    depth,
                    isFree: false,
                    isSpaced: isSpaced
                        && index == 0,
                    Math.Max(
                        0,
                        behind));

            text.Add(node);

            column
                = ColumnBehind(
                    column,
                    node);
        }

        return LaidText.Of(text.ToImmutable());
    }

    private LaidText Node(
        ViewNode node,
        int column,
        int depth,
        bool isFree,
        bool isSpaced,
        int tail)
    {
        if (kept.ContainsKey(node.Span))
        {
            return Raw(node);
        }

        try
        {
            return node switch
            {
                CodeNode code => Code(
                    code,
                    depth,
                    isSpaced),
                DirectiveNode directive => (LaidText)directive.Text,
                ElementNode element => Element(
                    column,
                    depth,
                    element,
                    tail),
                ExpressionNode
                {
                    Code: { },
                } expression
                    when isFree
                    => Expression(
                        depth,
                        expression),
                ExpressionNode expression => OneLine(expression)
                    ?? Raw(expression),
                SectionNode section => Section(
                    depth,
                    section),
                _ => Raw(node),
            };
        }
        catch (UnreadableViewException exception)
        {
            kept.TryAdd(
                node.Span,
                new KeptConstruct(
                    ByCheck: false,
                    exception.Message,
                    node.Span));

            return Raw(node);
        }
    }

    // ------------------------------------------------------------------ one line
    /// <summary>
    /// The node on one line, however wide, or null when csf's rules or its content need more
    /// than one.
    /// </summary>
    private string? OneLine(
        ViewNode node)
    {
        if (_oneLine.TryGetValue(
            node,
            out var known))
        {
            return known;
        }

        var text
            = kept.ContainsKey(node.Span)
            ? Raw(node)
            : node switch
            {
                CommentNode
                    or OpaqueNode
                    {
                        Kind: OpaqueKind.LoneTag,
                    }
                    or WordNode => Raw(node),
                ElementNode element => OneLineElement(element),
                ExpressionNode expression => OneLineExpression(expression),
                _ => null,
            };

        if (text is not null
            && IsTall(text))
        {
            text
                = null;
        }

        _oneLine.Add(
            node,
            text);

        return text;
    }

    private string OneLineExpression(
        ExpressionNode expression)
    {
        if (expression.Code is null)
        {
            return Raw(expression);
        }

        try
        {
            var flat
                = pieces.Flat(expression.Code);

            return expression.IsExplicit
                ? $"@({flat})"
                : $"@{flat}";
        }
        catch (UnreadableViewException exception)
        {
            kept.TryAdd(
                expression.Span,
                new KeptConstruct(
                    ByCheck: false,
                    exception.Message,
                    expression.Span));

            return Raw(expression);
        }
    }

    private string? OneLineElement(
        ElementNode element)
    {
        if (element
            .Attributes
            .Length
            > 1)
        {
            return null;
        }

        var tag
            = string.Concat(
                [
                    $"<{element.Name}",
                    ..element
                        .Attributes
                        .Select(static attribute => $" {attribute.Text}"),
                    element.TagEnd,
                ]);

        if (!element.HasEndTag)
        {
            return tag;
        }

        return OneLineBody(element) is { } body
            ? $"{tag}{body}{EndTag(element)}"
            : null;
    }

    private string? OneLineBody(
        ElementNode element)
    {
        if (element.IsVerbatim)
        {
            return source.Substring(
                element
                    .ContentSpan
                    .Start,
                element
                    .ContentSpan
                    .Length);
        }

        var content
            = element.Content;

        if (content
            .Items
            .IsEmpty)
        {
            return content
                .Trailing
                .IsThere
                ? " "
                : "";
        }

        if (content
            .Leading
            .IsThere
            || content
                .Trailing
                .IsThere)
        {
            return null;
        }

        var parts
            = PartsOf(content);

        // A block element with an element in it opens, whatever its width.
        // So does any element around a block element, which starts a line of its own.
        return parts.Any(
            static part => part
                .Items
                .Any(
                    static item => IsBlockElement(item.Node)))
            || element.IsBlockInside
                && (parts.Length > 1
                    || !parts[0]
                        .Items
                        .All(
                            static item => item.Node is WordNode
                                or ExpressionNode))
            ? null
            : OneLine(parts);
    }

    // One part, or a run of text and one simple element, which are a pair.
    private string? OneLine(
        ImmutableArray<ViewPart> parts)
    {
        if (parts.Any(static part => part.Comment is not null))
        {
            return null;
        }

        string? Pair(
            ViewPart first,
            ViewPart second)
            => OneLine(first) is { } start
            && OneLine(second) is { } end
            ? $"{start} {end}"
            : null;

        return parts switch
        {
            [
                var part,
            ] => OneLine(part),
            [

                {
                    IsText: true,
                } text,
                var element,
            ]
                when IsSimple(element)
                => Pair(
                    text,
                    element),
            [
                var element,

                {
                    IsText: true,
                } text,
            ]
                when IsSimple(element)
                => Pair(
                    element,
                    text),
            _ => null,
        };
    }

    private string? OneLine(
        ViewPart part)
    {
        StringBuilder text
            = new();

        var previous
            = "";

        foreach (var item in part.Items)
        {
            if (OneLine(item.Node) is not { } node)
            {
                return null;
            }

            if (text.Length > 0
                && item
                    .Before
                    .IsThere)
            {
                // The line break between two such characters has to stay.
                if (item
                    .Before
                    .LineBreaks
                    > 0
                    && HtmlNames.JoinsOverALineBreak(
                        HtmlNames.EdgeOf(
                            isLast: true,
                            previous),
                        HtmlNames.EdgeOf(
                            isLast: false,
                            node)))
                {
                    return null;
                }

                text.Append(' ');
            }

            text.Append(node);

            previous
                = node;
        }

        return text.ToString();
    }

    // One inline element with at most one attribute that holds nothing, text or an expression,
    // and any words glued to it.
    private static bool IsSimple(
        ViewPart part)
        => part
            .Items
            .Count(static item => item.Node is ElementNode)
        == 1
        && part
            .Items
            .All(
                static item => item.Node is WordNode or ExpressionNode
                    || item.Node is ElementNode
                    {
                        IsBlock: false,
                        IsTransition: false,
                    } element
                        && element
                            .Content
                            .Items
                            .All(
                                static inner => inner.Node is WordNode
                                    or ExpressionNode));

    // ------------------------------------------------------------------ elements
    private string EndTag(
        ElementNode element)
    {
        var end
            = source[
                element
                    .ContentSpan
                    .End..element
                    .Span
                    .End];

        return $"{end.TrimEnd('>', ' ', '\t', '\n', '\r', '\f')}>";
    }

    private LaidText Element(
        int column,
        int depth,
        ElementNode element,
        int tail)
    {
        if (OneLine(element) is { } line
            && column
                + line.Length
                + tail
                <= MaxLineLength)
        {
            return line;
        }

        var tag
            = StartTag(
                column,
                depth,
                element,
                tail);

        if (!element.HasEndTag)
        {
            return tag;
        }

        var end
            = EndTag(element);

        var behindTag
            = ColumnBehind(
                column,
                tag);

        if (element
            .Content
            .Items
            .IsEmpty
            || element.IsVerbatim)
        {
            return $"{tag}{OneLineBody(element)}{end}";
        }

        if (element.IsBlockInside
            && OneLineBody(element) is { } body
            && !IsTall(body)
            && behindTag
                + body.Length
                + end.Length
                + tail
                <= MaxLineLength)
        {
            return $"{tag}{body}{end}";
        }

        // Whitespace inside a tag becomes a line break, and a block element may gain one.
        var opensLeft
            = element.IsBlockInside
            || element
                .Content
                .Leading
                .IsThere
            || IsBlockElement(
                element
                    .Content
                    .Items[0]
                    .Node);

        var opensRight
            = element.IsBlockInside
            || element
                .Content
                .Trailing
                .IsThere
            || IsBlockElement(
                element
                    .Content
                    .Items[^1]
                    .Node);

        var content
            = Content(
                element.Content,
                opensLeft
                    ? (depth + 1)
                        * IndentWidth
                    : behindTag,
                depth + 1,
                isSpaced: element.IsBlockInside,
                opensRight
                    ? 0
                    : end.Length + tail);

        return LaidText.Of(
            tag,
            opensLeft
                ? $"\n{Indent(depth + 1)}"
                : "",
            content,
            opensRight
                ? IsLineBreakTaken(
                    depth,
                    element)
                    ? "\n\n"
                    : $"\n{Indent(depth)}"
                : "",
            end);
    }

    // At the left edge no indent stands in front of the end tag, and the line break behind a
    // `}` is not output: a second one is, where the page has whitespace there.
    private bool IsLineBreakTaken(
        int depth,
        ElementNode element)
    {
        var parts
            = PartsOf(element.Content);

        return depth == 0
            && !element.IsBlockInside
            && element
                .Content
                .Trailing
                .IsOutput
            && TakesTheLineBreak(
                (ViewNode?)parts[^1].Comment
                    ?? parts[^1]
                        .Items[^1]
                        .Node)
            && !parts.Aggregate(
                false,
                IsSpacedBehind);
    }

    // As an argument list: two or more attributes take a line each, a lone one stays beside the
    // name while it fits.
    private string StartTag(
        int column,
        int depth,
        ElementNode element,
        int tail)
    {
        var attributes
            = options.SortAttributes
            ? AttributeOrder.Sorted(element)
            : element.Attributes;

        var end
            = element.TagEnd;

        if (attributes.IsEmpty)
        {
            return $"<{element.Name}{end}";
        }

        if (attributes is
            [
                var only,
            ])
        {
            var line
                = $"<{element.Name} {only.Text}{end}";

            var firstLine
                = line.IndexOf(
                    '\n',
                    StringComparison.Ordinal);

            if (column
                + (firstLine < 0
                    ? line.Length
                        + WidthGluedBehindTag(
                            element,
                            tail)
                    : firstLine)
                <= MaxLineLength)
            {
                return line;
            }
        }

        var separator
            = $"\n{Indent(depth + 1)}";

        return $"<{element.Name}{separator}{string.Join(separator, attributes.Select(static attribute => attribute.Text))}{end}";
    }

    // What no line break can part from the start tag.
    private int WidthGluedBehindTag(
        ElementNode element,
        int tail)
    {
        if (!element.HasEndTag)
        {
            return tail;
        }

        if (element
            .Content
            .Items
            .IsEmpty)
        {
            return element.IsVerbatim
                ? 0
                : EndTag(element).Length
                    + tail;
        }

        if (element.IsBlockInside
            || element
                .Content
                .Leading
                .IsThere)
        {
            return 0;
        }

        var first
            = OneLine(
                element
                    .Content
                    .Items[0]
                    .Node);

        return first is null
            ? 0
            : element
                .Content
                .Items
                .Length
                == 1
                && !element
                    .Content
                    .Trailing
                    .IsThere
                ? first.Length
                    + EndTag(element).Length
                    + tail
                : first.Length;
    }

    // ------------------------------------------------------------------ C#
    /// <summary>
    /// An expression on lines of its own. In front of its first bracket a line break ends an
    /// expression, so one that breaks there gets brackets around it.
    /// </summary>
    private string Expression(
        int depth,
        ExpressionNode expression)
    {
        var margin
            = depth * IndentWidth;

        if (!expression.IsExplicit)
        {
            var text
                = pieces.LayOut(
                    expression.Code!,
                    PieceKind.Expression,
                    margin,
                    "@",
                    suffix: 0);

            if (!BreaksOutsideBrackets(text))
            {
                return text;
            }
        }

        return $"{pieces.LayOut(expression.Code!, PieceKind.Expression, margin, "@(", suffix: 1)})";
    }

    private static bool BreaksOutsideBrackets(
        string text)
    {
        if (!IsTall(text))
        {
            return false;
        }

        var brackets
            = 0;

        foreach (var token in Microsoft.CodeAnalysis.CSharp.SyntaxFactory
            .ParseTokens(text[1..]))
        {
            if (brackets == 0
                && IsTall(
                    token
                        .LeadingTrivia
                        .ToFullString()))
            {
                return true;
            }

            brackets
                += token.Text switch
                {
                    "(" or "[" => 1,
                    ")" or "]" => -1,
                    _ => 0,
                };

            if (brackets == 0
                && IsTall(
                    token
                        .TrailingTrivia
                        .ToFullString()))
            {
                return true;
            }
        }

        return false;
    }

    private LaidText Section(
        int depth,
        SectionNode section)
    {
        var body
            = InBraces(
                section.Content,
                depth,
                isSpaced: false);

        return section.Content is
        {
            Items.IsEmpty: true,
            Trailing.IsThere: false,
        }
            ? $"@section {section.Name}\n{Indent(depth)}{{}}"
            : LaidText.Of(
                $"@section {section.Name}\n{Indent(depth)}{{",
                body,
                $"\n{Indent(depth)}}}");
    }

    private LaidText InBraces(
        ViewContent content,
        int depth,
        bool isSpaced)
    {
        if (content
            .Items
            .IsEmpty)
        {
            return "";
        }

        var staysGlued
            = !content
                .Leading
                .IsThere
            && content
                .Items[0]
                .Node is not ElementNode
            {
                IsBlock: true,
            }
            || !content
                .Trailing
                .IsThere
                && content
                    .Items[^1]
                    .Node is not ElementNode
                {
                    IsBlock: true,
                };

        return staysGlued
            ? throw new UnreadableViewException("content glued to its brace")
            : LaidText.Of(
                $"\n{Indent(depth + 1)}",
                Content(
                    content,
                    (depth + 1)
                        * IndentWidth,
                    depth + 1,
                    isSpaced,
                    tail: 0));
    }

    private LaidText Code(
        CodeNode code,
        int depth,
        bool isSpaced)
    {
        var margin
            = depth * IndentWidth;

        var starts
            = MarkupStarts.AreSpaced(
                code.Code,
                [
                    ..code
                        .Markup
                        .Select(EndsSpaced),
                ],
                isSpaced
                    && code.Kind != CodeKind.Members);

        if (code.Kind == CodeKind.Statement)
        {
            return WithMarkup(
                pieces.LayOut(
                    code.Code,
                    PieceKind.Statement,
                    margin,
                    "@",
                    suffix: 0),
                code,
                margin,
                starts);
        }

        var body
            = WithMarkup(
                pieces.LayOut(
                    code.Code,
                    code.Kind == CodeKind.Members
                        ? PieceKind.Members
                        : PieceKind.Statements,
                    margin + IndentWidth,
                    prefix: "",
                    suffix: 0),
                code,
                margin + IndentWidth,
                starts);

        var start
            = code.Kind == CodeKind.Members
            ? $"@functions\n{Indent(depth)}{{"
            : "@{";

        return body.IsEmpty
            ? $"{start}\n{Indent(depth)}}}"
            : LaidText.Of(
                $"{start}\n{Indent(depth + 1)}",
                body,
                $"\n{Indent(depth)}}}");
    }

    // Puts back what the stand-ins stand for.
    private LaidText WithMarkup(
        string text,
        CodeNode code,
        int margin,
        ImmutableArray<bool> starts)
    {
        var result
            = ImmutableArray.CreateBuilder<LaidText>();

        var start
            = 0;

        while (CodeText.Next(
            text,
            start) is { } next)
        {
            var before
                = text[
                    start..next
                        .Span
                        .Start];

            if (_isText
                && next.Kind == CodeTextKind.Markup
                && IsIndentOutput(code.Markup[next.Index]))
            {
                before
                    = before.TrimEnd(' ');
            }

            result.Add(before);

            result.Add(
                next.Kind switch
                {
                    CodeTextKind.Comment => (LaidText)Raw(
                        code.Comments[next.Index]),
                    CodeTextKind.Template => Raw(code.Templates[next.Index]),
                    _ when _isText => PlainMarkup(code.Markup[next.Index]),
                    _ => Markup(
                        text,
                        next.Span,
                        code.Markup[next.Index],
                        margin,
                        starts[next.Index]),
                });

            start
                = next
                    .Span
                    .End;
        }

        result.Add(text[start..]);

        return LaidText.Of(result.ToImmutable());
    }

    // What stands in front of `@:` on its line is part of the text, as is nothing at all.
    private static bool IsIndentOutput(
        ViewContent content)
        => content
            .Leading
            .IsOutput
        || content
            .Items[0]
            .Node is OpaqueNode
        {
            Kind: OpaqueKind.Line,
        };

    // A run of plain text in C#: its lines as they are written, up to the line break the C#
    // has behind it.
    private string PlainMarkup(
        ViewContent content)
    {
        var start
            = content
                .Items[0]
                .Node
                .Span
                .Start;

        var end
            = content
                .Items[^1]
                .Node
                .Span
                .End;

        while (IsIndentOutput(content)
            && start > 0
            && source[
                start - 1] is ' ' or '\t')
        {
            start--;
        }

        while (content
            .Trailing
            .IsOutput
            && end < source.Length
            && source[end] is ' ' or '\t')
        {
            end++;
        }

        return source[start..end];
    }

    private string Raw(
        TextSpan span)
        => source.Substring(
            span.Start,
            span.Length);

    private bool IsWhitespaceAt(
        int position)
        => position >= 0
        && position < source.Length
        && HtmlNames.IsWhitespace(source[position]);

    private static bool IsBlockElement(
        ViewNode node)
        => node is ElementNode
        {
            IsBlock: true,
        };

    private LaidText Markup(
        string text,
        TextSpan standIn,
        ViewContent content,
        int margin,
        bool isSpaced)
    {
        var lineStart
            = text.LastIndexOf(
                '\n',
                Math.Max(
                    0,
                    standIn.Start - 1))
            + 1;

        var isAlone
            = string.IsNullOrWhiteSpace(text[lineStart..standIn.Start])
            && (standIn.End == text.Length
                || text[standIn.End] == '\n');

        if (!isAlone)
        {
            throw new UnreadableViewException("markup beside C# on its line");
        }

        var isGlued
            = !IsWhitespaceAt(
                content
                    .Items[0]
                    .Node
                    .Span
                    .Start
                    - 1)
            && !IsBlockElement(
                content
                    .Items[0]
                    .Node)
            || !content
                .Trailing
                .IsThere
                && !IsWhitespaceAt(
                    content
                        .Items[^1]
                        .Node
                        .Span
                        .End)
                && !IsBlockElement(
                    content
                        .Items[^1]
                        .Node);

        if (isGlued)
        {
            throw new UnreadableViewException("content glued to its brace");
        }

        // The first line of a piece comes without its indent.
        var column
            = lineStart == 0
            ? margin
            : standIn.Start - lineStart;

        return Content(
            content,
            column,
            column / IndentWidth,
            isSpaced,
            tail: 0);
    }
}
