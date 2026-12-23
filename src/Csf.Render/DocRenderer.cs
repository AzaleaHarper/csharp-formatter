using System.Runtime.InteropServices;
using Csf.Domain;

namespace Csf.Render;

/// <summary>
/// Wadler/Hughes pretty-printer. Renders a <see cref="Doc"/> to text using a width budget.
/// Algorithm: try each <see cref="DocGroup"/> flat first; fall back to broken if it overflows.
/// </summary>
public sealed class DocRenderer
{
    // Covers typical nesting depth; deeper levels grow the cache on first use.
    private const int InitialIndentCacheCount
        = 16;

    /// <summary>
    /// How deep <see cref="DocFirstFit"/> trials nest before one takes its preferred form
    /// untried: a form that does not fit costs its subtree a second walk, so the bound keeps a
    /// deep nest of lists that do not fit from costing 2^depth walks.
    /// </summary>
    private const int MaxTrialDepth
        = 6;

    /// <summary>
    /// A private-use character standing in for a text's own newline while the text passes run.
    /// </summary>
    private const char VerbatimNewlineMask
        = '\uE000';

    // Indent strings by level, so a hard line break costs an array index rather than a
    // string allocation. Grown by Array.Resize during Render; never used concurrently.
    private string[] _indentCache;

    private readonly IndentStyle _indentStyle;

    private readonly int _indentWidth;

    private readonly int _maxLineLength;

    public DocRenderer(
        IndentStyle indentStyle = IndentStyle.Space,
        int indentWidth = SpecConstants.IndentWidthCSharp,
        int maxLineLength = SpecConstants.MaxLineLength)
    {
        _indentStyle
            = indentStyle;

        _indentWidth
            = indentWidth;

        _maxLineLength
            = maxLineLength;

        _indentCache
            = BuildInitialIndentCache();
    }

    /// <summary>
    /// The indent prefix for <paramref name="level"/> (a negative level counts as 0), the
    /// same instance on every call. Internal for the tests.
    /// </summary>
    internal string IndentStringFor(
        int level)
    {
        var clampedLevel
            = Math.Max(
                0,
                level);

        EnsureIndentCacheCovers(clampedLevel);

        return _indentCache[clampedLevel];
    }

    private void EnsureIndentCacheCovers(
        int level)
    {
        if (level < _indentCache.Length)
        {
            return;
        }

        GrowIndentCache(
            level + 1);
    }

    private void GrowIndentCache(
        int requiredCount)
    {
        var oldCount
            = _indentCache.Length;

        var newCount
            = Math.Max(
                requiredCount,
                oldCount * 2);

        Array.Resize(
            ref _indentCache,
            newCount);

        for (var i = oldCount;
             i < newCount;
             i++)
        {
            _indentCache[i]
                = BuildIndentString(i);
        }
    }

    private string BuildIndentString(
        int level)
        => _indentStyle == IndentStyle.Tab
        ? new string(
            '\t',
            level)
        : new string(
            ' ',
            level * _indentWidth);

    public string Render(
        Doc doc)
    {
        RenderState renderState
            = new();

        Walk(
            doc: doc,
            isFlat: false,
            renderState: renderState);

        return PostProcess(
            renderState
                .Output
                .ToString(),
            renderState.VerbatimNewlines);
    }

