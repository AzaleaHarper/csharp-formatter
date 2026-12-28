using System.Collections.Immutable;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Razor;

/// <summary>
/// The whitespace between two neighbours of a page. <paramref name="IsOutput"/> says whether
/// any of it reaches the page: the line break behind a block's <c>}</c> and the indent in front
/// of its <c>@</c> do not. <paramref name="LineBreaks"/> counts them all, output or not.
/// </summary>
internal readonly record struct Gap(
    bool IsOutput,
    bool IsThere,
    int LineBreaks)
{
    public bool HasBlankLine
        => LineBreaks > 1;

    public static Gap None
        => default;
}

/// <summary>One part of a page and the place it was read from.</summary>
internal abstract class ViewNode(
    TextSpan span)
{
    public TextSpan Span { get; }
        = span;

    /// <summary>
    /// The node with what is in <paramref name="span"/> kept as it is written, or null when no
    /// content of it holds all of that.
    /// </summary>
    public virtual ViewNode? WithRaw(
        TextSpan span)
        => null;
}

/// <summary>A node and the whitespace in front of it.</summary>
internal readonly record struct ViewItem(
    Gap Before,
    ViewNode Node);

/// <summary>What stands between two tags or two braces, in order.</summary>
internal sealed record ViewContent(
    ImmutableArray<ViewItem> Items,
    Gap Trailing)
{
    public static readonly ViewContent Empty
        = new(
            [],
            Gap.None);

    /// <summary>The whitespace right behind the opening tag or brace.</summary>
    public Gap Leading
        => Items.IsEmpty
        ? Trailing
        : Items[0].Before;

    /// <summary>
    /// The content with everything in <paramref name="span"/> kept as it is written: as one
    /// node, or in the one element or block that holds all of it. At the edges of the page
    /// the whitespace there is kept with it.
    /// </summary>
    public ViewContent WithRaw(
        TextSpan span,
        bool isPage = false)
    {
        var first
            = 0;

        while (first < Items.Length
            && Items[first]
                .Node
                .Span
                .End
                <= span.Start)
        {
            first++;
        }

        var last
            = first;

        while (last + 1
            < Items.Length
            && Items[
                last + 1]
                .Node
                .Span
                .Start
                < span.End)
        {
            last++;
        }

        if (first == Items.Length)
        {
            return this;
        }

        var inner
            = first == last
            ? Items[first]
                .Node
                .WithRaw(span)
            : null;

        var isFromTheStart
            = isPage
            && inner is null
            && first == 0
            && span.Start == 0;

        var isToTheEnd
            = isPage
            && inner is null
            && last
                == Items.Length - 1
            && span.End
                > Items[last]
                    .Node
                    .Span
                    .End;

        return this with
        {
            Trailing
                = isToTheEnd
                ? Gap.None
                : Trailing,
            Items
                = Items
                    .RemoveRange(
                        first,
                        last - first
                            + 1)
                    .Insert(
                        first,
                        Items[first] with
                        {
                            Before
                                = isFromTheStart
                                ? Gap.None
                                : Items[first].Before,
                            Node
                                = inner
                                ?? new OpaqueNode(
                                    TextSpan.FromBounds(
                                        isFromTheStart
                                            ? 0
                                            : Items[first]
                                                .Node
                                                .Span
                                                .Start,
                                        isToTheEnd
                                            ? span.End
                                            : Items[last]
                                                .Node
                                                .Span
                                                .End),
                                    OpaqueKind.Unknown),
                        }),
        };
    }
}

/// <summary>A run of characters without collapsible whitespace, as the file spells it.</summary>
internal sealed class WordNode(
    TextSpan span,
    string text)
    : ViewNode(span)
{
    public string Text { get; }
        = text;
}

