using System.Runtime.InteropServices;
using Csf.Domain;

namespace Csf.Render;

/// <summary>
/// Wadler/Hughes pretty-printer. Renders a <see cref="Doc"/> to text using a width budget.
/// Algorithm: try each <see cref="DocGroup"/> flat first; fall back to broken if it overflows.
/// </summary>
public sealed class DocRenderer
{
    /// <summary>
    /// Initial size of the per-instance indent-string cache. 16 covers typical C#
    /// nesting depth (production code rarely exceeds 8); deeper levels trigger
    /// <see cref="GrowIndentCache"/> on first hit, doubling the array.
    /// </summary>
    private const int InitialIndentCacheCount
        = 16;

    /// <summary>
    /// A private-use character standing in for a text's own newline while the text passes run.
    /// </summary>
    private const char VerbatimNewlineMask
        = '\uE000';

    // Indent strings for this renderer's resolved (style, width), cached so each hard
    // line break costs an array index instead of a fresh `new string` allocation. Sized
    // to InitialIndentCacheCount at construction; grows on first request beyond bounds.
    // Mutable (Array.Resize) but only mutated by Render-time code, never concurrently.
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
    /// Returns the indent prefix for <paramref name="level"/> at this renderer's
    /// resolved <see cref="IndentStyle"/> + <c>indentWidth</c>. Cached: repeated calls
    /// at the same level return the same string instance, replacing the per-line
    /// <c>new string</c> allocation of the prior static <c>RenderState.IndentString</c>
    /// with an O(1) array index. Negative levels clamp to 0.
    /// </summary>
    /// <remarks>
    /// Internal for the unit-test seam. The cache grows on first access beyond its
    /// current size; pre-existing entries keep their identity across growth (verified
    /// by <c>DocRendererIndentCacheTests.IndentStringFor_Cache_Growth_Preserves_Identity</c>).
    /// </remarks>
    internal string IndentStringFor(
        int level)
    {
        var clampedLevel
            = Math
                .Max(
                    0,
                    level);

        EnsureIndentCacheCovers(
            clampedLevel);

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
            = _indentCache
                .Length;

        var newCount
            = Math
                .Max(
                    requiredCount,
                    oldCount * 2);

        Array
            .Resize(
                ref _indentCache,
                newCount);

        for (
            var i = oldCount;
            i < newCount;
            i++)
        {
            _indentCache[i]
                = BuildIndentString(
                    i);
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
                EmitNewlineAtColumnZero(
                    renderState);

                return;
            }
            case DocColumnZeroLine:
            {
                EmitNewlineAtColumnZero(
                    renderState);

                return;
            }
            case DocText docText:
            {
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
                    = docConcat
                        .Items;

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

                for (
                    var index = 0;
                    index < items.Count;
                    index++)
                {
                    CollectionsMarshal
                        .AsSpan(
                            renderState.Rest)[frame]
                        .Next
                        = index + 1;

                    Walk(
                        items[index],
                        isFlat,
                        renderState);
                }

                renderState
                    .Rest
                    .RemoveAt(
                        frame);

                return;
            }
            case DocIndent docIndent:
            {
                renderState
                    .CurrentIndentLevel
                    += docIndent
                        .Levels;

                Walk(
                    docIndent.Inner,
                    isFlat,
                    renderState);

                renderState
                    .CurrentIndentLevel
                    -= docIndent
                        .Levels;

                return;
            }
            case DocOutdent docOutdent:
            {
                renderState
                    .CurrentIndentLevel
                    -= docOutdent
                        .Levels;

                Walk(
                    docOutdent.Inner,
                    isFlat,
                    renderState);

                renderState
                    .CurrentIndentLevel
                    += docOutdent
                        .Levels;

                return;
            }
            case DocIfBreak docIfBreak:
            {
                Walk(
                    BranchIsFlat(
                        docIfBreak,
                        renderState.GroupIsFlat,
                        isFlat)
                        ? docIfBreak
                            .WhenFlat
                        : docIfBreak
                            .WhenBroken,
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
            case DocFirstLineChoice docFirstLineChoice:
            {
                // In a flat line the first option is the line's flat form, as a group's is.
                Walk(
                    isFlat
                        || FitsFirstLine(
                            docFirstLineChoice.WhenFirstLineFits,
                            renderState)
                        ? docFirstLineChoice
                            .WhenFirstLineFits
                        : docFirstLineChoice
                            .Otherwise,
                    isFlat,
                    renderState);

                return;
            }
            default:
            {
                throw new InvalidOperationException(
                    $"Unknown Doc node: {doc
                        .GetType()
                        .Name}");
            }
        }
    }

    private static void EmitNewlineAtColumnZero(
        RenderState renderState)
    {
        // Emit one newline and drop the cursor to column 0 WITHOUT writing indent —
        // shared by DocBlankLine and DocColumnZeroLine. After a blank line the next
        // DocLine re-applies the indent; after a column-zero line the directive or
        // disabled text that follows is written flush at column 0 (spec § 4.14).
        renderState
            .Output
            .Append(
                '\n');

        renderState
            .CurrentColumn
            = 0;
    }

    /// <summary>
    /// Writes a text. Many visitors splice in Roslyn-normalized text, whose own line breaks
    /// are <c>\r\n</c>, while the source text the pipeline formats has <c>\n</c> line
    /// endings by then (a CRLF file is turned to LF first; a mixed file is not formatted).
    /// So a <c>\r\n</c> inside a text is a layout line break: the next piece continues on a
    /// new line at the current indent, keeping the normalizer's relative indentation. A bare
    /// <c>\n</c> belongs to a token (a verbatim or raw string's own line) or to disabled
    /// text, and is written as it is; the final text passes leave it alone too. Until
    /// 2026-12-12 every <c>\r\n</c> break was written verbatim, so an initializer in a
    /// lambda argument (<c>x => new[] { x, }</c>) or a line comment inside a normalized
    /// node left the lines after it at column 0. Two breaks in a row leave a blank line,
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
            = text
                .IndexOf(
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
        for (
            var index
                = text
                    .IndexOf(
                        '\n');
            index >= 0;
            index
                = text
                    .IndexOf(
                        '\n',
                        index + 1))
        {
            renderState
                .VerbatimNewlines
                .Add(
                    renderState.Output.Length + index);
        }

        renderState
            .Output
            .Append(
                text);

        // A token's own line break (a verbatim string's) moves the cursor to that line.
        var lastNewline
            = text
                .LastIndexOf(
                    '\n');

        renderState
            .CurrentColumn
            = lastNewline < 0
                ? renderState.CurrentColumn + text.Length
                : text.Length - lastNewline - 1;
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
                    .Append(
                        ' ');

                renderState
                    .CurrentColumn++;
            }

            return;
        }

