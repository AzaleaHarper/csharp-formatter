using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Razor.Language.Legacy;
using Microsoft.AspNetCore.Razor.Language.Syntax;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RazorNode = Microsoft.AspNetCore.Razor.Language.Syntax.SyntaxNode;

namespace Csf.Razor;

/// <summary>
/// Turns the parser's tree into the parts csf lays out. It throws
/// <see cref="UnreadableViewException"/> for a node kind it does not know, so a construct a
/// later Razor brings is never dropped.
/// </summary>
internal sealed partial class ViewReader
{
    // The attributes of ASP.NET Core's tag helpers whose value is an expression.
    private static readonly FrozenSet<string> TakesCode
        = FrozenSet.Create(
            StringComparer.OrdinalIgnoreCase,
            "asp-all-route-data",
            "asp-for",
            "asp-items",
            "asp-validation-for",
            "for",
            "model",
            "params",
            "view-data");

    private static readonly char[] Whitespace
        =
        [
            ' ',
            '\t',
            '\n',
            '\r',
            '\f',
        ];

    // How many `svg` and `math` are open: the names of HTML mean nothing in them.
    private int _foreign;

    private readonly bool _isOfVue;

    private readonly bool _isText;

    private readonly string _source;

    private readonly TagEnds _tagEnds;

    // The names of elements that hold nothing in HTML and that this view gives an end tag, as
    // `<link>` has one in a feed.
    private readonly FrozenSet<string> _withEndTag;