/// <summary>
/// An expression written to the page: <c>@name</c> or <c>@(...)</c>. <paramref name="code"/> is
/// null when it holds markup or a Razor comment, which C#'s parser cannot read.
/// </summary>
internal sealed class ExpressionNode(
    TextSpan span,
    string? code,
    bool isExplicit)
    : ViewNode(span)
{
    public string? Code { get; }
        = code;

    /// <summary>It calls something with arguments, or holds markup.</summary>
    public bool HasArguments
        => Code
            ?.Replace(
                "()",
                "",
                StringComparison.Ordinal)
            .Contains(
                '(',
                StringComparison.Ordinal)
        ?? true;

    public bool IsExplicit { get; }
        = isExplicit;
}

internal enum OpaqueKind
{
    /// <summary>A doctype, a processing instruction, a CDATA section.</summary>
    Declaration,
    /// <summary><c>@:</c> up to its line's end, which ends it.</summary>
    Line,
    /// <summary>A start tag without its end tag, or the other way round.</summary>
    LoneTag,
    /// <summary>What csf has no rule for.</summary>
    Unknown,
}

/// <summary>A construct kept as it is written.</summary>
internal sealed class OpaqueNode(
    TextSpan span,
    OpaqueKind kind)
    : ViewNode(span)
{
    public OpaqueKind Kind { get; }
        = kind;
}

/// <summary>A Razor comment, or an HTML one, which is part of the page.</summary>
internal sealed class CommentNode(
    TextSpan span,
    bool isHtml)
    : ViewNode(span)
{
    public bool IsHtml { get; }
        = isHtml;
}

/// <summary>What the value of an attribute is to C#.</summary>
internal enum AttributeCode
{
    /// <summary>Text.</summary>
    None,
    /// <summary>Text that C# could read, should a tag helper take the attribute.</summary>
    Perhaps,
    /// <summary>It reads values: <c>@Model.Name</c>.</summary>
    Reads,
    /// <summary>It may change what another value reads: a call, <c>@(++row)</c>.</summary>
    Writes,
    /// <summary>The same without an <c>@</c>, as a tag helper's attribute has it.</summary>
    WritesUnmarked,
}

/// <summary>
/// One attribute of a start tag, or what stands between attributes: a comment or C#, whose
/// <see cref="Name"/> is null. So is that of several parts with nothing between them
/// (<c>data-@key="@value"</c>), which are one part.
/// </summary>
/// <param name="IsOpen">
/// It may go on in what stands behind it: a value without quotes that holds C#, which may be
/// empty (<c>value=@Model.Query</c>), or that ends in a <c>/</c>, and C# that writes a name
/// and its <c>=</c>.
/// </param>
/// <param name="Value">
/// The value without its quotes and with <see cref="Code"/> for C# in it that csf cannot read.
/// </param>
/// <param name="BeforeSlash">
/// It right in front of a <c>/&gt;</c>, a value in quotes; null where that is not known to be
/// safe.
/// </param>
internal sealed record ViewAttribute(
    AttributeCode CodeKind,
    string? Name,
    string Text,
    string? BeforeSlash,
    bool IsOpen = false,
    string? Value = null)
{
    public const char Code
        = '\uFFFC';
}

