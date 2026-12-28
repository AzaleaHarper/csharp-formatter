using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.ExceptionServices;
using Microsoft.AspNetCore.Razor.Language;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Razor;

/// <summary>What a view's <c>.editorconfig</c> asks of its layout.</summary>
/// <param name="SortAttributes">The <c>sort_attributes</c> rewrite is on.</param>
/// <param name="SortSystemDirectivesFirst">As for a <c>.cs</c> file's directives.</param>
public sealed record ViewOptions(
    bool SortAttributes = true,
    bool SortSystemDirectivesFirst = true);

/// <summary>
/// A formatted view. <see cref="Text"/> is null when csf left the whole view as it is, and
/// <see cref="Line"/> and <see cref="Message"/> say why: with <see cref="IsError"/> because
/// Razor cannot read it.
/// </summary>
public sealed record FormattedView(
    string? Text,
    bool IsError = false,
    int? Line = null,
    string? Message = null)
{
    /// <summary>The constructs left as they are written.</summary>
    public IReadOnlyList<KeptConstruct> Kept { get; init; }
        = [];
}

/// <summary>
/// A construct left as written: <paramref name="ByCheck"/> when its layout would have changed
/// the page, else because csf cannot lay it out.
/// </summary>
public sealed record KeptConstruct(
    bool ByCheck,
    string Reason,
    TextSpan Span);

/// <summary>
/// Formats the text of one view, and checks that the result is the same page. A construct
/// whose layout fails the check is left as written, then the one around it, then what stands
/// beside that, until the page is the same.
/// </summary>
public static class ViewFormatter
{
    private const int LargeStack
        = 256
        * 1024
        * 1024;

    // A text with fewer tags and braces than this fits any stack, however they nest.
    private const int ManyLevels
        = 400;

    private const int MaxPasses
        = 5;

    // Each try leaves at least one more construct as it is written. Behind this many it is the
    // outermost one at the place: a long page is not to be laid out once for each of its lines.
    private const int MaxSmallTries
        = 20;

    /// <summary>Formats a text whose lines end in <c>\n</c>.</summary>
    public static FormattedView Format(
        string text,
        ViewOptions options,
        Func<IReadOnlySet<string>, ICSharpPieces> piecesFor,
        CancellationToken cancellationToken = default)
    {
        FormattedView FormatIt()
            => FormatToTheEnd(
                options,
                piecesFor,
                text,
                cancellationToken);

        // Each level of nesting takes some of the stack, and a thread's own is small on some
        // systems.
        return text
            .AsSpan()
            .CountAny(
                '<',
                '{')
            < ManyLevels
            ? FormatIt()
            : OnALargeStack(FormatIt);
    }

    // Until formatting the result again changes nothing.
    private static FormattedView FormatToTheEnd(
        ViewOptions options,
        Func<IReadOnlySet<string>, ICSharpPieces> piecesFor,
        string text,
        CancellationToken cancellationToken)
    {
        var first
            = FormatOnce(
                text,
                options,
                piecesFor,
                cancellationToken);

        var last
            = first;

        int? unsettled
            = null;

        for (var pass = 1;
             pass < MaxPasses
                 && last.Text is not null;
             pass++)
        {
            var next
                = FormatOnce(
                    last.Text,
                    options,
                    piecesFor,
                    cancellationToken);

            if (next.Text == last.Text)
            {
                return first with
                {
                    Text = last.Text,
                };
            }

            unsettled
                = LineOf(
                    last.Text,
                    last
                        .Text
                        .AsSpan()
                        .CommonPrefixLength(next.Text));

            last
                = next;
        }

        return last.Text is null
            ? last
            : new FormattedView(
                Line: unsettled,
                Message: "formatting it again would change it again",
                Text: null);
    }

