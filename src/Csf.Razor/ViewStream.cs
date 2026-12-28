using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Razor.Language.Legacy;
using Microsoft.AspNetCore.Razor.Language.Syntax;
using Microsoft.CodeAnalysis.Text;
using RazorNode = Microsoft.AspNetCore.Razor.Language.Syntax.SyntaxNode;

namespace Csf.Razor;

internal enum StreamItemKind
{
    /// <summary><c>@{ }</c>, <c>@if</c> and their like, <c>@functions</c>.</summary>
    Code,
    /// <summary>A Razor comment, which is not output.</summary>
    Comment,
    Directive,
    /// <summary><c>@name</c> or <c>@(...)</c>.</summary>
    Expression,
    /// <summary>What Razor reads and does not output: <c>&lt;text&gt;</c>, <c>@:</c>.</summary>
    Mark,
    Section,
    /// <summary>Characters Razor writes to the page as they are.</summary>
    Text,
    /// <summary>Whitespace that is not output.</summary>
    Whitespace,
}

/// <summary>
/// A stretch of a view's source. <paramref name="Code"/> is an expression's C#, or a block's
/// with a stand-in for each of <paramref name="Runs"/>, <paramref name="Comments"/> and
/// <paramref name="Templates"/>. <paramref name="Shell"/> is what the item holds besides those.
/// <paramref name="Id"/> is a block's own, as <see cref="ViewStream.Id"/> is a stream's.
/// </summary>
internal sealed record StreamItem(
    StreamItemKind Kind,
    TextSpan Span,
    string Code = "",
    ImmutableArray<string> Comments = default,
    int Id = 0,
    PieceKind PieceKind = PieceKind.Statement,
    ImmutableArray<ViewStream> Runs = default,
    string Shell = "",
    ImmutableArray<string> Templates = default);

/// <summary>
/// A page, or a run of markup in its C#, as the characters Razor writes and the C# between
/// them. It knows nothing of elements: which characters are a tag, a word or a gap is read from
/// the text itself (<see cref="ViewLexer"/>), so an element the parser reads differently than a
/// browser does, or half an element, is seen for what the page gets.
/// </summary>
internal sealed class ViewStream
{
    private readonly Counter _ids;

    private readonly List<StreamItem> _items
        = [];

    public ViewStream(
        string source)
        : this(
            source,
            new Counter()) { }

    private ViewStream(
        string source,
        Counter ids)
    {
        _ids
            = ids;

        Id
            = ids.Next();

        Source
            = source;
    }

    /// <summary>
    /// What the view is as a whole, the same for all its streams; the page's own is read.
    /// </summary>
    public ViewFacts Facts
        => _ids.Facts
            ??= ViewFacts.Of(this);

    /// <summary>The same in two texts whose streams follow each other in the same order.</summary>
    public int Id { get; }

    public IReadOnlyList<StreamItem> Items
        => _items;

    public string Source { get; }

    /// <summary>
    /// <paramref name="isInCode"/> says that the node stands right between the braces of a
    /// block of C#, where whitespace beside an expression is C#'s.
    /// </summary>
    public void Read(
        RazorNode node,
        bool isInCode = false)
    {
        switch (node)
        {
            case RazorCommentBlockSyntax:
            {
                Add(
                    new StreamItem(
                        StreamItemKind.Comment,
                        node.Span));

                break;
            }
            case MarkupTextLiteralSyntax text:
            {
                AddText(
                    node.Span,
                    text.ChunkGenerator is not null
                        && text.ChunkGenerator != SpanChunkGenerator.Null);

                break;
            }
            case CSharpEphemeralTextLiteralSyntax
                or MarkupEphemeralTextLiteralSyntax
                or MarkupTransitionSyntax
                or RazorMetaCodeSyntax
                or UnclassifiedTextLiteralSyntax:
            {
                AddText(
                    node.Span,
                    isOutput: false);

                break;
            }
            case MarkupStartTagSyntax
                {
                    IsMarkupTransition: true,
                }
                or MarkupEndTagSyntax
                {
                    IsMarkupTransition: true,
                }:
            {
                AddText(
                    node.Span,
                    isOutput: false);

                break;
            }
            // `a < b`: text to a browser, and Razor writes what stands in it as text too.
            case MarkupStartTagSyntax
                {
                    IsMarkupTransition: false,
                } start
                when !ViewParser.IsTagName(
                    start
                        .Name
                        .Content)
                    && Source[
                        Math.Min(
                            start
                                .OpenAngle
                                .EndPosition,
                            Source.Length - 1)]
                        != '@':
            {
                ReadChildren(
                    isWhole: false,
                    node: node);

                break;
            }
            case MarkupStartTagSyntax
                or MarkupEndTagSyntax
                or MarkupCommentBlockSyntax:
            {
                ReadWhole(node);

                break;
            }
            case CSharpCodeBlockSyntax code:
            {
                ReadCode(
                    code,
                    isInCode);

                break;
            }
            case MarkupBlockSyntax block:
            {
                ReadBlock(block);

                break;
            }
            default:
            {
                ReadChildren(
                    isWhole: false,
                    node: node);

                break;
            }
        }
    }

