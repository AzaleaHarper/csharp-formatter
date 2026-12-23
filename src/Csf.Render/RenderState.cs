using System.Text;

namespace Csf.Render;

/// <summary>Mutable walking state used by <see cref="DocRenderer"/> while rendering.</summary>
internal sealed class RenderState
{
    private static readonly Dictionary<Csf.Domain.DocGroupId, bool>
        NoGroupsBroken
            = new();

    // Made by the first named group walked: most docs name none.
    private Dictionary<Csf.Domain.DocGroupId, bool>? _groupsBroken;

    /// <summary>
    /// How many atom joins (<see cref="Csf.Domain.DocGroup.IsAtomJoin"/>) the walk has broken:
    /// a trial whose form breaks one more does not fit (spec § 2).
    /// </summary>
    public int AtomJoinsBroken { get; set; }

    /// <summary>
    /// Inside a <see cref="Csf.Domain.DocFirstFit"/>'s trial: the <see cref="Output"/>
    /// positions where a <c>//</c> comment starts, in order, so the trial measures each line's
    /// code only. Recorded only while <see cref="TrialDepth"/> is above 0.
    /// </summary>
    public List<int> CommentStarts { get; }
        = new();

    /// <summary>
    /// The spaces a line break writes after the indent of
    /// <see cref="CurrentIndentLevel"/>: inside a <see cref="Csf.Domain.DocAlign"/>, the
    /// distance from that indent to the column the aligned doc starts at; 0 elsewhere.
    /// </summary>
    public int CurrentAlignSpaces { get; set; }

    public int CurrentColumn { get; set; }

    public int CurrentIndentLevel { get; set; }

    /// <summary>
    /// Whether each named <see cref="Csf.Domain.DocGroup"/> walked so far broke, for a
    /// <see cref="Csf.Domain.DocIfBreak"/> that follows it. A group's entry goes before its
    /// fit test (<see cref="ForgetChoiceOf"/>), so a trial walked and rolled back leaves no
    /// stale choice behind.
    /// </summary>
    public IReadOnlyDictionary<Csf.Domain.DocGroupId, bool> GroupsBroken
        => _groupsBroken ?? NoGroupsBroken;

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
    /// trial takes the preferred form untried, so a deep nest of lists that do not fit costs
    /// no more than a bounded number of walks.
    /// </summary>
    public int TrialDepth { get; set; }

    /// <summary>
    /// The <see cref="Output"/> positions of the newlines inside a text of its own: a
    /// verbatim, raw or multi-line interpolated string's content, or disabled text, which no
    /// text pass may touch.
    /// </summary>
    public List<int> VerbatimNewlines { get; }
        = new();

    public void ForgetChoiceOf(
        Csf.Domain.DocGroupId group)
        => _groupsBroken?.Remove(group);

    public void RecordChoiceOf(
        bool broke,
        Csf.Domain.DocGroupId group)
        => (_groupsBroken ??= new())[group] = broke;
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

/// <summary>
/// Where a <see cref="RenderState"/> stood before a <see cref="Csf.Domain.DocFirstFit"/>
/// trial: what a walk appends to (the output and the positions recorded in it) and the
/// column. Indent level and alignment need no mark: a walk restores both when it returns.
/// </summary>
internal readonly record struct RenderMark(
    int Column,
    int CommentCount,
    int OutputLength,
    int VerbatimNewlineCount)
{
    public static RenderMark Of(
        RenderState renderState)
        => new(
            Column: renderState.CurrentColumn,
            CommentCount: renderState
                .CommentStarts
                .Count,
            OutputLength: renderState
                .Output
                .Length,
            VerbatimNewlineCount: renderState
                .VerbatimNewlines
                .Count);

    /// <summary>Takes back everything written since the mark.</summary>
    public void RollBack(
        RenderState renderState)
    {
        renderState
            .Output
            .Length
            = OutputLength;

        renderState
            .CommentStarts
            .RemoveRange(
                CommentCount,
                renderState
                    .CommentStarts
                    .Count
                    - CommentCount);

        renderState
            .VerbatimNewlines
            .RemoveRange(
                VerbatimNewlineCount,
                renderState
                    .VerbatimNewlines
                    .Count
                    - VerbatimNewlineCount);

        renderState.CurrentColumn
            = Column;
    }
}

/// <summary>
/// What a walk wrote since a <see cref="RenderMark"/>, taken out of the state so another form
/// can be tried in its place and put back when that form does no better.
/// </summary>
internal sealed record RenderedSince(
    int Column,
    List<int> CommentStarts,
    string Text,
    List<int> VerbatimNewlines)
{
    /// <summary>Writes it back where it was taken from.</summary>
    public void PutBack(
        RenderState renderState)
    {
        renderState
            .Output
            .Append(Text);

        renderState
            .CommentStarts
            .AddRange(CommentStarts);

        renderState
            .VerbatimNewlines
            .AddRange(VerbatimNewlines);

        renderState.CurrentColumn
            = Column;
    }

    public static RenderedSince Take(
        RenderState renderState,
        RenderMark start)
    {
        RenderedSince rendered
            = new(
                Column: renderState.CurrentColumn,
                CommentStarts: renderState.CommentStarts[start.CommentCount..],
                Text: renderState
                    .Output
                    .ToString(
                        start.OutputLength,
                        renderState
                            .Output
                            .Length
                            - start.OutputLength),
                VerbatimNewlines: renderState
                    .VerbatimNewlines[start.VerbatimNewlineCount..]);

        start.RollBack(renderState);

        return rendered;
    }
}