internal sealed class ElementNode(
    TextSpan span,
    ImmutableArray<ViewAttribute> attributes,
    ViewContent content,
    TextSpan contentSpan,
    bool hasEndTag,
    bool isTransition,
    string name,
    string tagEnd,
    ElementWhitespace whitespace)
    : ViewNode(span)
{
    public ImmutableArray<ViewAttribute> Attributes { get; }
        = attributes;

    public ViewContent Content { get; }
        = content;

    /// <summary>From behind the start tag's <c>&gt;</c> up to the end tag.</summary>
    public TextSpan ContentSpan { get; }
        = contentSpan;

    public bool HasEndTag { get; }
        = hasEndTag;

    /// <summary>
    /// Whether csf may add whitespace beside its tags: the browser starts a line for it
    /// whatever is written there.
    /// </summary>
    public bool IsBlock { get; }
        = !isTransition && whitespace.IsBlock;

    /// <summary>Whether it may add whitespace just inside them.</summary>
    public bool IsBlockInside { get; }
        = !isTransition && whitespace.IsBlockInside;

    /// <summary><c>&lt;text&gt;</c>, whose tags are not part of the page.</summary>
    public bool IsTransition { get; }
        = isTransition;

    /// <summary>Its content stays as it is written.</summary>
    public bool IsVerbatim { get; }
        = whitespace.KeepsContent;

    public string Name { get; }
        = name;

    /// <summary>What ends its start tag: <c>&gt;</c>, <c>/&gt;</c>.</summary>
    public string TagEnd { get; }
        = tagEnd;

    public override ViewNode? WithRaw(
        TextSpan span)
        => ContentSpan.Contains(span)
        && !IsVerbatim
        ? new ElementNode(
            Span,
            Attributes,
            Content.WithRaw(span),
            ContentSpan,
            HasEndTag,
            IsTransition,
            Name,
            TagEnd,
            whitespace)
        : null;
}

internal enum CodeKind
{
    /// <summary><c>@{ ... }</c></summary>
    Block,
    /// <summary><c>@functions { ... }</c></summary>
    Members,
    /// <summary><c>@if</c>, <c>@foreach</c>, <c>@using (...)</c> and their like.</summary>
    Statement,
}

/// <summary>
/// C# statements or members. <see cref="Code"/> is the C# alone, with
/// <see cref="CodeText.Markup"/>, <see cref="CodeText.Template"/> and
/// <see cref="CodeText.Comment"/> standing in for the pieces that are not C#.
/// </summary>
internal sealed class CodeNode(
    TextSpan span,
    string code,
    ImmutableArray<TextSpan> comments,
    CodeKind kind,
    ImmutableArray<ViewContent> markup,
    ImmutableArray<TextSpan> templates)
    : ViewNode(span)
{
    public string Code { get; }
        = code;

    public ImmutableArray<TextSpan> Comments { get; }
        = comments;

    public CodeKind Kind { get; }
        = kind;

    public ImmutableArray<ViewContent> Markup { get; }
        = markup;

    public ImmutableArray<TextSpan> Templates { get; }
        = templates;

    public override ViewNode? WithRaw(
        TextSpan span)
    {
        for (var index = 0;
             index < Markup.Length;
             index++)
        {
            if (Markup[index].Items is
                [
                    var first,
                    ..,
                ] items
                && first
                    .Node
                    .Span
                    .Start
                    <= span.Start
                && items[^1]
                    .Node
                    .Span
                    .End
                    >= span.End)
            {
                return new CodeNode(
                    Span,
                    Code,
                    Comments,
                    Kind,
                    Markup.SetItem(
                        index,
                        Markup[index].WithRaw(span)),
                    Templates);
            }
        }

        return null;
    }
}

/// <summary><c>@section Name { ... }</c></summary>
internal sealed class SectionNode(
    TextSpan span,
    ViewContent content,
    string name)
    : ViewNode(span)
{
    public ViewContent Content { get; }
        = content;

    public string Name { get; }
        = name;

    public override ViewNode? WithRaw(
        TextSpan span)
        => Content.Items is
        [
            var first,
            ..,
            var last,
        ]
        && first
            .Node
            .Span
            .Start
            <= span.Start
        && last
            .Node
            .Span
            .End
            >= span.End
        ? new SectionNode(
            Span,
            Content.WithRaw(span),
            Name)
        : null;
}

/// <summary>
/// A directive of one line; <paramref name="text"/> has single spaces, but for those in a
/// string.
/// </summary>
internal sealed class DirectiveNode(
    TextSpan span,
    string name,
    string text)
    : ViewNode(span)
{
    public string Name { get; }
        = name;

    public string Text { get; }
        = text;
}