    // The characters no child has are the node's own tokens.
    private void ReadChildren(
        bool isWhole,
        RazorNode node)
    {
        var position
            = node.Position;

        foreach (var child in node.ChildNodes())
        {
            AddText(
                TextSpan.FromBounds(
                    position,
                    child.Position),
                isOutput: true);

            if (!isWhole
                || child is CSharpCodeBlockSyntax or RazorCommentBlockSyntax)
            {
                Read(child);
            }
            else
            {
                ReadWhole(child);
            }

            position
                = child.EndPosition;
        }

        AddText(
            TextSpan.FromBounds(
                position,
                node.EndPosition),
            isOutput: true);
    }

    // A tag or an HTML comment: all of it is written to the page, what the parser hands over
    // without a kind included.
    private void ReadWhole(
        RazorNode node)
        => ReadChildren(
            isWhole: true,
            node: node);

    private void ReadCode(
        CSharpCodeBlockSyntax code,
        bool isInCode)
    {
        for (var index = 0;
             index
                 < code
                     .Children
                     .Count;
             index++)
        {
            var child
                = code.Children[index];

            switch (child)
            {
                // Razor writes whitespace in front of an expression, and drops it in front of
                // a statement.
                case CSharpStatementLiteralSyntax
                    when string.IsNullOrWhiteSpace(child.ToString()):
                {
                    AddText(
                        child.Span,
                        isOutput: !isInCode
                            && index + 1
                                < code
                                    .Children
                                    .Count
                            && code.Children[
                                index + 1] is CSharpImplicitExpressionSyntax
                                or CSharpExplicitExpressionSyntax);

                    break;
                }
                case CSharpTransitionSyntax:
                {
                    ReadStatement(
                        [
                            ..code
                                .Children
                                .Skip(
                                    index + 1),
                        ],
                        child.Position);

                    return;
                }
                case CSharpImplicitExpressionSyntax
                    or CSharpExplicitExpressionSyntax:
                {
                    ReadExpression(child);

                    break;
                }
                case CSharpStatementSyntax statement:
                {
                    ReadPiece(
                        [
                            ((CSharpStatementBodySyntax)statement
                                .Body).CSharpCode,
                        ],
                        PieceKind.Statements,
                        statement.Span);

                    break;
                }
                case BaseRazorDirectiveSyntax:
                {
                    ReadDirective(child);

                    break;
                }
                default:
                {
                    Read(child);

                    break;
                }
            }
        }
    }

    private void AddText(
        TextSpan span,
        bool isOutput)
    {
        if (span.IsEmpty)
        {
            return;
        }

        if (isOutput)
        {
            if (_items is
                [
                    ..,

                    {
                        Kind: StreamItemKind.Text,
                    } last,
                ]
                && last
                    .Span
                    .End
                    == span.Start)
            {
                _items[^1]
                    = last with
                    {
                        Span
                            = TextSpan.FromBounds(
                                last
                                    .Span
                                    .Start,
                                span.End),
                    };

                return;
            }

            Add(
                new StreamItem(
                    StreamItemKind.Text,
                    span));

            return;
        }

        Add(
            new StreamItem(
                string.IsNullOrWhiteSpace(Source[span.Start..span.End])
                    ? StreamItemKind.Whitespace
                    : StreamItemKind.Mark,
                span));
    }

    // Looking for an `else`, the parser takes the comments behind the last `}` along.
    private void ReadStatement(
        ImmutableArray<RazorNode> children,
        int start)
    {
        var count
            = children.Length;

        while (count > 0
            && (children[
                count - 1] is RazorCommentBlockSyntax
                || string.IsNullOrWhiteSpace(
                    children[
                        count - 1]
                        .ToString())))
        {
            count--;
        }

        ReadPiece(
            children[..count],
            PieceKind.Statement,
            TextSpan.FromBounds(
                start,
                count == 0
                    ? start + 1
                    : children[
                        count - 1]
                        .EndPosition));

        // The whitespace among them is C#'s.
        foreach (var child in children[count..])
        {
            Add(
                new StreamItem(
                    child is RazorCommentBlockSyntax
                        ? StreamItemKind.Comment
                        : StreamItemKind.Whitespace,
                    child.Span));
        }
    }

    private void ReadExpression(
        RazorNode expression)
    {
        var text
            = expression.ToString();

        var isExplicit
            = expression is CSharpExplicitExpressionSyntax;

        var holdsMarkup
            = expression
                .DescendantNodes()
                .Any(
                    static node => node is CSharpTemplateBlockSyntax
                        or MarkupBlockSyntax
                        or RazorCommentBlockSyntax);

        Add(
            new StreamItem(
                StreamItemKind.Expression,
                expression.Span,
                Code: holdsMarkup
                    ? ""
                    : isExplicit
                        ? text[2..^1]
                        : text[1..],
                PieceKind: PieceKind.Expression,
                Shell: holdsMarkup
                    ? text
                    : isExplicit
                        ? "@()"
                        : "@"));
    }

