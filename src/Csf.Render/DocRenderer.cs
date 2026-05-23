using Csf.Domain;

namespace Csf.Render;

/// <summary>
/// Wadler/Hughes pretty-printer. Renders a <see cref="Doc"/> to text using a width budget.
/// Algorithm: try each <see cref="DocGroup"/> flat first; fall back to broken if it overflows.
/// </summary>
public sealed class DocRenderer
{
    private readonly int _indentWidth;

    private readonly int _maxLineLength;

    public DocRenderer(
        int indentWidth = SpecConstants.IndentWidthCSharp,
        int maxLineLength = SpecConstants.MaxLineLength)
    {
        _indentWidth
            = indentWidth;

        _maxLineLength
            = maxLineLength;
    }

    public string Render(
        Doc doc)
    {
        var renderState
            = new RenderState();

        Walk(
            doc,
            renderState,
            isFlat: false);

        return PostProcess(
            renderState
                .Output
                .ToString());
    }

    private void Walk(
        Doc doc,
        RenderState renderState,
        bool isFlat)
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
                renderState
                    .Output
                    .Append(
                        docText
                            .Value);

                renderState
                    .CurrentColumn
                    += docText
                        .Value
                        .Length;

                return;
            }
            case DocLine docLine:
            {
                EmitLine(
                    isFlat,
                    docLine
                        .Mode,
                    renderState);

                return;
            }
            case DocConcat docConcat:
            {
                foreach (var item in docConcat.Items)
                {
                    Walk(
                        item,
                        renderState,
                        isFlat);
                }

                return;
            }
            case DocIndent docIndent:
            {
                renderState
                    .CurrentIndentLevel
                    += docIndent
                        .Levels;

                Walk(
                    docIndent
                        .Inner,
                    renderState,
                    isFlat);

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
                    docOutdent
                        .Inner,
                    renderState,
                    isFlat);

                renderState
                    .CurrentIndentLevel
                    += docOutdent
                        .Levels;

                return;
            }
            case DocIfBreak docIfBreak:
            {
                Walk(
                    isFlat
                        ? docIfBreak
                            .WhenFlat
                        : docIfBreak
                            .WhenBroken,
                    renderState,
                    isFlat);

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
            = RenderState.IndentString(
                _indentWidth,
                renderState
                    .CurrentIndentLevel);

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
        if (docGroup.ShouldBreak)
        {
            Walk(
                docGroup
                    .Inner,
                renderState,
                isFlat: false);

            return;
        }

        if (parentIsFlat
            || FitsFlat(docGroup.Inner, renderState.CurrentColumn))
        {
            Walk(
                docGroup
                    .Inner,
                renderState,
                isFlat: true);
        }
        else
        {
            Walk(
                docGroup
                    .Inner,
                renderState,
                isFlat: false);
        }
    }

    private bool FitsFlat(
        Doc doc,
        int startColumn)
    {
        var budget
            = _maxLineLength - startColumn;

        return MeasureFlat(
            doc,
            ref budget);
    }

    private static bool MeasureFlat(
        Doc doc,
        ref int budget)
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
                foreach (var item in docConcat.Items)
                {
                    if (!MeasureFlat(
                        item,
                        ref budget))
                    {
                        return false;
                    }
                }

                return true;
            }
            case DocIndent docIndent:
            {
                return MeasureFlat(
                    docIndent
                        .Inner,
                    ref budget);
            }
            case DocOutdent docOutdent:
            {
                return MeasureFlat(
                    docOutdent
                        .Inner,
                    ref budget);
            }
            case DocIfBreak docIfBreak:
            {
                return MeasureFlat(
                    docIfBreak
                        .WhenFlat,
                    ref budget);
            }
            case DocGroup docGroup:
            {
                return !docGroup.ShouldBreak && MeasureFlat(docGroup.Inner, ref budget);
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

    private static string PostProcess(
        string source)
        => CollapseBlanksAroundDirectives(CollapseExcessBlankLines(StripTrailingSpacesPerLine(source)));

    private static string CollapseBlanksAroundDirectives(
        string source)
    {
        // The directive-emit path in CommentVisitor produces an extra `\n` on each side
        // of a directive (because the leading DocLine at clamped-zero indent stacks on
        // the previous DocLine at the current indent — once trailing whitespace is
        // stripped that's a stray blank line). The structural round-trip check rejects
        // any blank line that wasn't in the input, so collapse `\n\n#` → `\n#` and
        // `#...\n\n` → `#...\n` directly. Task 23's full normalizer subsumes this.
        if (!source
            .Contains(
                "\n\n"))
        {
            return source;
        }

        var lines
            = source
                .Split(
                    '\n');

        var output
            = new List<string>(
                lines
                    .Length);

        for (
            var lineIndex = 0;
            lineIndex < lines.Length;
            lineIndex++)
        {
            var line
                = lines[lineIndex];

            if (line.Length == 0
                && lineIndex > 0
                && lineIndex < lines.Length - 1)
            {
                var previousLine
                    = lines[lineIndex - 1];

                var nextLine
                    = lines[lineIndex + 1];

                if (StartsDirective(previousLine)
                    || StartsDirective(nextLine))
                {
                    continue;
                }
            }

            output
                .Add(
                    line);
        }

        return string.Join(
            '\n',
            output);
    }

    private static bool StartsDirective(
        string line)
        => line
            .TrimStart()
            .StartsWith(
                '#');

    private static string CollapseExcessBlankLines(
        string source)
    {
        // Spec § 4.8 (Plan 2 / Task 22): max 1 consecutive blank line anywhere — so any
        // run of 3+ consecutive '\n' collapses to 2. The full blank-line normalizer
        // (Task 23) tunes this per the spec's other blank-line rules.
        if (!source
            .Contains(
                "\n\n\n"))
        {
            return source;
        }

        var stringBuilder
            = new System.Text.StringBuilder(
                source
                    .Length);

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
        if (source.IndexOf(' ') < 0)
        {
            return source;
        }

        var lines
            = source
                .Split(
                    '\n');

        for (
            var lineIndex = 0;
            lineIndex < lines.Length;
            lineIndex++)
        {
            lines[lineIndex]
                = lines[lineIndex]
                    .TrimEnd(
                        ' ');
        }

        return string.Join(
            '\n',
            lines);
    }
}