    private static FormattedView FormatOnce(
        string text,
        ViewOptions options,
        Func<IReadOnlySet<string>, ICSharpPieces> piecesFor,
        CancellationToken cancellationToken)
    {
        var tree
            = ViewParser.Parse(
                text,
                cancellationToken);

        if (ErrorIn(tree) is { } error)
        {
            return new FormattedView(
                IsError: true,
                Line: error
                    .Span
                    .LineIndex
                    + 1,
                Message: $"parse error: {error.Id}: {error.GetMessage(CultureInfo.InvariantCulture)}",
                Text: null);
        }

        if (CodeText.IsIn(text))
        {
            return new FormattedView(
                Line: LineOf(
                    text,
                    text.IndexOf(
                        CodeText.Mark,
                        StringComparison.Ordinal)),
                Message: "it holds a name csf uses itself, __csf_",
                Text: null);
        }

        var isText
            = ViewParser.KeepsItsLines(
                tree.Root,
                text);

        var page
            = ViewReader.Read(
                isText,
                tree.Root,
                text);

        var pieces
            = piecesFor(
                ValueNames.In(page));

        var before
            = ViewSignature.Read(
                tree.Root,
                text,
                pieces);

        Dictionary<TextSpan, KeptConstruct> kept
            = [];

        var constructs
            = Constructs(page);

        for (var number = 0;
             ;
             number++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string LayOut(
                Dictionary<TextSpan, KeptConstruct> allKept)
                => new ViewLayout(
                    allKept,
                    options,
                    pieces,
                    text)
                    .LayOut(
                        isText,
                        page);

            var formatted
                = LayOut(kept);

            var formattedTree
                = ViewParser.Parse(
                    formatted,
                    cancellationToken);

            var differences
                = ErrorIn(formattedTree) is { } formattedError
                ? [
                    new ViewDifference(
                        $"csf's layout does not parse: {formattedError.GetMessage(CultureInfo.InvariantCulture)}",
                        WhatDoesNotParse(
                            kept,
                            LayOut,
                            page,
                            text,
                            cancellationToken)),
                ]
                : ViewSignature.Differences(
                    before,
                    ViewSignature.Read(
                        formattedTree.Root,
                        formatted,
                        pieces),
                    options.SortAttributes);

            if (differences.Count == 0)
            {
                return new FormattedView(formatted)
                {
                    Kept
                        =
                        [
                            ..kept.Values,
                        ],
                };
            }

            var count
                = kept.Count;

            foreach (var difference in differences)
            {
                Keep(
                    constructs: constructs,
                    difference: difference,
                    isSmallest: number < MaxSmallTries,
                    kept: kept);
            }

            if (kept.Count > count)
            {
                continue;
            }

            // Every construct there is as it was written: the whitespace around it is not.
            if (WithMoreRaw(
                text.Length,
                differences[0]
                    .Span
                    .Start,
                page) is not { } widened)
            {
                return new FormattedView(
                    Line: LineOf(
                        text,
                        differences[0]
                            .Span
                            .Start),
                    Message: $"csf's layout would change the page here ({differences[0].What})",
                    Text: null);
            }

            page
                = widened;
        }
    }

    private static int LineOf(
        string text,
        int position)
        => text
            .AsSpan(
                0,
                Math.Min(
                    position,
                    text.Length))
            .Count('\n')
        + 1;

    // Every construct that can be left as written, inner ones included.
    private static List<TextSpan> Constructs(
        ViewContent content)
    {
        List<TextSpan> spans
            = [];

        Stack<ViewNode> open
            = new(
                content
                    .Items
                    .Select(static item => item.Node)
                    .Where(static node => node is not WordNode));

        while (open.TryPop(out var node))
        {
            spans.Add(node.Span);

            foreach (var inner in InnerNodes(node))
            {
                open.Push(inner);
            }
        }

        return spans;
    }

    // The smallest construct whose layout Razor cannot read: a parse error in the output does
    // not say which one it comes from.
    private static TextSpan WhatDoesNotParse(
        Dictionary<TextSpan, KeptConstruct> kept,
        Func<Dictionary<TextSpan, KeptConstruct>, string> layOut,
        ViewContent page,
        string text,
        CancellationToken cancellationToken)
    {
        var all
            = page
                .Items
                .Select(static item => item.Node)
                .Where(static node => node is not WordNode)
                .ToList();

        bool ParsesWith(
            IEnumerable<ViewNode> alsoKept)
        {
            Dictionary<TextSpan, KeptConstruct> tried
                = new(kept);

            foreach (var node in alsoKept)
            {
                tried.TryAdd(
                    node.Span,
                    new KeptConstruct(
                        ByCheck: true,
                        "",
                        node.Span));
            }

            return ErrorIn(
                ViewParser.Parse(
                    layOut(tried),
                    cancellationToken)) is null;
        }

        var culprit
            = all.Find(
                node => !ParsesWith(
                    all.Where(
                        other => other != node)));

        if (culprit is null)
        {
            return new TextSpan(
                0,
                text.Length);
        }

        while (InnerNodes(culprit)
            .FirstOrDefault(
                inner => ParsesWith(
                    [
                        ..all.Where(
                            other => !other
                                .Span
                                .Contains(inner.Span)),
                        inner,
                    ])) is { } next)
        {
            culprit
                = next;
        }

        return culprit.Span;
    }