    private void ReadDirective(
        RazorNode directive)
    {
        var text
            = directive.ToString();

        if (text.StartsWith(
            "@functions",
            StringComparison.Ordinal))
        {
            var members
                = ViewParser.MembersOf(directive);

            ReadPiece(
                members is null
                    ? []
                    : [
                        members,
                    ],
                PieceKind.Members,
                directive.Span);

            return;
        }

        if (!text.StartsWith(
            "@section",
            StringComparison.Ordinal))
        {
            Add(
                new StreamItem(
                    StreamItemKind.Directive,
                    directive.Span));

            return;
        }

        var block
            = directive
                .DescendantNodes()
                .OfType<MarkupBlockSyntax>()
                .FirstOrDefault();

        ViewStream body
            = new(
                Source,
                _ids);

        if (block is not null)
        {
            body.Read(block);
        }

        Add(
            new StreamItem(
                StreamItemKind.Section,
                directive.Span,
                Runs: [
                    body,
                ],
                Shell: Words(
                    block is null
                        ? text
                        : $"{Source[directive.Position..block.Position]} {Source[block.EndPosition..directive.EndPosition]}")));
    }

    private void ReadPiece(
        ImmutableArray<RazorNode> nodes,
        PieceKind kind,
        TextSpan span)
    {
        var id
            = _ids.Next();

        PieceReader piece
            = new(
                _ids,
                Source);

        foreach (var node in nodes)
        {
            piece.Read(node);
        }

        piece.EndRun();

        // The `@`, `@{ }` or `@functions { }` around the C#.
        var shell
            = nodes.IsEmpty
            ? Source[span.Start..span.End]
            : $"{Source[span.Start..nodes[0].Position]} {Source[nodes[^1].EndPosition..span.End]}";

        Add(
            new StreamItem(
                StreamItemKind.Code,
                span,
                piece.Code,
                [
                    ..piece.Comments,
                ],
                id,
                kind,
                [
                    ..piece.Runs,
                ],
                Words(shell),
                [
                    ..piece.Templates,
                ]));
    }

    private static string Words(
        string text)
        => string.Join(
            ' ',
            text
                .Replace(
                    "{",
                    " { ",
                    StringComparison.Ordinal)
                .Split(
                    (char[]?)null,
                    StringSplitOptions.RemoveEmptyEntries));

    private void ReadBlock(
        MarkupBlockSyntax block)
    {
        foreach (var child in block.Children)
        {
            // `@: ...`: the line itself is kept, whatever it holds.
            if (child is MarkupTransitionSyntax)
            {
                Add(
                    new StreamItem(
                        StreamItemKind.Mark,
                        child.Span,
                        Shell: Source[child.Position..block.EndPosition]
                            .Trim()));
            }
            else
            {
                Read(child);
            }
        }
    }

    private void Add(
        StreamItem item)
        => _items.Add(item);

    private sealed class Counter
    {
        private int _count;

        public ViewFacts? Facts { get; set; }

        public int Next()
            => _count++;
    }

    private sealed class PieceReader(
        Counter ids,
        string source)
    {
        private readonly StringBuilder _code
            = new();

        private ViewStream? _run;

        public string Code
            => _code.ToString();

        public List<string> Comments { get; }
            = [];

        public List<ViewStream> Runs { get; }
            = [];

        public List<string> Templates { get; }
            = [];

        public void EndRun()
        {
            if (_run is null)
            {
                return;
            }

            _code.Append(
                CultureInfo.InvariantCulture,
                $"{CodeText.Markup(Runs.Count)}\n");

            Runs.Add(_run);

            _run
                = null;
        }

        public void Read(
            RazorNode node)
        {
            var isMarkup
                = node is MarkupBlockSyntax
                || node is CSharpCodeBlockSyntax
                    && node
                        .ChildNodes()
                        .FirstOrDefault() is CSharpTransitionSyntax
                        or CSharpRazorBlockSyntax;

            if (isMarkup)
            {
                _run
                    ??= new ViewStream(
                        source,
                        ids);

                _run.Read(
                    node,
                    isInCode: true);

                return;
            }

            var text
                = node.ToString();

            // Between two runs of markup, or behind the last.
            if (_run is not null
                && string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            if (node is CSharpCodeBlockSyntax)
            {
                foreach (var child in node.ChildNodes())
                {
                    Read(child);
                }

                return;
            }

            EndRun();

            switch (node)
            {
                case RazorCommentBlockSyntax:
                {
                    _code.Append(
                        CodeText.Comment(Comments.Count));

                    Comments.Add(text);

                    break;
                }
                case CSharpTemplateBlockSyntax:
                {
                    _code.Append(
                        CodeText.Template(Templates.Count));

                    Templates.Add(text);

                    break;
                }
                default:
                {
                    _code.Append(text);

                    break;
                }
            }
        }
    }
}