    private void Walk(
        Doc doc,
        bool isFlat,
        RenderState renderState)
    {
        switch (doc)
        {
            case DocEmpty:
            {
                return;
            }
            case DocBlankLine:
            {
                EmitNewlineAtColumnZero(renderState);

                return;
            }
            case DocColumnZeroLine:
            {
                EmitNewlineAtColumnZero(renderState);

                return;
            }
            case DocText docText:
            {
                if (renderState.TrialDepth > 0
                    && docText
                        .Value
                        .StartsWith(
                            "//",
                            StringComparison.Ordinal))
                {
                    renderState
                        .CommentStarts
                        .Add(
                            renderState
                                .Output
                                .Length);
                }

                EmitText(
                    renderState,
                    docText.Value);

                return;
            }
            case DocLine docLine:
            {
                EmitLine(
                    isFlat,
                    docLine.Mode,
                    renderState);

                return;
            }
            case DocConcat docConcat:
            {
                // Keep the items still to come visible to a group's fit test.
                var items
                    = docConcat.Items;

                var frame
                    = renderState
                        .Rest
                        .Count;

                renderState
                    .Rest
                    .Add(
                        new RestFrame(
                            isFlat,
                            items));

                for (var index = 0;
                     index < items.Count;
                     index++)
                {
                    CollectionsMarshal.AsSpan(renderState.Rest)[frame]
                        .Next
                        = index + 1;

                    Walk(
                        items[index],
                        isFlat,
                        renderState);
                }

                renderState
                    .Rest
                    .RemoveAt(frame);

                return;
            }
            case DocIndent docIndent:
            {
                renderState.CurrentIndentLevel
                    += docIndent.Levels;

                Walk(
                    docIndent.Inner,
                    isFlat,
                    renderState);

                renderState.CurrentIndentLevel
                    -= docIndent.Levels;

                return;
            }
            case DocAlign docAlign:
            {
                WalkAligned(
                    docAlign,
                    isFlat,
                    renderState);

                return;
            }
            case DocFirstFit docFirstFit:
            {
                WalkFirstFit(
                    docFirstFit,
                    isFlat,
                    renderState);

                return;
            }
            case DocOutdent docOutdent:
            {
                renderState.CurrentIndentLevel
                    -= docOutdent.Levels;

                Walk(
                    docOutdent.Inner,
                    isFlat,
                    renderState);

                renderState.CurrentIndentLevel
                    += docOutdent.Levels;

                return;
            }
            case DocIfBreak docIfBreak:
            {
                Walk(
                    ChosenBranch(
                        docIfBreak,
                        isFlat,
                        renderState.GroupsBroken),
                    isFlat,
                    renderState);

                return;
            }
            case DocGroup docGroup:
            {
                EmitGroup(
                    docGroup,
                    isFlat,
                    renderState);

                return;
            }
            case DocBreakBeforeTail docBreakBeforeTail:
            {
                WalkBreakBeforeTail(
                    docBreakBeforeTail,
                    isFlat,
                    renderState);

                return;
            }
            default:
            {
                throw UnknownDoc(doc);
            }
        }
    }

    private static void EmitNewlineAtColumnZero(
        RenderState renderState)
    {
        // No indent: a directive or disabled text after a column-zero line sits flush at
        // column 0 (spec § 14); after a blank line the next DocLine indents.
        renderState
            .Output
            .Append('\n');

        renderState.CurrentColumn
            = 0;
    }

    /// <summary>
    /// Writes a text. Visitors splice in Roslyn-normalized text, whose line breaks are
    /// <c>\r\n</c>, while the source being formatted is LF by then (a CRLF file is turned to
    /// LF first; a mixed file is not formatted). So a <c>\r\n</c> inside a text is a layout
    /// line break: the next piece continues on a new line at the current indent, keeping the
    /// normalizer's relative indentation; written verbatim it would leave the lines after it
    /// at column 0. A bare <c>\n</c> belongs to a token (a verbatim or raw string's own line)
    /// or to disabled text and is written as it is. Two breaks in a row leave a blank line,
    /// whose indent <see cref="StripTrailingSpacesPerLine"/> removes.
    /// </summary>
    private void EmitText(
        RenderState renderState,
        string text)
    {
        var start
            = 0;

        int lineBreak;

        while ((lineBreak
            = text.IndexOf(
                "\r\n",
                start,
                StringComparison.Ordinal))
            >= 0)
        {
            AppendVerbatim(
                text[start..lineBreak],
                renderState);

            EmitLine(
                isFlat: false,
                lineMode: LineMode.Hard,
                renderState: renderState);

            start
                = lineBreak + 2;
        }

        AppendVerbatim(
            text[start..],
            renderState);
    }

    private static void AppendVerbatim(
        string text,
        RenderState renderState)
    {
        for (var index
                 = text.IndexOf('\n');
             index >= 0;
             index
                 = text.IndexOf(
                     '\n',
                     index + 1))
        {
            renderState
                .VerbatimNewlines
                .Add(
                    renderState
                        .Output
                        .Length
                        + index);
        }

        renderState
            .Output
            .Append(text);

        // A token's own line break (a verbatim string's) moves the cursor to that line.
        var lastNewline
            = text.LastIndexOf('\n');

        renderState.CurrentColumn
            = lastNewline < 0
            ? renderState.CurrentColumn + text.Length
            : text.Length
                - lastNewline
                - 1;
    }

    private void EmitLine(
        bool isFlat,
        LineMode lineMode,
        RenderState renderState)
    {
        if (isFlat
            && lineMode != LineMode.Hard)
        {
            if (lineMode == LineMode.Soft)
            {
                renderState
                    .Output
                    .Append(' ');

                renderState.CurrentColumn++;
            }

            return;
        }

        renderState
            .Output
            .Append('\n');

        var indentString
            = IndentStringFor(renderState.CurrentIndentLevel);

        renderState
            .Output
            .Append(indentString)
            .Append(
                ' ',
                renderState.CurrentAlignSpaces);

        renderState.CurrentColumn
            = indentString.Length + renderState.CurrentAlignSpaces;
    }