    private static RazorDiagnostic? ErrorIn(
        RazorSyntaxTree tree)
        => tree
            .Diagnostics
            .FirstOrDefault(
                static diagnostic => diagnostic.Severity
                    == RazorDiagnosticSeverity.Error);

    private static IEnumerable<ViewNode> InnerNodes(
        ViewNode node)
    {
        var contents
            = node switch
            {
                CodeNode code => code.Markup,
                ElementNode element
                    =>
                    [
                        element.Content,
                    ],
                SectionNode section
                    =>
                    [
                        section.Content,
                    ],
                _ => [],
            };

        return contents
            .SelectMany(static content => content.Items)
            .Select(static item => item.Node)
            .Where(static inner => inner is not WordNode);
    }

    // Leaves the smallest construct at the place that csf still lays out as it is written, or
    // the largest.
    private static void Keep(
        List<TextSpan> constructs,
        ViewDifference difference,
        bool isSmallest,
        Dictionary<TextSpan, KeptConstruct> kept)
    {
        var place
            = difference
                .Span
                .Start;

        TextSpan? next
            = null;

        foreach (var span in constructs)
        {
            if (span.Contains(place)
                && !kept.ContainsKey(span)
                && (next is not { } best
                    || span.Length < best.Length
                        == isSmallest))
            {
                next
                    = span;
            }
        }

        if (!(next is { } found))
        {
            return;
        }

        kept.Add(
            found,
            new KeptConstruct(
                ByCheck: true,
                difference.What,
                found));
    }

    // The page with what stands around the place as one node, twice as much as there is in one
    // already; null when that is all of the page. The whitespace at its `end` goes with the last.
    private static ViewContent? WithMoreRaw(
        int end,
        int place,
        ViewContent page)
    {
        if (page
            .Items
            .IsEmpty
            || page
                .Items[0]
                .Node is OpaqueNode
            {
                Span: var raw,
            }
                && raw
                    == new TextSpan(
                        0,
                        end))
        {
            return null;
        }

        var index
            = 0;

        while (index + 1
            < page
                .Items
                .Length
            && page
                .Items[index]
                .Node
                .Span
                .End
                <= place)
        {
            index++;
        }

        var node
            = page
                .Items[index]
                .Node;

        var width
            = Math.Max(
                1,
                node
                    .Span
                    .Length);

        return page.WithRaw(
            TextSpan.FromBounds(
                Math.Max(
                    0,
                    Math.Min(
                        page
                            .Items[
                                Math.Max(
                                    0,
                                    index - 1)]
                            .Node
                            .Span
                            .Start,
                        node
                            .Span
                            .Start
                            - width)),
                Math.Max(
                    page
                        .Items[
                            Math.Min(
                                page
                                    .Items
                                    .Length
                                    - 1,
                                index + 1)]
                        .Node
                        .Span
                        .Start
                        + 1,
                    index
                        >= page
                            .Items
                            .Length
                            - 2
                        ? end
                        : Math.Min(
                            page
                                .Items[^1]
                                .Node
                                .Span
                                .End,
                            node
                                .Span
                                .End
                                + width))),
            isPage: true);
    }

    private static T OnALargeStack<T>(
        Func<T> work)
    {
        T? result
            = default;

        ExceptionDispatchInfo? failure
            = null;

        Thread thread
            = new(
                () =>
                {
                    try
                    {
                        result
                            = work();
                    }
                    catch (Exception exception)
                    {
                        failure
                            = ExceptionDispatchInfo.Capture(exception);
                    }
                },
                LargeStack);

        thread.Start();

        thread.Join();

        failure?.Throw();

        return result!;
    }
}
