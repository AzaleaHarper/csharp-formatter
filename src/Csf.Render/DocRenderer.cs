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

    public DocRenderer(int indentWidth = SpecConstants.IndentWidthCSharp,
                       int maxLineLength = SpecConstants.MaxLineLength)
    {
        _indentWidth = indentWidth;
        _maxLineLength = maxLineLength;
    }

    public string Render(Doc doc)
    {
        var renderState = new RenderState();
        Walk(doc, renderState, isFlat: false);
        return StripTrailingSpacesPerLine(renderState.Output.ToString());
    }

    private static string StripTrailingSpacesPerLine(string source)
    {
        // Spec § 4.6 (Plan 2 / Task 21): every emitted line has no trailing spaces.
        // The renderer's hard-line emit path indents the NEXT line, which can leave
        // dangling spaces on a blank line; this pass trims them in a single sweep.
        if (source.IndexOf(' ') < 0)
        {
            return source;
        }
        var lines = source.Split('\n');
        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            lines[lineIndex] = lines[lineIndex].TrimEnd(' ');
        }

        return string.Join('\n', lines);
    }

    private void Walk(Doc doc, RenderState renderState, bool isFlat)
    {
        switch (doc)
        {
            case DocEmpty:
                return;

            case DocText docText:
                renderState.Output.Append(docText.Value);
                renderState.CurrentColumn += docText.Value.Length;
                return;

            case DocLine docLine:
                EmitLine(docLine.Mode, renderState, isFlat);
                return;

            case DocConcat docConcat:
                foreach (var item in docConcat.Items)
                {
                    Walk(item, renderState, isFlat);
                }
                return;

            case DocIndent docIndent:
                renderState.CurrentIndentLevel += docIndent.Levels;
                Walk(docIndent.Inner, renderState, isFlat);
                renderState.CurrentIndentLevel -= docIndent.Levels;
                return;

            case DocOutdent docOutdent:
                renderState.CurrentIndentLevel -= docOutdent.Levels;
                Walk(docOutdent.Inner, renderState, isFlat);
                renderState.CurrentIndentLevel += docOutdent.Levels;
                return;

            case DocIfBreak docIfBreak:
                Walk(isFlat ? docIfBreak.WhenFlat : docIfBreak.WhenBroken, renderState, isFlat);
                return;

            case DocGroup docGroup:
                EmitGroup(docGroup, renderState, isFlat);
                return;

            default:
                throw new InvalidOperationException($"Unknown Doc node: {doc.GetType().Name}");
        }
    }

    private void EmitLine(LineMode lineMode, RenderState renderState, bool isFlat)
    {
        if (isFlat && lineMode != LineMode.Hard)
        {
            if (lineMode == LineMode.Soft)
            {
                renderState.Output.Append(' ');
                renderState.CurrentColumn++;
            }
            return;
        }

        renderState.Output.Append('\n');
        var indentString = RenderState.IndentString(renderState.CurrentIndentLevel, _indentWidth);
        renderState.Output.Append(indentString);
        renderState.CurrentColumn = indentString.Length;
    }

    private void EmitGroup(DocGroup docGroup, RenderState renderState, bool parentIsFlat)
    {
        if (docGroup.ShouldBreak)
        {
            Walk(docGroup.Inner, renderState, isFlat: false);
            return;
        }

        if (parentIsFlat || FitsFlat(docGroup.Inner, renderState.CurrentColumn))
        {
            Walk(docGroup.Inner, renderState, isFlat: true);
        }
        else
        {
            Walk(docGroup.Inner, renderState, isFlat: false);
        }
    }

    private bool FitsFlat(Doc doc, int startColumn)
    {
        var budget = _maxLineLength - startColumn;
        return MeasureFlat(doc, ref budget);
    }

    private static bool MeasureFlat(Doc doc, ref int budget)
    {
        if (budget < 0)
        {
            return false;
        }

        switch (doc)
        {
            case DocEmpty:
                return true;

            case DocText docText:
                budget -= docText.Value.Length;
                return budget >= 0;

            case DocLine docLine:
                if (docLine.Mode == LineMode.Hard)
                {
                    return false;
                }
                if (docLine.Mode == LineMode.Soft)
                {
                    budget -= 1;
                }
                return budget >= 0;

            case DocConcat docConcat:
                foreach (var item in docConcat.Items)
                {
                    if (!MeasureFlat(item, ref budget))
                    {
                        return false;
                    }
                }
                return true;

            case DocIndent docIndent:
                return MeasureFlat(docIndent.Inner, ref budget);

            case DocOutdent docOutdent:
                return MeasureFlat(docOutdent.Inner, ref budget);

            case DocIfBreak docIfBreak:
                return MeasureFlat(docIfBreak.WhenFlat, ref budget);

            case DocGroup docGroup:
                return !docGroup.ShouldBreak && MeasureFlat(docGroup.Inner, ref budget);

            default:
                throw new InvalidOperationException($"Unknown Doc node: {doc.GetType().Name}");
        }
    }
}
