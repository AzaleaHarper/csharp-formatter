using System.Text;

namespace Csf.Render;

/// <summary>Mutable walking state used by <see cref="DocRenderer"/> while rendering.</summary>
internal sealed class RenderState
{
    /// <summary>
    /// Inside a <see cref="Csf.Domain.DocFirstFit"/>'s trial: the <see cref="Output"/>
    /// positions where a <c>//</c> comment starts, so the trial measures each line's code only.
    /// Null outside a trial.
    /// </summary>
    public List<int>? CommentStarts { get; init; }

    /// <summary>
    /// The spaces a line break writes after the indent of
    /// <see cref="CurrentIndentLevel"/>: inside a <see cref="Csf.Domain.DocAlign"/>, the
    /// distance from that indent to the column the aligned doc starts at; 0 elsewhere.
    /// </summary>
    public int CurrentAlignSpaces { get; set; }

    public int CurrentColumn { get; set; }

    public int CurrentIndentLevel { get; set; }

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
    /// How many <see cref="Csf.Domain.DocFirstFit"/> trials this walk is inside: past a bound a
    /// trial takes the preferred form untried, so nested lists cost no more than a few walks.
    /// </summary>
    public int TrialDepth { get; init; }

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