    /// <summary>
    /// Walks a <see cref="DocAlign"/>: its line breaks start at the column it starts at, the
    /// indent of the current level plus the spaces that reach that column.
    /// </summary>
    private void WalkAligned(
        DocAlign docAlign,
        bool isFlat,
        RenderState renderState)
    {
        var outerAlignSpaces
            = renderState.CurrentAlignSpaces;

        renderState.CurrentAlignSpaces
            = Math.Max(
                0,
                renderState.CurrentColumn
                    - IndentStringFor(renderState.CurrentIndentLevel).Length);

        Walk(
            docAlign.Inner,
            isFlat,
            renderState);

        renderState.CurrentAlignSpaces
            = outerAlignSpaces;
    }

    /// <summary>
    /// Walks a <see cref="DocFirstFit"/>: the preferred form, kept when its lines fit; else,
    /// the output taken back to where it started, the fallback, kept when its lines fit; else
    /// the preferred form's output put back. Each form is walked where it stands, so a form
    /// that fits is walked once. In a flat line, and past <see cref="MaxTrialDepth"/> trials
    /// deep, the preferred form untried.
    /// </summary>
    private void WalkFirstFit(
        DocFirstFit docFirstFit,
        bool isFlat,
        RenderState renderState)
    {
        if (docFirstFit.Head is { } head)
        {
            Walk(
                isFlat
                    || HeadFits(
                        head,
                        renderState)
                    ? docFirstFit.Preferred
                    : docFirstFit.Fallback,
                isFlat,
                renderState);

            return;
        }

        if (isFlat
            || renderState.TrialDepth >= MaxTrialDepth)
        {
            Walk(
                docFirstFit.Preferred,
                isFlat,
                renderState);

            return;
        }

        var start
            = RenderMark.Of(renderState);

        renderState.TrialDepth++;

        // The atom joins a form broke count only if that form is the one written.
        var atomJoinsBroken
            = renderState.AtomJoinsBroken;

        try
        {
            var preferredIsWithinWidth
                = WalksWithinWidth(
                    docFirstFit.Preferred,
                    start,
                    renderState);

            var preferredAtomJoinsBroken
                = renderState.AtomJoinsBroken;

            if (preferredIsWithinWidth
                && preferredAtomJoinsBroken == atomJoinsBroken)
            {
                return;
            }

            var preferred
                = RenderedSince.Take(
                    renderState,
                    start);

            renderState.AtomJoinsBroken
                = atomJoinsBroken;

            // Atoms break last, but the width comes first: the fallback is written when it
            // fits where the preferred form does not, or fits as well and breaks no atom.
            if (WalksWithinWidth(
                docFirstFit.Fallback,
                start,
                renderState)
                && (!preferredIsWithinWidth
                    || renderState.AtomJoinsBroken == atomJoinsBroken))
            {
                return;
            }

            start.RollBack(renderState);

            preferred.PutBack(renderState);

            renderState.AtomJoinsBroken
                = preferredAtomJoinsBroken;
        }
        finally
        {
            renderState.TrialDepth--;

            // Out of every trial, the comment positions are spent.
            if (renderState.TrialDepth == 0)
            {
                renderState
                    .CommentStarts
                    .Clear();
            }
        }
    }

    // True when the head, written flat from the current column, fits in the width: what
    // follows it is on its line only when that fits too, its groups judging that themselves.
    private bool HeadFits(
        Doc head,
        RenderState renderState)
    {
        var budget
            = _maxLineLength - renderState.CurrentColumn;

        return MeasureFlat(
            ref budget,
            head);
    }

    /// <summary>
    /// Walks <paramref name="doc"/> and tells whether no line it wrote, from
    /// <paramref name="start"/> on, runs past the width, what follows it on its last line
    /// included. A <c>//</c> comment counts for nothing (<see cref="MeasureRest"/>).
    /// </summary>
    private bool WalksWithinWidth(
        Doc doc,
        RenderMark start,
        RenderState renderState)
    {
        Walk(
            doc,
            isFlat: false,
            renderState);

        var output
            = renderState
                .Output
                .ToString(
                    start.OutputLength,
                    renderState
                        .Output
                        .Length
                        - start.OutputLength);

        var commentStarts
            = CollectionsMarshal.AsSpan(
                renderState.CommentStarts)[start.CommentCount..];

        var lineStart
            = 0;

        var startColumn
            = start.Column;

        var commentIndex
            = 0;

        int lastLineWidth;

        while (true)
        {
            var lineEnd
                = output.IndexOf(
                    '\n',
                    lineStart);

            var end
                = lineEnd < 0
                ? output.Length
                : lineEnd;

            while (commentIndex < commentStarts.Length
                && commentStarts[commentIndex] - start.OutputLength
                    < lineStart)
            {
                commentIndex++;
            }

            if (commentIndex < commentStarts.Length
                && commentStarts[commentIndex] - start.OutputLength
                    < end)
            {
                end
                    = commentStarts[commentIndex] - start.OutputLength;
            }

            lastLineWidth
                = startColumn
                + output
                    .AsSpan(
                        lineStart,
                        end - lineStart)
                    .TrimEnd(' ')
                    .Length;

            if (lastLineWidth > _maxLineLength)
            {
                return false;
            }

            if (lineEnd < 0)
            {
                break;
            }

            lineStart
                = lineEnd + 1;

            startColumn
                = 0;
        }

        var budget
            = _maxLineLength - lastLineWidth;

        var pendingSpaces
            = 0;

        return RestFits(
            ref budget,
            ref pendingSpaces,
            renderState);
    }