        renderState
            .Output
            .Append(
                '\n');

        var indentString
            = IndentStringFor(
                renderState.CurrentIndentLevel);

        renderState
            .Output
            .Append(
                indentString);

        renderState
            .CurrentColumn
            = indentString
                .Length;
    }

    private void EmitGroup(
        DocGroup docGroup,
        bool parentIsFlat,
        RenderState renderState)
    {
        var isFlat
            = !docGroup
                .ShouldBreak
                && (parentIsFlat || FitsFlat(docGroup.Inner, renderState));

        if (docGroup
                .Id is { } id)
        {
            renderState
                .GroupIsFlat[id]
                = isFlat;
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
    /// fit test does: until 2026-12-12 only the group itself was measured, so a group
    /// that fit with nothing after it stayed flat even when the <c>)</c>, <c>;</c> or
    /// <c> is X</c> written after it ran the line past the width.
    /// </summary>
    private bool FitsFlat(
        Doc doc,
        RenderState renderState)
    {
        var budget
            = _maxLineLength - renderState.CurrentColumn;

        if (!MeasureFlat(
            ref budget,
            doc,
            renderState.GroupIsFlat))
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
        Doc doc,
        IReadOnlyDictionary<DocGroupId, bool> groupIsFlat)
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
                // A blank line forces a break — never fits flat.
                return false;
            }
            case DocColumnZeroLine:
            {
                // A column-zero line forces a break — never fits flat.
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
                foreach (var item in docConcat
                        .Items)
                {
                    if (!MeasureFlat(
                        ref budget,
                        item,
                        groupIsFlat))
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
                    docIndent.Inner,
                    groupIsFlat);
            }
            case DocOutdent docOutdent:
            {
                return MeasureFlat(
                    ref budget,
                    docOutdent.Inner,
                    groupIsFlat);
            }
            case DocIfBreak docIfBreak:
            {
                return MeasureFlat(
                    ref budget,
                    BranchIsFlat(
                        docIfBreak: docIfBreak,
                        groupIsFlat: groupIsFlat,
                        isFlat: true)
                        ? docIfBreak
                            .WhenFlat
                        : docIfBreak
                            .WhenBroken,
                    groupIsFlat);
            }
            case DocFirstLineChoice docFirstLineChoice:
            {
                return MeasureFlat(
                    ref budget,
                    docFirstLineChoice.WhenFirstLineFits,
                    groupIsFlat);
            }
            case DocBreakBeforeTail docBreakBeforeTail:
            {
                if (!MeasureFlat(
                    ref budget,
                    docBreakBeforeTail.Head,
                    groupIsFlat))
                {
                    return false;
                }

                budget
                    -= 1;

                return MeasureFlat(
                    ref budget,
                    docBreakBeforeTail.Tail,
                    groupIsFlat);
            }
            case DocGroup docGroup:
            {
                return !docGroup
                    .ShouldBreak
                    && MeasureFlat(
                        ref budget,
                        docGroup.Inner,
                        groupIsFlat);
            }
            default:
            {
                throw new InvalidOperationException(
                    $"Unknown Doc node: {doc
                        .GetType()
                        .Name}");
            }
        }
    }

    /// <summary>
    /// A <see cref="DocBreakBeforeTail"/>: the head, a space and the tail on one line while it
    /// fits (in a flat line, always); else the tail on the next line when its first line fits
    /// there, the head walked with that line break after it, so its groups see the line end
    /// at the head, and the tail one level deeper still when the head broke; else one line,
    /// the head flat, then the fallback when there is one, else the tail. Each is tried read
    /// flat first, its choices taking their first options
    /// (a parameter's default kept on the name's line), then read as this breaking line
    /// renders it, a choice not yet judged taking its broken option (the default below):
    /// the type and name stay together while they fit, whatever the default does.
    /// </summary>
    private void WalkBreakBeforeTail(
        DocBreakBeforeTail docBreakBeforeTail,
        bool isFlat,
        RenderState renderState)
    {
        DocConcat oneLine
            = new(
                [
                    docBreakBeforeTail
                        .Head,
                    new DocText(
                        " "),
                    docBreakBeforeTail
                        .Tail,
                ]);

        if (isFlat
            || FitsFirstLine(oneLine, renderState))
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
                .Length;

        if (FitsFirstLineFrom(tailColumn, docBreakBeforeTail.Tail, renderState))
        {
            WalkTailBelowHead(
                docBreakBeforeTail,
                isFlat,
                renderState);

            return;
        }

        if (FitsFirstLine(oneLine, renderState, isFlat: false))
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
        // name): breaking gains nothing, so the line stays whole, its head flat, the fallback
        // in place of the tail when there is one.
        Walk(
            docBreakBeforeTail.Head,
            isFlat: true,
            renderState);

        Walk(
            new DocText(
                " "),
            isFlat,
            renderState);

        Walk(
            docBreakBeforeTail.Fallback ?? docBreakBeforeTail.Tail,
            isFlat,
            renderState);
    }

    /// <summary>
    /// True when the first line of <paramref name="doc"/>, read as a flat group reads it,
    /// and what follows it on that line fit in the width from the current column. A line
    /// break in the doc, a hard line or the soft line of a group forced to break, ends the
    /// measure as it ends the line; a group not forced is read flat, as in
    /// <see cref="FitsFlat"/>. How a <see cref="DocFirstLineChoice"/> is judged. With
    /// <paramref name="isFlat"/> false, the doc is read as a breaking line reads it: a
    /// <see cref="DocFirstLineChoice"/> still to be judged as its broken option.
    /// </summary>
    private bool FitsFirstLine(
        Doc doc,
        RenderState renderState,
        bool isFlat = true)
    {
        var budget
            = _maxLineLength - renderState.CurrentColumn;

        var pendingSpaces
            = 0;

        return MeasureRest(
            ref budget,
            doc,
            renderState.GroupIsFlat,
            isFlat: isFlat,
            ref pendingSpaces) switch
        {
            RestMeasure.LineEnds => true,
            RestMeasure.Overflows => false,
            _ => RestFits(
                ref budget,
                ref pendingSpaces,
                renderState),
        };
    }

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
        renderState
            .Rest
            .Add(
                new RestFrame(
                    isFlat: false,
                    items: [
                        new DocLine(
                            LineMode.Hard),
                    ]));

        Walk(
            docBreakBeforeTail.Head,
            isFlat,
            renderState);

        renderState
            .Rest
            .RemoveAt(
                renderState.Rest.Count - 1);

        Walk(
            new DocConcat(
                [
                    new DocText(
                        " "),
                    docBreakBeforeTail
                        .Tail,
                ]),
            isFlat,
            renderState);
    }

    /// <summary>
    /// <see cref="FitsFirstLine"/> measured from <paramref name="column"/>, the column a line
    /// starting at that indent would put <paramref name="doc"/> at, rather than the current
    /// one. With <paramref name="isFlat"/> false, the doc is read as a breaking line reads
    /// it: a <see cref="DocFirstLineChoice"/> still to be judged as its broken option.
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
            renderState.GroupIsFlat,
            isFlat: isFlat,
            ref pendingSpaces) switch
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
            = renderState
                .Rest;

        for (
            var frame
                = rest.Count - 1;
            frame >= 0;
            frame--)
        {
            var restFrame
                = rest[frame];

            for (
                var index
                    = restFrame
                        .Next;
                index < restFrame.Items.Count;
                index++)
            {
                switch (MeasureRest(ref budget, restFrame.Items[index], renderState.GroupIsFlat, restFrame.IsFlat, ref pendingSpaces))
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
        IReadOnlyDictionary<DocGroupId, bool> groupIsFlat,
        bool isFlat,
        ref int pendingSpaces)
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
                    = docText
                        .Value;

                if (text.StartsWith("//", StringComparison.Ordinal))
                {
                    return RestMeasure.LineEnds;
                }

                var newline
                    = text
                        .IndexOf(
                            '\n');

                var lineLength
                    = newline < 0
                        ? text
                            .Length
                        : newline > 0
                            && text[newline - 1] == '\r'
                            ? newline - 1
                            : newline;

                var lineText
                    = text
                        .AsSpan(
                            0,
                            lineLength);

                if (lineText.TrimStart(' ').IsEmpty)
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
                foreach (var item in docConcat
                        .Items)
                {
                    var measure
                        = MeasureRest(
                            ref budget,
                            item,
                            groupIsFlat,
                            isFlat,
                            ref pendingSpaces);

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
                    groupIsFlat,
                    isFlat,
                    ref pendingSpaces);
            }
            case DocOutdent docOutdent:
            {
                return MeasureRest(
                    ref budget,
                    docOutdent.Inner,
                    groupIsFlat,
                    isFlat,
                    ref pendingSpaces);
            }
            case DocIfBreak docIfBreak:
            {
                return MeasureRest(
                    ref budget,
                    BranchIsFlat(
                        docIfBreak,
                        groupIsFlat,
                        isFlat)
                        ? docIfBreak
                            .WhenFlat
                        : docIfBreak
                            .WhenBroken,
                    groupIsFlat,
                    isFlat,
                    ref pendingSpaces);
            }
            case DocBreakBeforeTail docBreakBeforeTail:
            {
                // In a line that breaks, read as its broken form, the line ending after the
                // head, as a group in the rest is read in a breaking mode.
                var headMeasure
                    = MeasureRest(
                        ref budget,
                        docBreakBeforeTail.Head,
                        groupIsFlat,
                        isFlat,
                        ref pendingSpaces);

                if (headMeasure != RestMeasure.Continues)
                {
                    return headMeasure;
                }

                if (!isFlat
                    && !docBreakBeforeTail
                        .TailStays)
                {
                    return RestMeasure.LineEnds;
                }

                pendingSpaces
                    += 1;

                return MeasureRest(
                    ref budget,
                    docBreakBeforeTail.Tail,
                    groupIsFlat,
                    isFlat,
                    ref pendingSpaces);
            }
            case DocFirstLineChoice docFirstLineChoice:
            {
                // In a line that breaks, the option still to be judged is read as its
                // broken one, as Prettier reads a conditional group's last state: the
                // choice itself checks that its first option fits when it is reached.
                return MeasureRest(
                    ref budget,
                    isFlat
                        ? docFirstLineChoice
                            .WhenFirstLineFits
                        : docFirstLineChoice
                            .Otherwise,
                    groupIsFlat,
                    isFlat,
                    ref pendingSpaces);
            }
            case DocGroup docGroup:
            {
                return MeasureRest(
                    ref budget,
                    docGroup.Inner,
                    groupIsFlat,
                    isFlat && !docGroup.ShouldBreak,
                    ref pendingSpaces);
            }
            default:
            {
                throw new InvalidOperationException(
                    $"Unknown Doc node: {doc
                        .GetType()
                        .Name}");
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="docIfBreak"/> takes its flat branch: by its named group's
    /// choice when it has one (flat while that group is not yet rendered, as Prettier's
    /// fit test reads one), else by the mode it is walked or measured in.
    /// </summary>
    private static bool BranchIsFlat(
        DocIfBreak docIfBreak,
        IReadOnlyDictionary<DocGroupId, bool> groupIsFlat,
        bool isFlat)
        => docIfBreak
            .GroupId is { } id
            ? !groupIsFlat.TryGetValue(id, out var groupFlat) || groupFlat
            : isFlat;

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
        // The head first, its groups seeing the line end after it: the break before the
        // tail is what follows it.
        var headStart
            = renderState
                .Output
                .Length;

        renderState
            .Rest
            .Add(
                new RestFrame(
                    isFlat: false,
                    items: [
                        new DocLine(
                            LineMode.Hard),
                    ]));

        Walk(
            docBreakBeforeTail.Head,
            isFlat,
            renderState);

        renderState
            .Rest
            .RemoveAt(
                renderState.Rest.Count - 1);

        // A head that broke (a type chopped inside its <...>) has its items one level
        // in: the tail goes one level deeper still, so it does not read as one more item.
        var levels
            = docBreakBeforeTail
                .Levels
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
                        new DocLine(
                            LineMode.Hard),
                        docBreakBeforeTail
                            .Tail,
                    ])),
            isFlat,
            renderState);
    }

    /// <summary>True when the output from <paramref name="start"/> on holds a line break.</summary>
    private static bool HasLineBreakFrom(
        RenderState renderState,
        int start)
    {
        for (
            var index = start;
            index < renderState.Output.Length;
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
    /// The text passes work line by line and know nothing of literals. Inside a verbatim, raw
    /// or multi-line interpolated string they stripped trailing spaces, collapsed blank lines,
    /// and took a line starting with <c>#</c> (a markdown heading in a raw string) for a
    /// directive and dropped the blank lines around it. Each changed the string, and the
    /// round-trip check refused the file (2026-12-12). Disabled text met the same passes,
    /// silently. A text's own newlines (a literal's, disabled text's) are masked while the
    /// passes run, so its content is one unbroken run of text to them. Everything else is
    /// processed exactly as before. A source that already holds the mask character keeps
    /// the old path; the round-trip check still guards it.
    /// </summary>
    private static string PostProcess(
        string source,
        List<int> verbatimNewlines)
    {
        if (verbatimNewlines.Count == 0
            || source
                .Contains(
                    VerbatimNewlineMask))
        {
            return PostProcess(
                source);
        }

        var characters
            = source
                .ToCharArray();

        foreach (var position in verbatimNewlines)
        {
            characters[position]
                = VerbatimNewlineMask;
        }

        return PostProcess(
            new string(
                characters))
            .Replace(
                VerbatimNewlineMask,
                '\n');
    }

    private static string PostProcess(
        string source)
        => CollapseBlanksAroundDirectives(
            CollapseExcessBlankLines(
                StripTrailingSpacesPerLine(
                    source)));

    private static string CollapseBlanksAroundDirectives(
        string source)
    {
        // A directive renders at column 0 via DocColumnZeroLine, whose leading newline
        // stacks on the previous line's own break; once trailing whitespace is stripped
        // that is a stray blank line the input never had, which the structural round-trip
        // check rejects. This is a FINAL-PASS fixup, not interim: the stray blank emerges
        // from how a column-zero line renders next to a preceding break, which the Doc IR
        // cannot see before rendering. Collapse `\n\n#` → `\n#` and `#...\n\n` → `#...\n`.
        //
        // Implementation: two-pass Span scan over the source. Pass 1 records each line's
        // (start, length, isDirective); pass 2 emits with the suppression rule. Replaces
        // the prior Split('\n')/Join pair, which allocated one `string` per source line
        // (700–1400 per typical file, ~200–400 KB of GC pressure per file).
        //
        // A file that starts with a directive (`#nullable enable`, `#pragma …`, `#if …`)
        // has no previous line: the column-zero line's newline is the whole first line,
        // so the output started with an empty line. Line 0 counts as a stray blank when
        // a directive follows it.
        if (!source
                .Contains(
                    "\n\n")
            && !source
                .StartsWith(
                    '\n'))
        {
            return source;
        }

        var span
            = source
                .AsSpan();

        List<(int Start, int Length, bool IsDirective)> lines
            = new();

        var lineStart
            = 0;

        for (
            var i = 0;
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

            lines
                .Add(
                    (
                        lineStart,
                        lineLength,
                        StartsDirective(
                            span
                                .Slice(
                                    lineStart,
                                    lineLength))));

            lineStart
                = i + 1;
        }

        System.Text.StringBuilder stringBuilder
            = new(
                source.Length);

        for (
            var k = 0;
            k < lines.Count;
            k++)
        {
            if (LineSuppressedAsBlankAroundDirective(k, lines))
            {
                continue;
            }

            var line
                = lines[k];

            stringBuilder
                .Append(
                    span
                        .Slice(
                            line.Start,
                            line.Length));

            if (k < lines.Count - 1)
            {
                stringBuilder
                    .Append(
                        '\n');
            }
        }

        return stringBuilder
            .ToString();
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

        if (lineIndex == lines.Count - 1)
        {
            return false;
        }

        if (lineIndex == 0)
        {
            return lines[1]
                .IsDirective;
        }

        return lines[lineIndex - 1]
            .IsDirective
            || lines[lineIndex + 1]
                .IsDirective;
    }

    private static string CollapseExcessBlankLines(
        string source)
    {
        // Spec § 4.8: at most one consecutive blank line in the FINAL output — collapse any
        // run of 3+ '\n' to 2. This is a permanent final-text invariant, NOT interim: the
        // IR-level BlankLineNormalizer collapses adjacent DocBlankLines, but it cannot see
        // blanks that only emerge at render time — a DocBlankLine abutting a hard line across
        // a group/structure boundary whose break decision the IR does not know — so the last
        // word on "max one blank" is enforced here, on the rendered text.
        if (!source
            .Contains(
                "\n\n\n"))
        {
            return source;
        }

        System.Text.StringBuilder stringBuilder
            = new(
                source.Length);

        var consecutiveNewlines
            = 0;

        foreach (var character in source)
        {
            if (character == '\n')
            {
                consecutiveNewlines++;

                if (consecutiveNewlines <= 2)
                {
                    stringBuilder
                        .Append(
                            character);
                }

                continue;
            }

            consecutiveNewlines
                = 0;

            stringBuilder
                .Append(
                    character);
        }

        return stringBuilder
            .ToString();
    }

    private static string StripTrailingSpacesPerLine(
        string source)
    {
        // Spec § 4.6 (Plan 2 / Task 21): every emitted line has no trailing spaces.
        // The renderer's hard-line emit path indents the NEXT line, which can leave
        // dangling spaces on a blank line; this pass trims them in a single sweep.
        //
        // Implementation: single forward Span scan. Each newline-terminated (or
        // end-of-source-terminated) segment is appended up to its last non-space
        // character. Replaces the prior Split('\n')+TrimEnd+Join, which allocated one
        // `string` per source line — the dominant allocation of PostProcess for any
        // indented file.
        if (source.IndexOf(' ') < 0)
        {
            return source;
        }

        var span
            = source
                .AsSpan();

        System.Text.StringBuilder stringBuilder
            = new(
                source.Length);

        var lineStart
            = 0;

        for (
            var i = 0;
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
                && span[lineEnd - 1] == ' ')
            {
                lineEnd--;
            }

            stringBuilder
                .Append(
                    span[lineStart..lineEnd]);

            if (i < span.Length)
            {
                stringBuilder
                    .Append(
                        '\n');
            }

            lineStart
                = i + 1;
        }

        return stringBuilder
            .ToString();
    }

    private string[] BuildInitialIndentCache()
    {
        var indentCache
            = new string[InitialIndentCacheCount];

        for (
            var i = 0;
            i < InitialIndentCacheCount;
            i++)
        {
            indentCache[i]
                = BuildIndentString(
                    i);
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