    private ViewReader(
        bool isText,
        RazorNode root,
        string source)
    {
        _isOfVue
            = IsOfVue(root);

        _isText
            = isText;

        _source
            = source;

        _tagEnds
            = new TagEnds(source);

        _withEndTag
            = FrozenSet.ToFrozenSet(
                [
                    ..root
                        .DescendantNodes()
                        .OfType<MarkupEndTagSyntax>()
                        .Select(
                            static end => end
                                .Name
                                .Content),
                ],
                StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The page's parts. In one that <paramref name="isText"/> the tags are words, and only its
    /// C# is laid out.
    /// </summary>
    public static ViewContent Read(
        bool isText,
        RazorNode root,
        string source)
    {
        ViewReader reader
            = new(
                isText,
                root,
                source);

        var content
            = reader.NewContent();

        foreach (var child in root.ChildNodes())
        {
            reader.ReadMarkup(
                child,
                content);
        }

        var page
            = content.Build();

        if (isText)
        {
            return page;
        }

        foreach (var span in reader.OpenVerbatim(root))
        {
            page
                = page.WithRaw(
                    span,
                    isPage: true);
        }

        return page;
    }

    private void ReadMarkup(
        RazorNode node,
        ContentBuilder content)
    {
        switch (node)
        {
            case MarkupBlockSyntax block:
            {
                ReadMarkupBlock(
                    block,
                    content);

                break;
            }
            case MarkupTextLiteralSyntax text:
            {
                content.AddText(
                    text.Span,
                    IsOutput(text.ChunkGenerator));

                break;
            }
            // Whitespace that is not output, and the first `@` of an escaped `@@`.
            case MarkupEphemeralTextLiteralSyntax:
            {
                content.AddText(
                    node.Span,
                    isOutput: false);

                break;
            }
            // The indent in front of a directive is one of these.
            case CSharpEphemeralTextLiteralSyntax
                or RazorMetaCodeSyntax
                or UnclassifiedTextLiteralSyntax:
            {
                content.AddWhitespace(
                    isOutput: false,
                    span: node.Span);

                break;
            }
            case MarkupElementSyntax element:
            {
                ReadElement(
                    content,
                    element);

                break;
            }
            case MarkupCommentBlockSyntax:
            {
                content.Add(
                    new CommentNode(
                        node.Span,
                        isHtml: true));

                break;
            }
            case RazorCommentBlockSyntax:
            {
                content.Add(
                    new CommentNode(
                        node.Span,
                        isHtml: false));

                break;
            }
            case CSharpCodeBlockSyntax code:
            {
                ReadCode(
                    code,
                    content,
                    isInCode: false);

                break;
            }
            // A node a later Razor brings: kept as it is written.
            default:
            {
                content.Add(
                    new OpaqueNode(
                        node.Span,
                        OpaqueKind.Unknown));

                break;
            }
        }
    }

    // A block of `@:` holds the two characters and then the line; any other holds markup.
    private void ReadMarkupBlock(
        MarkupBlockSyntax block,
        ContentBuilder content)
    {
        foreach (var child in block.Children)
        {
            if (child is not MarkupTransitionSyntax)
            {
                ReadMarkup(
                    child,
                    content);

                continue;
            }

            var end
                = block.EndPosition;

            while (end > child.Position
                && HtmlNames.IsWhitespace(
                    _source[
                        end - 1]))
            {
                end--;
            }

            content.Add(
                new OpaqueNode(
                    TextSpan.FromBounds(
                        child.Position,
                        end),
                    OpaqueKind.Line));

            content.AddWhitespace(
                isOutput: true,
                span: TextSpan.FromBounds(
                    end,
                    block.EndPosition));

            return;
        }
    }

    private static bool IsOutput(
        ISpanChunkGenerator? generator)
        => generator is not null
        && generator != SpanChunkGenerator.Null;

    private void ReadElement(
        ContentBuilder content,
        MarkupElementSyntax element)
    {
        var start
            = element.MarkupStartTag;

        var end
            = element.MarkupEndTag;

        // `a < b`, `a <5`: the parser takes what follows for a tag.
        if (start is
            {
                IsMarkupTransition: false,
            }
            && end is null
            && !ViewParser.IsTagName(
                start
                    .Name
                    .Content))
        {
            ReadAsText(
                content,
                start);

            start
                = null;
        }

        // The parser gives an element without its end tag all that follows as its body.
        if (start is null
            || _isText && !start.IsMarkupTransition
            || !IsWhole(start)
            || end is not null
                && !IsWhole(
                    end,
                    _source)
            || end is null
                && start
                    .ForwardSlash
                    .IsMissingOrNone()
                && !IsVoid(
                    NameOf(start)))
        {
            if (start is not null)
            {
                AddLoneTag(
                    content,
                    start.Span);
            }

            foreach (var child in element.Body)
            {
                ReadMarkup(
                    child,
                    content);
            }

            if (end is not null)
            {
                AddLoneTag(
                    content,
                    end.Span);
            }

            return;
        }

        var contentSpan
            = TextSpan.FromBounds(
                start.EndPosition,
                end?.Position ?? start.EndPosition);

        if (ReadAttributes(start) is not { } written)
        {
            content.Add(
                new OpaqueNode(
                    element.Span,
                    OpaqueKind.Unknown));

            return;
        }

        var name
            = NameOf(start);

        var (attributes,
             tagEnd)
            = WithTagEnd(
                written,
                start);

        var whitespace
            = ElementWhitespace.Of(
                name,
                attributes,
                isForeign: _foreign > 0);

        // `<p />` is open to a browser, and a tag helper may make anything of it.
        if (end is null
            && !IsVoid(name))
        {
            whitespace
                = whitespace with
                {
                    IsBlock = false,
                    IsBlockInside = false,
                };
        }

        // The text of a title is no HTML: a browser shows the tags in it.
        if (name.Equals(
            "title",
            StringComparison.OrdinalIgnoreCase)
            && element
                .Body
                .Any(static node => node is MarkupElementSyntax))
        {
            whitespace
                = whitespace with
                {
                    KeepsContent = true,
                };
        }

        var body
            = NewContent();

        void ReadBody(
            ContentBuilder into)
        {
            foreach (var child in element.Body)
            {
                ReadMarkup(
                    child,
                    into);
            }
        }

        if (end is not null && !whitespace.KeepsContent)
        {
            var foreign
                = _foreign;

            _foreign
                = name.ToUpperInvariant() switch
                {
                    "MATH" or "SVG" => foreign + 1,
                    "FOREIGNOBJECT" => 0,
                    _ => foreign,
                };

            ReadBody(body);

            _foreign
                = foreign;
        }

        content.Add(
            new ElementNode(
                end is null
                    ? start.Span
                    : element.Span,
                attributes,
                body.Build(),
                contentSpan,
                hasEndTag: end is not null,
                isTransition: start.IsMarkupTransition,
                name,
                tagEnd,
                whitespace));

        // An element that holds nothing: what the parser puts in it stands behind it.
        if (!(end is null))
        {
            return;
        }

        ReadBody(content);
    }

    private void ReadAsText(
        ContentBuilder content,
        RazorNode node)
    {
        var position
            = node.Position;

        foreach (var child in node.ChildNodes())
        {
            content.AddText(
                TextSpan.FromBounds(
                    position,
                    child.Position),
                isOutput: true);

            if (child is CSharpCodeBlockSyntax or RazorCommentBlockSyntax)
            {
                ReadMarkup(
                    child,
                    content);
            }
            else
            {
                ReadAsText(
                    content,
                    child);
            }

            position
                = child.EndPosition;
        }

        content.AddText(
            TextSpan.FromBounds(
                position,
                node.EndPosition),
            isOutput: true);
    }

    // The whitespace the parser gives a tag without its `>` stands behind it.
    private void AddLoneTag(
        ContentBuilder content,
        TextSpan span)
    {
        var end
            = span.End;

        while (HtmlNames.IsWhitespace(
            _source[
                end - 1]))
        {
            end--;
        }

        content.Add(
            new OpaqueNode(
                TextSpan.FromBounds(
                    span.Start,
                    end),
                OpaqueKind.LoneTag));

        content.AddWhitespace(
            isOutput: true,
            span: TextSpan.FromBounds(
                end,
                span.End));
    }

    // A `/>` stands right behind the last attribute, whose value gets quotes for it. Where those
    // are not known to be safe, and where the slash is a part of the value already
    // (`<a href=/shop/>`), the end stays as it is written, and the attributes in their order.
    private (ImmutableArray<ViewAttribute> Attributes, string TagEnd) WithTagEnd(
        ImmutableArray<ViewAttribute> attributes,
        MarkupStartTagSyntax start)
    {
        var hasSlash
            = !start
                .ForwardSlash
                .IsMissingOrNone();

        if (attributes is not [
            ..,
            var last,
        ])
        {
            return (attributes,
                    hasSlash
                        || IsVoid(
                            NameOf(start))
                        ? "/>"
                        : ">");
        }

        var isGlued
            = IsSlashGlued(
                last,
                start);

        if (!isGlued
            && !hasSlash
            && !IsVoid(
                NameOf(start)))
        {
            return (attributes,
                    ">");
        }

        ImmutableArray<ViewAttribute> WithLast(
            ViewAttribute attribute)
            => attributes.SetItem(
                attributes.Length - 1,
                attribute);

        if (!isGlued
            && last.BeforeSlash is { } inFront
            && !TagEnds.MayTakeTheSlash(
                WithLast(
                    last with
                    {
                        Text = inFront,
                    })))
        {
            return (WithLast(
                        last with
                        {
                            IsOpen = false,
                            Text = inFront,
                        }),
                    "/>");
        }

        return (WithLast(
                    last with
                    {
                        IsOpen = true,
                    }),
                WrittenTagEnd(
                    hasSlash,
                    start));
    }

    // `<a href=/shop/>`: the slash belongs to the value.
    private bool IsSlashGlued(
        ViewAttribute last,
        MarkupStartTagSyntax start)
        => !start
            .ForwardSlash
            .IsMissingOrNone()
        && last.BeforeSlash != last.Text
        && !HtmlNames.IsWhitespace(
            _source[
                start
                    .ForwardSlash
                    .Position
                    - 1]);

    private string WrittenTagEnd(
        bool hasSlash,
        MarkupStartTagSyntax start)
    {
        var tag
            = _source[
                start.Position..start
                    .CloseAngle
                    .Position];

        var attributesAndSlash
            = tag.TrimEnd(
                ' ',
                '\t',
                '\n',
                '\f');

        var behind
            = attributesAndSlash.Length < tag.Length
            ? " "
            : "";

        if (!hasSlash)
        {
            return $"{behind}>";
        }

        return HtmlNames.IsWhitespace(attributesAndSlash[^2])
            ? $" /{behind}>"
            : $"/{behind}>";
    }

    // Razor writes whitespace in front of an expression and drops it in front of a statement;
    // right between the braces of a block of C# (`isInCode`) it is C#'s.
    private void ReadCode(
        CSharpCodeBlockSyntax code,
        ContentBuilder content,
        bool isInCode)
    {
        var children
            = code.Children;

        for (var index = 0;
             index < children.Count;
             index++)
        {
            switch (children[index])
            {
                // The indent in front of the `@`.
                case CSharpStatementLiteralSyntax literal
                    when string.IsNullOrWhiteSpace(literal.ToString()):
                {
                    content.AddWhitespace(
                        isOutput: !isInCode
                            && index + 1
                                < children.Count
                            && children[
                                index + 1] is CSharpImplicitExpressionSyntax
                                or CSharpExplicitExpressionSyntax,
                        span: literal.Span);

                    break;
                }
                // `@if (...) {`, the rest of the block with it.
                case CSharpTransitionSyntax transition:
                {
                    ReadStatement(
                        [
                            ..children.Skip(
                                index + 1),
                        ],
                        content,
                        transition.Position);

                    return;
                }
                case CSharpImplicitExpressionSyntax
                    or CSharpExplicitExpressionSyntax:
                {
                    ReadExpression(
                        children[index],
                        content);

                    break;
                }
                case CSharpStatementSyntax statement:
                {
                    ReadCodeBlock(
                        content,
                        statement);

                    break;
                }
                case RazorDirectiveSyntax or RazorUsingDirectiveSyntax:
                {
                    ReadDirective(
                        children[index],
                        content);

                    break;
                }
                default:
                {
                    ReadMarkup(
                        children[index],
                        content);

                    break;
                }
            }
        }
    }

    private void ReadStatement(
        ImmutableArray<RazorNode> children,
        ContentBuilder content,
        int start)
    {
        var count
            = ViewParser.CountWithoutWhatFollows(children);

        var end
            = count == 0
            ? start + 1
            : children[
                count - 1]
                .EndPosition;

        var textEnd
            = end;

        // The line break behind the last `}` is not output and belongs to the gap.
        while (HtmlNames.IsWhitespace(
            _source[
                textEnd - 1]))
        {
            textEnd--;
        }

        AddCode(
            children.Take(count),
            content,
            CodeKind.Statement,
            TextSpan.FromBounds(
                start,
                textEnd));

        content.AddWhitespace(
            isOutput: false,
            span: TextSpan.FromBounds(
                textEnd,
                end));

        foreach (var child in children.Skip(count))
        {
            if (child is RazorCommentBlockSyntax)
            {
                content.Add(
                    new CommentNode(
                        child.Span,
                        isHtml: false));
            }
            else
            {
                content.AddWhitespace(
                    isOutput: false,
                    span: child.Span);
            }
        }
    }

    private static void ReadExpression(
        RazorNode expression,
        ContentBuilder content)
    {
        var isExplicit
            = expression is CSharpExplicitExpressionSyntax;

        var isPlain
            = !expression
                .DescendantNodes()
                .Any(
                    node => node is CSharpTemplateBlockSyntax
                        or MarkupBlockSyntax
                        or RazorCommentBlockSyntax);

        var text
            = expression.ToString();

        content.Add(
            new ExpressionNode(
                expression.Span,
                code: !isPlain
                    ? null
                    : isExplicit
                        ? text[2..^1]
                        : text[1..],
                isExplicit));
    }

    private void ReadCodeBlock(
        ContentBuilder content,
        CSharpStatementSyntax statement)
    {
        var body
            = (CSharpStatementBodySyntax)statement.Body;

        AddCode(
            [
                body.CSharpCode,
            ],
            content,
            CodeKind.Block,
            statement.Span);
    }

    private void ReadDirective(
        RazorNode directive,
        ContentBuilder content)
    {
        var text
            = directive
                .ToString()
                .TrimEnd();

        var name
            = text
                .Skip(1)
                .TakeWhile(char.IsLetter)
                .Aggregate(
                    new StringBuilder(),
                    static (read,
                            character) => read.Append(character))
                .ToString();

        var span
            = TextSpan.FromBounds(
                directive.Position,
                directive.Position + text.Length);

        if (name is not ("section" or "functions"))
        {
            content.Add(
                new DirectiveNode(
                    span,
                    name,
                    WithSingleSpaces(text)));

            content.AddWhitespace(
                isOutput: false,
                span: TextSpan.FromBounds(
                    span.End,
                    directive.EndPosition));

            return;
        }

        // csf has no place for a comment there: the whole of it stays as it is written.
        if (ViewParser.CommentBeforeTheBrace(directive)
            .Length
            > 0)
        {
            content.Add(
                new OpaqueNode(
                    span,
                    OpaqueKind.Unknown));
        }
        else if (name == "section")
        {
            var block
                = directive
                    .DescendantNodes()
                    .OfType<MarkupBlockSyntax>()
                    .FirstOrDefault();

            var body
                = NewContent();

            if (block is not null)
            {
                ReadMarkup(
                    block,
                    body);
            }

            content.Add(
                new SectionNode(
                    span,
                    body.Build(),
                    text[
                        "@section".Length..text.IndexOf(
                            '{',
                            StringComparison.Ordinal)]
                        .Trim()));
        }
        else
        {
            var members
                = ViewParser.MembersOf(directive);

            AddCode(
                members is null
                    ? []
                    : [
                        members,
                    ],
                content,
                CodeKind.Members,
                span);
        }

        content.AddWhitespace(
            isOutput: false,
            span: TextSpan.FromBounds(
                span.End,
                directive.EndPosition));
    }

    // A string is one token, whose spaces stay.
    private static string WithSingleSpaces(
        string directive)
    {
        StringBuilder text
            = new();

        void Append(
            SyntaxTriviaList trivia)
        {
            foreach (var part in trivia)
            {
                text.Append(
                    part.IsKind(SyntaxKind.WhitespaceTrivia)
                        ? " "
                        : part.ToFullString());
            }
        }

        foreach (var token in Microsoft.CodeAnalysis.CSharp.SyntaxFactory
            .ParseTokens(directive))
        {
            Append(token.LeadingTrivia);

            text.Append(token.Text);

            Append(token.TrailingTrivia);
        }

        return text.ToString();
    }

    private ContentBuilder NewContent()
        => new(
            _isOfVue,
            _source);

    // Everything of a statement or a type's body: C# as it is, and a stand-in for each run of
    // markup, each template inside an expression and each Razor comment.
    private void AddCode(
        IEnumerable<RazorNode> nodes,
        ContentBuilder content,
        CodeKind kind,
        TextSpan span)
    {
        CodeReader code
            = new(
                this,
                _source);

        try
        {
            foreach (var node in nodes)
            {
                code.Read(node);
            }

            content.Add(
                code.Build(
                    kind,
                    span));
        }
        catch (UnreadableViewException)
        {
            content.Add(
                new OpaqueNode(
                    span,
                    OpaqueKind.Unknown));
        }
    }

    // Where an element that keeps its whitespace is not one the parser paired: its start tag
    // stands in a block of C# or in the text of it, or its end tag is missing. Its content goes
    // on to the first end tag of its name, wherever that stands, or to the end of the page.
    private IEnumerable<TextSpan> OpenVerbatim(
        RazorNode root)
    {
        var end
            = 0;

        foreach (var (name, tag) in OpenVerbatimTags(root))
        {
            if (tag.Start < end)
            {
                continue;
            }

            end
                = EndOfVerbatim(
                    name,
                    root,
                    tag);

            yield return TextSpan.FromBounds(
                tag.Start,
                end);
        }
    }

    // A name that an element in it may have as well is null: its end tag is not the next one.
    private List<(string? Name, TextSpan Tag)> OpenVerbatimTags(
        RazorNode root)
    {
        List<(string? Name, TextSpan Tag)> tags
            = [];

        foreach (var node in root.DescendantNodes())
        {
            if (node is MarkupElementSyntax
                {
                    MarkupStartTag: { } start,
                } element
                && start
                    .ForwardSlash
                    .IsMissingOrNone()
                && !(element.MarkupEndTag is { } end
                    && !HasNameOfCode(start)
                    && IsWhole(start)
                    && IsWhole(
                        end,
                        _source))
                && !IsVoid(
                    NameOf(start))
                && ReadAttributes(start) is { } attributes
                && ElementWhitespace.Of(
                    NameOf(start),
                    attributes,
                    isForeign: false)
                    .KeepsContent)
            {
                tags.Add(
                    (NestsInItself(
                         NameOf(start))
                         ? null
                         : NameOf(start),
                     start.Span));
            }

            // In the text of an `@:` line the parser reads no tags, and in a string of C# there
            // are none for it.
            if (node is MarkupBlockSyntax line
                && line
                    .Children
                    .Any(static child => child is MarkupTransitionSyntax)
                || node is CSharpExpressionLiteralSyntax
                    or CSharpStatementLiteralSyntax)
            {
                tags.AddRange(
                    OpenTagsIn(node));
            }
        }

        return tags;
    }

    // `<h@(level)>`: Razor writes the C# of such an end tag as text, so that nothing closes it.
    private bool HasNameOfCode(
        MarkupStartTagSyntax start)
        => _source[
            start
                .Name
                .EndPosition]
        == '@';

    // `<p ...>`; not `<h@(level)>`, whose name goes on, nor `<p <b>`, which has no end.
    private static bool IsWhole(
        MarkupStartTagSyntax start)
        => start.IsMarkupTransition
        || start
            .Name
            .Content
            .Length
            > 0
            && !start
                .CloseAngle
                .IsMissingOrNone()
            && (start
                .Attributes
                .FirstOrDefault() is not { } first
                || first.Position
                    > start
                        .Name
                        .EndPosition
                || HtmlNames.IsWhitespace(
                    first
                        .ToString()
                        .FirstOrDefault(' ')));

    // `</p>` with nothing but whitespace behind its name. The parser ends the tag in front of
    // anything else (`</p/>`, `</a` and `>` on the next line) and reads the rest as text.
    private static bool IsWhole(
        MarkupEndTagSyntax end,
        string source)
        => end.IsMarkupTransition
        || !end
            .CloseAngle
            .IsMissingOrNone()
            && source
                .AsSpan(
                    end
                        .Name
                        .EndPosition,
                    end
                        .CloseAngle
                        .Position
                        - end
                            .Name
                            .EndPosition)
                .IsWhiteSpace();

    private bool IsVoid(
        string name)
        => HtmlNames.IsVoid(name)
        && !_withEndTag.Contains(name)
        && _foreign == 0;

    // With the `!` of `<!p>`, which tells Razor that no tag helper takes the element.
    private static string NameOf(
        MarkupStartTagSyntax start)
        => (start
            .Bang
            .IsMissingOrNone()
            ? ""
            : "!")
        + start
            .Name
            .Content;

    // Null when something stands among them that csf does not know, or a tag, whose `>` ends
    // this one to a browser. What nothing separates is one part: `data-@key="@value"` and
    // `@(a)@(b)` are several nodes to the parser.
    private ImmutableArray<ViewAttribute>? ReadAttributes(
        MarkupStartTagSyntax start)
    {
        if (start
            .DescendantNodes()
            .Any(
                static node => node is MarkupStartTagSyntax
                {
                    IsMarkupTransition: false,
                }))
        {
            return null;
        }

        List<ViewAttribute> attributes
            = [];

        // Where the last part ended, and whether that was the first `@` of `@@click`, a node of
        // its own in front of the attribute.
        var end
            = -1;

        var isEscaped
            = false;

        // Behind a value in quotes another attribute starts, whatever stands between them.
        var isQuoted
            = false;

        foreach (var node in start.Attributes)
        {
            var written
                = node.ToString();

            var text
                = written.Trim(Whitespace);

            if (text.Length == 0)
            {
                continue;
            }

            var attribute
                = node switch
                {
                    MarkupEphemeralTextLiteralSyntax
                        when text == "@"
                        => new ViewAttribute(
                            AttributeCode.None,
                            text,
                            text,
                            BeforeSlash: null),
                    MarkupAttributeBlockSyntax block => new ViewAttribute(
                        CodeOf(block),
                        block
                            .Name
                            .ToString(),
                        text,
                        _tagEnds.Of(
                            block,
                            text),
                        IsOpen(block),
                        ValueOf(block)),
                    MarkupMinimizedAttributeBlockSyntax block => new ViewAttribute(
                        AttributeCode.None,
                        block
                            .Name
                            .ToString(),
                        text,
                        BeforeSlash: text),
                    MarkupMiscAttributeContentSyntax
                        or RazorCommentBlockSyntax => new ViewAttribute(
                        AttributeCode.Writes,
                        Name: null,
                        text,
                        TagEnds.Of(
                            node,
                            text),
                        IsOpen: TagEnds.Of(
                            node,
                            text) is null),
                    _ => null,
                };

            if (attribute is null)
            {
                return null;
            }

            var position
                = node.Position + written.Length
                - written
                    .TrimStart(Whitespace)
                    .Length;

            if (position == end
                && !isQuoted)
            {
                attributes[^1]
                    = attribute with
                    {
                        Name
                            = isEscaped
                            ? attribute.Name
                            : null,
                        Text
                            = attributes[^1].Text + text,
                        BeforeSlash
                            = isEscaped
                            ? attribute.BeforeSlash is null
                                ? null
                                : attributes[^1].Text + attribute.BeforeSlash
                            : _tagEnds.Of(
                                attributes[^1],
                                attribute,
                                node),
                        IsOpen
                            = attribute.IsOpen
                            || attributes[^1].IsOpen
                                && node is not MarkupAttributeBlockSyntax
                                {
                                    ValueSuffix: not null,
                                },
                    };
            }
            else
            {
                attributes.Add(attribute);
            }

            isEscaped
                = node is MarkupEphemeralTextLiteralSyntax;

            isQuoted
                = node is MarkupAttributeBlockSyntax
                {
                    ValueSuffix: not null,
                };

            end
                = position + text.Length;
        }

        return
            [
                ..attributes,
            ];
    }

    // The value of an attribute a tag helper takes is C# without an `@`, and which one that is
    // the file does not say: what C# reads as a call counts for all of them but those that
    // hold JavaScript or CSS.
    private static AttributeCode CodeOf(
        MarkupAttributeBlockSyntax attribute)
    {
        var name
            = attribute
                .Name
                .ToString();

        var value
            = attribute.Value;

        if (value is null)
        {
            return AttributeCode.None;
        }

        if (value
            .DescendantNodes()
            .Any(static node => node is CSharpCodeBlockSyntax))
        {
            return value
                .DescendantNodes()
                .Any(
                    static node => node is CSharpStatementLiteralSyntax
                        or CSharpTemplateBlockSyntax
                        || node is CSharpExpressionLiteralSyntax
                            && DoesMoreThanRead(
                                Microsoft.CodeAnalysis.CSharp.SyntaxFactory
                                    .ParseExpression(node.ToString())))
                ? AttributeCode.Writes
                : AttributeCode.Reads;
        }

        if (name.Equals(
            "style",
            StringComparison.OrdinalIgnoreCase)
            || name.StartsWith(
                "on",
                StringComparison.OrdinalIgnoreCase))
        {
            return AttributeCode.None;
        }

        var code
            = Microsoft.CodeAnalysis.CSharp.SyntaxFactory.ParseExpression(
                value.ToString());

        return code.ContainsDiagnostics || code is LiteralExpressionSyntax
            ? AttributeCode.None
            : DoesMoreThanRead(code)
                ? AttributeCode.WritesUnmarked
                : TakesCode.Contains(name)
                    ? AttributeCode.Reads
                    : AttributeCode.Perhaps;
    }

    private static bool DoesMoreThanRead(
        ExpressionSyntax code)
        => code
            .DescendantNodesAndSelf()
            .Any(
                static node => node is InvocationExpressionSyntax
                {
                    Expression: not IdentifierNameSyntax
                    {
                        Identifier.ValueText: "nameof",
                    },
                }
                    or BaseObjectCreationExpressionSyntax
                    or AssignmentExpressionSyntax
                    or AwaitExpressionSyntax
                    or PostfixUnaryExpressionSyntax
                    {
                        RawKind: (int)SyntaxKind.PostIncrementExpression
                            or (int)SyntaxKind.PostDecrementExpression,
                    }
                    or PrefixUnaryExpressionSyntax
                    {
                        RawKind: (int)SyntaxKind.PreIncrementExpression
                            or (int)SyntaxKind.PreDecrementExpression,
                    });

    private static bool IsOpen(
        MarkupAttributeBlockSyntax attribute)
        => attribute.ValueSuffix is null
        && (attribute.Value is not { } value
            || value
                .ToString()
                .EndsWith('/')
            || value
                .DescendantNodes()
                .Any(static node => node is CSharpCodeBlockSyntax));

    private static string? ValueOf(
        MarkupAttributeBlockSyntax attribute)
    {
        if (attribute.Value is not { } value)
        {
            return null;
        }

        StringBuilder text
            = new();

        void Read(
            RazorNode node)
        {
            if (node is RazorCommentBlockSyntax)
            {
                return;
            }

            // Where a declaration of a `style` starts, one for each text it may be; behind its
            // colon only the value is C#'s.
            if (node is CSharpCodeBlockSyntax)
            {
                var written
                    = text.ToString();

                text.Append(
                    written.LastIndexOf(':')
                        > written.LastIndexOf(';')
                        ? ViewAttribute.Code
                            .ToString()
                        : string.Join(
                            ';',
                            WrittenText.Of(node.ToString())));

                return;
            }

            var isLeaf
                = true;

            foreach (var child in node.ChildNodes())
            {
                isLeaf
                    = false;

                Read(child);
            }

            if (!isLeaf)
            {
                return;
            }

            text.Append(node);
        }

        Read(value);

        return text.ToString();
    }

    private static IEnumerable<(string? Name, TextSpan Tag)> OpenTagsIn(
        RazorNode node)
    {
        var text
            = node.ToString();

        if (HtmlNames.OpenVerbatimTag(text) is { } tag)
        {
            yield return (NestsInItself(tag.Name)
                              ? null
                              : tag.Name,
                          new TextSpan(
                              node.Position + tag.Position,
                              tag
                                  .Name
                                  .Length
                                  + 1));
        }

        if (node is not MarkupBlockSyntax)
        {
            yield break;
        }

        foreach (Match other in KeepingTag()
            .Matches(text))
        {
            var name
                = other
                    .Groups["name"]
                    .Value;

            if (text.IndexOf(
                $"</{name}",
                other.Index,
                StringComparison.OrdinalIgnoreCase)
                >= 0
                || other
                    .Groups["option"]
                    .Success
                    && other
                        .Value
                        .Contains(
                            "value=",
                            StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            yield return (NestsInItself(name)
                              ? null
                              : name,
                          new TextSpan(
                              node.Position + other.Index,
                              name.Length + 1));
        }
    }

    private static bool NestsInItself(
        string name)
        => !HtmlNames.IsVerbatim(name)
        && !name.Equals(
            "option",
            StringComparison.OrdinalIgnoreCase);

    // A tag whose own attributes may say that its content keeps its whitespace, and an option.
    [GeneratedRegex(
        """<((?<option>(?<name>option))\b[^<>]*|(?<name>[a-z][\w:-]*)\s[^<>]*(white-space|plaintext-only|xml:space|style\s*=\s*["']?[^"':]*@))""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex KeepingTag();

    // Behind the first end tag of its name. One in a block of C# the start tag is not in may
    // not be written at all; one in an expression (`@Html.Raw("</pre>")`) is.
    private int EndOfVerbatim(
        string? name,
        RazorNode root,
        TextSpan start)
    {
        var tag
            = name is null
            ? -1
            : _source.IndexOf(
                $"</{name}",
                start.End,
                StringComparison.OrdinalIgnoreCase);

        var end
            = tag < 0
            ? -1
            : _source.IndexOf(
                '>',
                tag);

        if (end < 0)
        {
            return _source.Length;
        }

        foreach (var code in root
            .DescendantNodes()
            .OfType<CSharpCodeBlockSyntax>()
            .Where(
                code => code
                    .Span
                    .Contains(tag)
                    && !code
                        .Span
                        .Contains(start.Start)))
        {
            if (code
                .Children
                .Any(
                    static child => child is not (CSharpImplicitExpressionSyntax
                        or CSharpExplicitExpressionSyntax
                        or CSharpStatementLiteralSyntax
                        or CSharpExpressionLiteralSyntax)))
            {
                return _source.Length;
            }

            end
                = Math.Max(
                    end,
                    code.EndPosition - 1);
        }

        return end + 1;
    }

    // `{{ name }}` in the text, or an attribute that is one of Vue's directives. A script that
    // writes them the same way and keeps its gaps loses nothing.
    private static bool IsOfVue(
        RazorNode root)
        => root
            .DescendantNodes()
            .Any(
                static node => node switch
                {
                    MarkupTextLiteralSyntax => Interpolation()
                        .IsMatch(node.ToString()),
                    MarkupAttributeBlockSyntax attribute => IsDirectiveOfVue(
                        attribute
                            .Name
                            .ToString()),
                    MarkupMinimizedAttributeBlockSyntax attribute => IsDirectiveOfVue(
                        attribute
                            .Name
                            .ToString()),
                    _ => false,
                });

    [GeneratedRegex(
        @"\{\{.*\}\}",
        RegexOptions.Singleline)]
    private static partial Regex Interpolation();

    private static bool IsDirectiveOfVue(
        string name)
        => name.StartsWith(
            "v-",
            StringComparison.OrdinalIgnoreCase)
        || name.StartsWith(':')
        || name.StartsWith('@');

    private static UnreadableViewException Unknown(
        RazorNode node)
        => new($"no rule for {node.Kind}");

    private sealed class CodeReader(
        ViewReader reader,
        string source)
    {
        private readonly StringBuilder _code
            = new();

        private readonly ImmutableArray<TextSpan>.Builder _comments
            = ImmutableArray.CreateBuilder<TextSpan>();

        // The comments behind the open run of markup, each with the whitespace in front of it:
        // the run's when markup or the block's `}` follows, the C#'s when a statement does.
        private readonly List<(TextSpan Before, TextSpan Comment)> _held
            = [];

        private readonly ImmutableArray<ViewContent>.Builder _markup
            = ImmutableArray.CreateBuilder<ViewContent>();

        // The run of markup being read; the C# whitespace behind it may still belong to it.
        private ContentBuilder? _open;

        private readonly ImmutableArray<TextSpan>.Builder _templates
            = ImmutableArray.CreateBuilder<TextSpan>();

        private TextSpan _whitespace;

        public CodeNode Build(
            CodeKind kind,
            TextSpan span)
        {
            Close();

            return new CodeNode(
                span,
                _code.ToString(),
                _comments.ToImmutable(),
                kind,
                _markup.ToImmutable(),
                _templates.ToImmutable());
        }

        public void Read(
            RazorNode node)
        {
            switch (node)
            {
                case CSharpStatementLiteralSyntax
                    or CSharpExpressionLiteralSyntax:
                {
                    ReadText(node.Span);

                    break;
                }
                case RazorMetaCodeSyntax
                    or MarkupEphemeralTextLiteralSyntax
                    or UnclassifiedTextLiteralSyntax:
                {
                    ReadText(node.Span);

                    break;
                }
                // `<p>...</p> @* why *@`: a part of the markup it stands behind.
                case RazorCommentBlockSyntax
                    when _open is not null
                        && !IsFirstOnItsLine(node):
                {
                    Open()
                        .Add(
                            new CommentNode(
                                node.Span,
                                isHtml: false));

                    EndTheLine(node.EndPosition);

                    break;
                }
                // On a line of its own: what follows says whose it is.
                case RazorCommentBlockSyntax when _open is not null:
                {
                    _held.Add(
                        (_whitespace,
                         node.Span));

                    _whitespace
                        = default;

                    break;
                }
                case RazorCommentBlockSyntax:
                {
                    Close();

                    _code.Append(
                        CodeText.Comment(_comments.Count));

                    _comments.Add(node.Span);

                    break;
                }
                case CSharpTemplateBlockSyntax:
                {
                    Close();

                    _code.Append(
                        CodeText.Template(_templates.Count));

                    _templates.Add(node.Span);

                    break;
                }
                // A nested `@if` or `@name` in a code block, as a line of markup is.
                case CSharpCodeBlockSyntax block
                    when StartsWithTransition(block):
                {
                    reader.ReadCode(
                        block,
                        Open(),
                        isInCode: true);

                    break;
                }
                case CSharpCodeBlockSyntax block:
                {
                    foreach (var child in block.Children)
                    {
                        Read(child);
                    }

                    break;
                }
                case MarkupBlockSyntax:
                {
                    reader.ReadMarkup(
                        node,
                        Open());

                    break;
                }
                default:
                {
                    throw Unknown(node);
                }
            }
        }

        private void ReadText(
            TextSpan span)
        {
            if (_open is not null
                && string.IsNullOrWhiteSpace(source[span.Start..span.End]))
            {
                _whitespace
                    = TextSpan.FromBounds(
                        _whitespace.IsEmpty
                            ? span.Start
                            : _whitespace.Start,
                        span.End);

                return;
            }

            var isEndOfBlock
                = source
                    .AsSpan(
                        span.Start,
                        span.Length)
                    .TrimStart()
                    .StartsWith("}");

            if (_held.Count > 0
                && !isEndOfBlock)
            {
                CloseBeforeAStatement();
            }

            Close();

            _code.Append(
                source,
                span.Start,
                span.Length);
        }

        private void CloseBeforeAStatement()
        {
            var behind
                = _whitespace;

            (TextSpan Before, TextSpan Comment)[] held
                =
                [
                    .._held,
                ];

            _held.Clear();

            _whitespace
                = held[0].Before;

            Close();

            for (var index = 0;
                 index < held.Length;
                 index++)
            {
                _code.Append(
                    CodeText.Comment(_comments.Count));

                _comments.Add(held[index].Comment);

                var gap
                    = index + 1
                    < held.Length
                    ? held[
                        index + 1]
                        .Before
                    : behind;

                _code.Append(
                    source,
                    gap.Start,
                    gap.Length);
            }
        }

        private void Close()
        {
            if (_open is null)
            {
                return;
            }

            if (_held.Count > 0)
            {
                var behind
                    = _whitespace;

                _whitespace
                    = default;

                Open();

                _whitespace
                    = behind;
            }

            _code.Append(
                CodeText.Markup(_markup.Count));

            if (_whitespace.IsEmpty)
            {
                _code.Append('\n');
            }
            else
            {
                _code.Append(
                    source,
                    _whitespace.Start,
                    _whitespace.Length);
            }

            _markup.Add(_open.Build());

            _whitespace
                = default;

            _open
                = null;
        }

        private ContentBuilder Open()
        {
            _open
                ??= reader.NewContent();

            foreach (var (before, comment) in _held)
            {
                _open.AddWhitespace(
                    isOutput: false,
                    span: before);

                _open.Add(
                    new CommentNode(
                        comment,
                        isHtml: false));
            }

            _held.Clear();

            if (!_whitespace.IsEmpty)
            {
                _open.AddWhitespace(
                    isOutput: false,
                    span: _whitespace);

                _whitespace
                    = default;
            }

            return _open;
        }

        private bool IsFirstOnItsLine(
            RazorNode node)
        {
            var line
                = source.LastIndexOf(
                    '\n',
                    node.Position)
                + 1;

            return source
                .AsSpan(
                    line,
                    node.Position - line)
                .IsWhiteSpace();
        }

        // The line break behind a comment is the C#'s: the run has to know of it.
        private void EndTheLine(
            int position)
        {
            var end
                = source.IndexOf(
                    '\n',
                    position);

            if (end >= 0
                && source
                    .AsSpan(
                        position,
                        end - position)
                    .IsWhiteSpace())
            {
                _open!.AddWhitespace(
                    isOutput: false,
                    span: TextSpan.FromBounds(
                        position,
                        end + 1));
            }
        }

        private static bool StartsWithTransition(
            CSharpCodeBlockSyntax block)
            => block
                .Children
                .Count
            > 0
            && block.Children[0] is CSharpTransitionSyntax
                or CSharpImplicitExpressionSyntax
                or CSharpExplicitExpressionSyntax
                or CSharpStatementSyntax;
    }
}