    private void EmitGroup(
        DocGroup docGroup,
        bool parentIsFlat,
        RenderState renderState)
    {
        if (docGroup.Id is { } id)
        {
            renderState.ForgetChoiceOf(id);
        }

        var isFlat
            = !docGroup.ShouldBreak
            && (parentIsFlat
                || FitsFlat(
                    docGroup.Inner,
                    renderState));

        if (docGroup.Id is { } named)
        {
            renderState.RecordChoiceOf(
                broke: !isFlat,
                group: named);
        }

        if (!isFlat && docGroup.IsAtomJoin)
        {
            renderState.AtomJoinsBroken++;
        }

        Walk(
            doc: docGroup.Inner,
            isFlat: isFlat,
            renderState: renderState);
    }

    /// <summary>
    /// True when <paramref name="doc"/> rendered flat, and what follows it on the same
    /// line, fit in the width from the current column. What follows is measured from
    /// <see cref="RenderState.Rest"/> up to the next line break, as a Wadler printer's
    /// fit test does; measuring the group alone would keep it flat while the <c>)</c>,
    /// <c>;</c> or <c> is X</c> written after it ran the line past the width.
    /// </summary>
    private bool FitsFlat(
        Doc doc,
        RenderState renderState)
    {
        var budget
            = _maxLineLength - renderState.CurrentColumn;

        if (!MeasureFlat(
            ref budget,
            doc))
        {
            return false;
        }

        var pendingSpaces
            = 0;

        return RestFits(
            ref budget,
            ref pendingSpaces,
            renderState);
    }

    private static bool MeasureFlat(
        ref int budget,
        Doc doc)
    {
        if (budget < 0)
        {
            return false;
        }

        switch (doc)
        {
            case DocEmpty:
            {
                return true;
            }
            case DocBlankLine:
            {
                return false;
            }
            case DocColumnZeroLine:
            {
                return false;
            }
            case DocText docText:
            {
                budget
                    -= docText
                        .Value
                        .Length;

                return budget >= 0;
            }
            case DocLine docLine:
            {
                if (docLine.Mode == LineMode.Hard)
                {
                    return false;
                }

                if (docLine.Mode == LineMode.Soft)
                {
                    budget
                        -= 1;
                }

                return budget >= 0;
            }
            case DocConcat docConcat:
            {
                foreach (var item in docConcat.Items)
                {
                    if (!MeasureFlat(
                        ref budget,
                        item))
                    {
                        return false;
                    }
                }

                return true;
            }
            case DocIndent docIndent:
            {
                return MeasureFlat(
                    ref budget,
                    docIndent.Inner);
            }
            case DocAlign docAlign:
            {
                return MeasureFlat(
                    ref budget,
                    docAlign.Inner);
            }
            case DocFirstFit docFirstFit:
            {
                return MeasureFlat(
                    ref budget,
                    docFirstFit.Preferred);
            }
            case DocOutdent docOutdent:
            {
                return MeasureFlat(
                    ref budget,
                    docOutdent.Inner);
            }
            case DocIfBreak docIfBreak:
            {
                // Read flat, the group it follows with it.
                return MeasureFlat(
                    ref budget,
                    docIfBreak.WhenFlat);
            }
            case DocBreakBeforeTail docBreakBeforeTail:
            {
                if (!MeasureFlat(
                    ref budget,
                    docBreakBeforeTail.Head))
                {
                    return false;
                }

                budget
                    -= 1;

                return MeasureFlat(
                    ref budget,
                    docBreakBeforeTail.Tail);
            }
            case DocGroup docGroup:
            {
                return !docGroup.ShouldBreak
                    && MeasureFlat(
                        ref budget,
                        docGroup.Inner);
            }
            default:
            {
                throw UnknownDoc(doc);
            }
        }
    }

