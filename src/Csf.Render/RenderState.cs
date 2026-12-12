using System.Text;

namespace Csf.Render;

/// <summary>
/// Mutable walking state used by <see cref="DocRenderer"/> while rendering. Indent
/// strings — historically a static helper here — are now owned by the renderer
/// instance via <see cref="DocRenderer.IndentStringFor"/>, where they can be cached
/// against the resolved <c>(IndentStyle, indentWidth)</c> of the file being rendered.
/// </summary>
internal sealed class RenderState
{
    public int CurrentColumn { get; set; }

    public int CurrentIndentLevel { get; set; }

    /// <summary>
    /// The choice of each named <see cref="Csf.Domain.DocGroup"/> rendered so far: true
    /// when it rendered flat. A <see cref="Csf.Domain.DocIfBreak"/> with a
    /// <see cref="Csf.Domain.DocIfBreak.GroupId"/> follows it.
    /// </summary>
    public Dictionary<Csf.Domain.DocGroupId, bool> GroupIsFlat { get; }
        = new();

    public StringBuilder Output { get; }
        = new();

    /// <summary>
    /// What is left of each <see cref="Csf.Domain.DocConcat"/> being walked, innermost
    /// last: its items from <see cref="RestFrame.Next"/> on, in that concat's mode. A
    /// group's fit test measures this after the group, up to the next line break, so text
    /// written straight after the group (<c>)</c>, <c>;</c>, <c> is X</c>) counts against
    /// the width as well as the group's own.
    /// </summary>
    public List<RestFrame> Rest { get; }
        = new();

    /// <summary>
    /// The <see cref="Output"/> positions of the newlines inside a text of its own: a
    /// verbatim, raw or multi-line interpolated string's content, or disabled text, which no
    /// text pass may touch.
    /// </summary>
    public List<int> VerbatimNewlines { get; }
        = new();
}

/// <summary>
/// One <see cref="RenderState.Rest"/> entry: a concat's items and the index of the first
/// item not yet walked.
/// </summary>
internal struct RestFrame
{
    public RestFrame(
        bool isFlat,
        IReadOnlyList<Csf.Domain.Doc> items)
    {
        Items
            = items;

        IsFlat
            = isFlat;
    }

    public bool IsFlat { get; }

    public IReadOnlyList<Csf.Domain.Doc> Items { get; }

    public int Next { get; set; }
}
