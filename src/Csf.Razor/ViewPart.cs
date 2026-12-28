using System.Collections.Immutable;

namespace Csf.Razor;

/// <summary>
/// What takes a line of its own in the content of a page, a block or an element: a run of text
/// with the expressions in it, or nodes nothing separates.
/// </summary>
/// <param name="Before">The whitespace in front of it.</param>
/// <param name="Items">A run of text has whitespace between some of them.</param>
internal sealed record ViewPart(
    Gap Before,
    bool IsText,
    ImmutableArray<ViewItem> Items)
{
    /// <summary>A comment that ends this part's last line.</summary>
    public CommentNode? Comment { get; init; }

    public bool HoldsWords
        => Items.Any(static item => item.Node is WordNode);

    /// <summary>A statement block, which stands between blank lines whatever its height.</summary>
    public bool IsBlockOfCode
        => Items.Any(
            static item => item.Node is CodeNode or SectionNode);

    /// <summary>A comment on lines of its own, which belongs to what follows.</summary>
    public bool IsComment
        => Items is
        [

            {
                Node: CommentNode,
            },
        ];

    /// <summary>
    /// Whether it can stand in a sentence: not a call with arguments and no word beside it.
    /// </summary>
    public bool IsInline
        => Items is not [

            {
                Node: ExpressionNode
                {
                    HasArguments: true,
                },
            },
        ]
        && Items.All(
            static item => item.Node is WordNode
                or ExpressionNode
                or CommentNode
                || item.Node is ElementNode
                {
                    IsBlock: false,
                    IsVerbatim: false,
                });

    /// <summary>
    /// Cuts content into parts. Where nothing stands between two nodes they stay together,
    /// unless one of them is a block element: the browser starts a line there in any case.
    /// </summary>
    public static ImmutableArray<ViewPart> Of(
        ViewContent content)
    {
        List<ViewPart> parts
            = [];

        for (var index = 0;
             index
                 < content
                     .Items
                     .Length;
             index++)
        {
            var item
                = content.Items[index];

            var isGlued
                = index > 0
                && !item
                    .Before
                    .IsThere
                && !IsBlockElement(
                    content
                        .Items[
                            index - 1]
                        .Node)
                && !IsBlockElement(item.Node);

            if (isGlued)
            {
                parts[^1]
                    = parts[^1] with
                    {
                        Items
                            = parts[^1]
                                .Items
                                .Add(item),
                    };

                continue;
            }

            if (EndsTheLine(
                content,
                index))
            {
                parts[^1]
                    = parts[^1] with
                    {
                        Comment = (CommentNode)item.Node,
                    };

                continue;
            }

            parts.Add(
                new ViewPart(
                    item.Before,
                    IsText: false,
                    [
                        item,
                    ]));
        }

        return WithRunsOfText(parts);
    }

    private static bool IsBlockElement(
        ViewNode node)
        => node is ElementNode
        {
            IsBlock: true,
        };

    // `<p>...</p> @* why *@`, and nothing behind it on its line.
    private static bool EndsTheLine(
        ViewContent content,
        int index)
    {
        if (index == 0
            || content.Items[index] is not
            {
                Node: CommentNode,
                Before.LineBreaks: 0,
            })
        {
            return false;
        }

        var after
            = index + 1
            < content
                .Items
                .Length
            ? content
                .Items[
                    index + 1]
                .Before
            : content.Trailing;

        return after.LineBreaks > 0
            && content
                .Items[
                    index - 1]
                .Node is not CommentNode;
    }

    // Neighbours of words and expressions are one run of text when there is a word in it;
    // expressions alone are a part each.
    private static ImmutableArray<ViewPart> WithRunsOfText(
        List<ViewPart> parts)
    {
        var joined
            = ImmutableArray.CreateBuilder<ViewPart>();

        for (var index = 0;
             index < parts.Count;)
        {
            var count
                = 0;

            while (index + count
                < parts.Count
                && (IsOfText(
                    parts[
                        index + count])
                    || count == 0
                        && IsBehindALoneTag(parts[index]))
                && IsInASentence(
                    parts,
                    index + count))
            {
                count++;

                if (parts[
                    index + count
                        - 1]
                    .Comment is not null)
                {
                    break;
                }
            }

            var run
                = parts.GetRange(
                    index,
                    count);

            if (!run.Exists(static part => part.HoldsWords))
            {
                count
                    = Math.Max(
                        1,
                        count);

                joined.AddRange(
                    parts.GetRange(
                        index,
                        count));
            }
            else
            {
                joined.Add(
                    new ViewPart(
                        run[0].Before,
                        IsText: true,
                        [
                            ..run.SelectMany(static part => part.Items),
                        ])
                    {
                        Comment = run[^1].Comment,
                    });
            }

            index
                += count;
        }

        return joined.ToImmutable();
    }

    // `<li>Tulip`, whose end tag is left out: the text goes on behind it.
    private static bool IsBehindALoneTag(
        ViewPart part)
        => part.Items is
        [

            {
                Node: OpaqueNode
                {
                    Kind: OpaqueKind.LoneTag,
                },
            },
            ..var words,
        ]
        && part.HoldsWords
        && words.All(
            static item => item.Node is WordNode or ExpressionNode);

    // A name is part of a sentence wherever it stands in one. A call with arguments is a part
    // on its own, unless a word stands beside it.
    private static bool IsInASentence(
        List<ViewPart> parts,
        int index)
        => parts[index].HoldsWords
        || !parts[index]
            .Items
            .Any(
                static item => item.Node is ExpressionNode
                {
                    HasArguments: true,
                })
        || index > 0
            && (IsOfText(
                parts[
                    index - 1])
                && parts[
                    index - 1]
                    .HoldsWords)
        || index + 1
            < parts.Count
            && (IsOfText(
                parts[
                    index + 1])
                && parts[
                    index + 1]
                    .HoldsWords);

    private static bool IsOfText(
        ViewPart part)
        => part
            .Items
            .All(
                static item => item.Node is WordNode or ExpressionNode);
}