    /// <summary>
    /// A <see cref="DocBreakBeforeTail"/>: the head, a space and the tail on one line while it
    /// fits (in a flat line, always); else the tail on the next line when its first line fits
    /// there, the head walked with that line break after it, so its groups see the line end
    /// at the head, and the tail one level deeper still when the head broke; else one line,
    /// the head flat, then the tail. Each is tried read flat first, then read as this
    /// breaking line renders it: the type and name stay together while they fit.
    /// </summary>
    private void WalkBreakBeforeTail(
        DocBreakBeforeTail docBreakBeforeTail,
        bool isFlat,
        RenderState renderState)
    {
        DocConcat oneLine
            = new(
                [
                    docBreakBeforeTail.Head,
                    DocText.Space,
                    docBreakBeforeTail.Tail,
                ]);

        if (isFlat
            || FitsFirstLine(
                oneLine,
                renderState))
        {
            Walk(
                oneLine,
                isFlat,
                renderState);

            return;
        }

        if (docBreakBeforeTail.TailStays)
        {
            WalkTailBesideHead(
                docBreakBeforeTail,
                isFlat,
                renderState);

            return;
        }

        var tailColumn
            = IndentStringFor(
                renderState.CurrentIndentLevel + docBreakBeforeTail.Levels)
                .Length
            + renderState.CurrentAlignSpaces;

        if (FitsFirstLineFrom(
            tailColumn,
            docBreakBeforeTail.Tail,
            renderState))
        {
            WalkTailBelowHead(
                docBreakBeforeTail,
                isFlat,
                renderState);

            return;
        }

        if (FitsFirstLine(
            oneLine,
            renderState,
            isFlat: false))
        {
            Walk(
                oneLine,
                isFlat,
                renderState);

            return;
        }

        if (FitsFirstLineFrom(
            tailColumn,
            docBreakBeforeTail.Tail,
            renderState,
            isFlat: false))
        {
            WalkTailBelowHead(
                docBreakBeforeTail,
                isFlat,
                renderState);

            return;
        }

        // The tail's line would be too long even on a line of its own (a test method's long
        // name): breaking gains nothing, so the line stays whole, its head flat.
        Walk(
            docBreakBeforeTail.Head,
            isFlat: true,
            renderState);

        Walk(
            DocText.Space,
            isFlat,
            renderState);

        Walk(
            docBreakBeforeTail.Tail,
            isFlat,
            renderState);
    }

    /// <summary>
    /// True when the first line of <paramref name="doc"/>, read as a flat group reads it,
    /// and what follows it on that line fit in the width from the current column. A line
    /// break in the doc, a hard line or the soft line of a group forced to break, ends the
    /// measure as it ends the line; a group not forced is read flat, as in
    /// <see cref="FitsFlat"/>. With <paramref name="isFlat"/> false, the doc is read as a
    /// breaking line reads it: a <see cref="DocBreakBeforeTail"/> as its broken form.
    /// </summary>
    private bool FitsFirstLine(
        Doc doc,
        RenderState renderState,
        bool isFlat = true)
        => FitsFirstLineFrom(
            renderState.CurrentColumn,
            doc,
            renderState,
            isFlat);

    /// <summary>
    /// <see cref="FitsFirstLine"/> measured from <paramref name="column"/>, the column a line
    /// starting at that indent would put <paramref name="doc"/> at, rather than the current
    /// one. With <paramref name="isFlat"/> false, the doc is read as a breaking line reads
    /// it: a <see cref="DocBreakBeforeTail"/> as its broken form.
    /// </summary>
    private bool FitsFirstLineFrom(
        int column,
        Doc doc,
        RenderState renderState,
        bool isFlat = true)
    {
        var budget
            = _maxLineLength - column;

        var pendingSpaces
            = 0;

        return MeasureRest(
            ref budget,
            doc,
            isFlat: isFlat,
            ref pendingSpaces,
            renderState.GroupsBroken) switch
        {
            RestMeasure.LineEnds => true,
            RestMeasure.Overflows => false,
            _ => RestFits(
                ref budget,
                ref pendingSpaces,
                renderState),
        };
    }

    // True when what follows the measured doc on its line, up to the next line break,
    // fits in what is left of the budget.
    private static bool RestFits(
        ref int budget,
        ref int pendingSpaces,
        RenderState renderState)
    {
        var rest
            = renderState.Rest;

        for (var frame = rest.Count - 1;
             frame >= 0;
             frame--)
        {
            var restFrame
                = rest[frame];

            for (var index = restFrame.Next;
                 index
                     < restFrame
                         .Items
                         .Count;
                 index++)
            {
                switch (MeasureRest(
                    ref budget,
                    restFrame.Items[index],
                    restFrame.IsFlat,
                    ref pendingSpaces,
                    renderState.GroupsBroken))
                {
                    case RestMeasure.LineEnds:
                    {
                        return true;
                    }
                    case RestMeasure.Overflows:
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Measures a doc that follows a group on its line, in the mode it will render in:
    /// stops at the first line break (a hard line, a blank or column-zero line, a soft
    /// line where its group breaks, a newline inside a text). A group in the rest is read
    /// in its enclosing mode unless forced to break, so its first soft line ends the line
    /// when that mode breaks (Prettier's reading).
    /// <para>
    /// Only code counts. A <c>//</c> comment ends the line's code: a comment stays as
    /// written, so a long one after code that fits makes nothing wrap (as in Prettier,
    /// whose trailing comments are line suffixes its fit test does not measure). Spaces
    /// count only once text follows them on the line, since a line's trailing spaces are
    /// stripped (<c>StripTrailingSpacesPerLine</c>); <paramref name="pendingSpaces"/>
    /// holds the spaces not yet followed by text.
    /// </para>
    /// </summary>
    private static RestMeasure MeasureRest(
        ref int budget,
        Doc doc,
        bool isFlat,
        ref int pendingSpaces,
        IReadOnlyDictionary<DocGroupId, bool> groupsBroken)
    {
        switch (doc)
        {
            case DocEmpty:
            {
                return RestMeasure.Continues;
            }
            case DocBlankLine or DocColumnZeroLine:
            {
                return RestMeasure.LineEnds;
            }
            case DocText docText:
            {
                var text
                    = docText.Value;

                if (text.StartsWith(
                    "//",
                    StringComparison.Ordinal))
                {
                    return RestMeasure.LineEnds;
                }

                var newline
                    = text.IndexOf('\n');

                var lineLength
                    = FirstLineLength(
                        text,
                        newline);

                var lineText
                    = text.AsSpan(
                        0,
                        lineLength);

                if (lineText
                    .TrimStart(' ')
                    .IsEmpty)
                {
                    pendingSpaces
                        += lineLength;
                }
                else
                {
                    budget
                        -= pendingSpaces + lineLength;

                    pendingSpaces
                        = 0;

                    if (budget < 0)
                    {
                        return RestMeasure.Overflows;
                    }
                }

                return newline < 0
                    ? RestMeasure.Continues
                    : RestMeasure.LineEnds;
            }
            case DocLine docLine:
            {
                if (docLine.Mode == LineMode.Hard
                    || !isFlat)
                {
                    return RestMeasure.LineEnds;
                }

                if (docLine.Mode == LineMode.Soft)
                {
                    pendingSpaces
                        += 1;
                }

                return RestMeasure.Continues;
            }
            case DocConcat docConcat:
            {
                foreach (var item in docConcat.Items)
                {
                    var measure
                        = MeasureRest(
                            ref budget,
                            item,
                            isFlat,
                            ref pendingSpaces,
                            groupsBroken);

                    if (measure != RestMeasure.Continues)
                    {
                        return measure;
                    }
                }

                return RestMeasure.Continues;
            }
            case DocIndent docIndent:
            {
                return MeasureRest(
                    ref budget,
                    docIndent.Inner,
                    isFlat,
                    ref pendingSpaces,
                    groupsBroken);
            }
            case DocAlign docAlign:
            {
                return MeasureRest(
                    ref budget,
                    docAlign.Inner,
                    isFlat,
                    ref pendingSpaces,
                    groupsBroken);
            }
            case DocFirstFit docFirstFit:
            {
                // Read as the form it prefers, the form a walk takes unless it runs long.
                return MeasureRest(
                    ref budget,
                    docFirstFit.Preferred,
                    isFlat,
                    ref pendingSpaces,
                    groupsBroken);
            }
            case DocOutdent docOutdent:
            {
                return MeasureRest(
                    ref budget,
                    docOutdent.Inner,
                    isFlat,
                    ref pendingSpaces,
                    groupsBroken);
            }
            case DocIfBreak docIfBreak:
            {
                return MeasureRest(
                    ref budget,
                    ChosenBranch(
                        docIfBreak,
                        isFlat,
                        groupsBroken),
                    isFlat,
                    ref pendingSpaces,
                    groupsBroken);
            }
            case DocBreakBeforeTail docBreakBeforeTail:
            {
                // In a line that breaks, read as its broken form, the line ending after the
                // head, as a group in the rest is read in a breaking mode.
                var headMeasure
                    = MeasureRest(
                        ref budget,
                        docBreakBeforeTail.Head,
                        isFlat,
                        ref pendingSpaces,
                        groupsBroken);

                if (headMeasure != RestMeasure.Continues)
                {
                    return headMeasure;
                }

                if (!isFlat && !docBreakBeforeTail.TailStays)
                {
                    return RestMeasure.LineEnds;
                }

                pendingSpaces
                    += 1;

                return MeasureRest(
                    ref budget,
                    docBreakBeforeTail.Tail,
                    isFlat,
                    ref pendingSpaces,
                    groupsBroken);
            }
            case DocGroup docGroup:
            {
                return MeasureRest(
                    ref budget,
                    docGroup.Inner,
                    isFlat && !docGroup.ShouldBreak,
                    ref pendingSpaces,
                    groupsBroken);
            }
            default:
            {
                throw UnknownDoc(doc);
            }
        }
    }

    // newline: the index of the text's first '\n', negative when it has none.
    private static int FirstLineLength(
        string text,
        int newline)
    {
        if (newline < 0)
        {
            return text.Length;
        }

        return newline > 0
            && text[
                newline - 1]
                == '\r'
            ? newline - 1
            : newline;
    }

    // A doc that follows a group takes that group's branch, flat until the group is walked.
    private static Doc ChosenBranch(
        DocIfBreak docIfBreak,
        bool isFlat,
        IReadOnlyDictionary<DocGroupId, bool> groupsBroken)
    {
        var broke
            = docIfBreak.Follows is { } follows
            ? groupsBroken.GetValueOrDefault(follows)
            : !isFlat;

        return broke
            ? docIfBreak.WhenBroken
            : docIfBreak.WhenFlat;
    }

    private static InvalidOperationException UnknownDoc(
        Doc doc)
        => new($"Unknown Doc node: {doc.GetType().Name}");

    /// <summary>
    /// The head, its groups seeing the line end after it, then a space and the tail on the
    /// head's last line: a <see cref="DocBreakBeforeTail.TailStays"/> tail never moves, and
    /// the head breaks only where it is too long by itself.
    /// </summary>
    private void WalkTailBesideHead(
        DocBreakBeforeTail docBreakBeforeTail,
        bool isFlat,
        RenderState renderState)
    {
        WalkHeadSeeingLineEndAfter(
            docBreakBeforeTail.Head,
            isFlat,
            renderState);

        Walk(
            new DocConcat(
                [
                    DocText.Space,
                    docBreakBeforeTail.Tail,
                ]),
            isFlat,
            renderState);
    }

    /// <summary>
    /// Walks <paramref name="head"/> with its groups seeing a line end after it: the break
    /// before the tail is what follows, so the head breaks only where it is too long by itself.
    /// </summary>
    private void WalkHeadSeeingLineEndAfter(
        Doc head,
        bool isFlat,
        RenderState renderState)
    {
        renderState
            .Rest
            .Add(
                new RestFrame(
                    isFlat: false,
                    items: [
                        DocLine.Hard,
                    ]));

        Walk(
            head,
            isFlat,
            renderState);

        renderState
            .Rest
            .RemoveAt(
                renderState
                    .Rest
                    .Count
                    - 1);
    }

    /// <summary>
    /// The head, its groups seeing the line end after it, then the tail on the next line,
    /// <see cref="DocBreakBeforeTail.Levels"/> deeper, one level deeper still when the head
    /// broke.
    /// </summary>
    private void WalkTailBelowHead(
        DocBreakBeforeTail docBreakBeforeTail,
        bool isFlat,
        RenderState renderState)
    {
        var headStart
            = renderState
                .Output
                .Length;

        WalkHeadSeeingLineEndAfter(
            docBreakBeforeTail.Head,
            isFlat,
            renderState);

        // A head that broke (a type chopped inside its <...>) has its items one level
        // in: the tail goes one level deeper still, so it does not read as one more item.
        var levels
            = docBreakBeforeTail.Levels
            + (HasLineBreakFrom(
                renderState,
                headStart)
                ? 1
                : 0);

        Walk(
            new DocIndent(
                levels,
                new DocConcat(
                    [
                        DocLine.Hard,
                        docBreakBeforeTail.Tail,
                    ])),
            isFlat,
            renderState);
    }

    private static bool HasLineBreakFrom(
        RenderState renderState,
        int start)
    {
        for (var index = start;
             index
                 < renderState
                     .Output
                     .Length;
             index++)
        {
            if (renderState.Output[index] == '\n')
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The text passes work line by line and know nothing of literals: inside a verbatim,
    /// raw or multi-line interpolated string, or disabled text, they would strip trailing
    /// spaces, collapse blank lines and take a line starting with <c>#</c> (a markdown
    /// heading in a raw string) for a directive, changing the text. So a text's own
    /// newlines are masked while the passes run, making its content one unbroken run of
    /// text to them. A source that already holds the mask character is passed unmasked;
    /// the round-trip check still guards it.
    /// </summary>
    private static string PostProcess(
        string source,
        List<int> verbatimNewlines)
    {
        if (verbatimNewlines.Count == 0
            || source.Contains(VerbatimNewlineMask))
        {
            return PostProcess(source);
        }

        var characters
            = source.ToCharArray();

        foreach (var position in verbatimNewlines)
        {
            characters[position]
                = VerbatimNewlineMask;
        }

        return PostProcess(
            new string(characters))
            .Replace(
                VerbatimNewlineMask,
                '\n');
    }

    private static string PostProcess(
        string source)
        => CollapseBlanksAroundDirectives(
            CollapseExcessBlankLines(
                StripTrailingSpacesPerLine(source)));

    private static string CollapseBlanksAroundDirectives(
        string source)
    {
        // A directive renders at column 0 via DocColumnZeroLine, whose leading newline
        // stacks on the previous line's own break; once trailing whitespace is stripped
        // that is a stray blank line the input never had, which the round-trip check
        // rejects. The Doc IR cannot see it before rendering, so it is removed here. A file
        // that starts with a directive has no previous line: the column-zero line's newline
        // is then the whole first line, so an empty line 0 before a directive is stray too.
        if (!source.Contains("\n\n")
            && !source.StartsWith('\n'))
        {
            return source;
        }

        var span
            = source.AsSpan();

        List<(int Start, int Length, bool IsDirective)> lines
            = new();

        var lineStart
            = 0;

        for (var i = 0;
             i <= span.Length;
             i++)
        {
            if (i < span.Length
                && span[i] != '\n')
            {
                continue;
            }

            var lineLength
                = i - lineStart;

            lines.Add(
                (lineStart,
                 lineLength,
                 StartsDirective(
                     span.Slice(
                         lineStart,
                         lineLength))));

            lineStart
                = i + 1;
        }

        System.Text.StringBuilder stringBuilder
            = new(source.Length);

        for (var k = 0;
             k < lines.Count;
             k++)
        {
            if (LineSuppressedAsBlankAroundDirective(
                k,
                lines))
            {
                continue;
            }

            var line
                = lines[k];

            stringBuilder.Append(
                span.Slice(
                    line.Start,
                    line.Length));

            if (k
                < lines.Count - 1)
            {
                stringBuilder.Append('\n');
            }
        }

        return stringBuilder.ToString();
    }

    private static bool StartsDirective(
        ReadOnlySpan<char> line)
    {
        foreach (var character in line)
        {
            if (character == ' '
                || character == '\t')
            {
                continue;
            }

            return character == '#';
        }

        return false;
    }

    private static bool LineSuppressedAsBlankAroundDirective(
        int lineIndex,
        List<(int Start, int Length, bool IsDirective)> lines)
    {
        if (lines[lineIndex].Length != 0)
        {
            return false;
        }

        if (lineIndex
            == lines.Count - 1)
        {
            return false;
        }

        if (lineIndex == 0)
        {
            return lines[1].IsDirective;
        }

        return lines[
            lineIndex - 1]
            .IsDirective
            || lines[
                lineIndex + 1]
                .IsDirective;
    }

    private static string CollapseExcessBlankLines(
        string source)
    {
        // Spec § 8: no two consecutive blank lines. The IR-level BlankLineNormalizer collapses
        // adjacent DocBlankLines, but cannot see a blank that emerges only at render time (a
        // DocBlankLine abutting a hard line across a group whose break it does not know), so
        // the rendered text is checked too.
        if (!source.Contains("\n\n\n"))
        {
            return source;
        }

        System.Text.StringBuilder stringBuilder
            = new(source.Length);

        var consecutiveNewlines
            = 0;

        foreach (var character in source)
        {
            if (character == '\n')
            {
                consecutiveNewlines++;

                if (consecutiveNewlines <= 2)
                {
                    stringBuilder.Append(character);
                }

                continue;
            }

            consecutiveNewlines
                = 0;

            stringBuilder.Append(character);
        }

        return stringBuilder.ToString();
    }

    private static string StripTrailingSpacesPerLine(
        string source)
    {
        // Spec § 1: no trailing whitespace. EmitLine indents the next line as soon as it
        // breaks, which leaves indent on a line that turns out blank.
        if (source.IndexOf(' ')
            < 0)
        {
            return source;
        }

        var span
            = source.AsSpan();

        System.Text.StringBuilder stringBuilder
            = new(source.Length);

        var lineStart
            = 0;

        for (var i = 0;
             i <= span.Length;
             i++)
        {
            if (i < span.Length
                && span[i] != '\n')
            {
                continue;
            }

            var lineEnd
                = i;

            while (lineEnd > lineStart
                && span[
                    lineEnd - 1]
                    == ' ')
            {
                lineEnd--;
            }

            stringBuilder.Append(span[lineStart..lineEnd]);

            if (i < span.Length)
            {
                stringBuilder.Append('\n');
            }

            lineStart
                = i + 1;
        }

        return stringBuilder.ToString();
    }

    private string[] BuildInitialIndentCache()
    {
        var indentCache
            = new string[InitialIndentCacheCount];

        for (var i = 0;
             i < InitialIndentCacheCount;
             i++)
        {
            indentCache[i]
                = BuildIndentString(i);
        }

        return indentCache;
    }

    private enum RestMeasure
    {
        Continues,
        LineEnds,
        Overflows,
    }
}
