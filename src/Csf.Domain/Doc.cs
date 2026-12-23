namespace Csf.Domain;

/// <summary>
/// The Doc Intermediate Representation for layout. Walked by <c>DocRenderer</c> with a
/// width budget; <see cref="DocGroup"/> nodes break or stay flat to fit.
/// </summary>
/// <remarks>
/// The hierarchy is sealed-by-private-constructor: external assemblies cannot subclass
/// <see cref="Doc"/>. A new node kind needs a case in every switch over <see cref="Doc"/>:
/// the walks in <c>DocRenderer</c> and the Layout passes over the IR
/// (<c>BlankLineNormalizer</c>, <c>DocShape</c>, <c>InterpolatedStringVisitor</c>).
/// </remarks>
public abstract record Doc
{
    protected private Doc() { }
}

/// <summary>
/// Literal text. A line break belongs in a <see cref="DocLine"/>; a text that holds one
/// anyway (disabled text, a verbatim string) is written as it is.
/// </summary>
public sealed record DocText(
    string Value)
    : Doc
{
    /// <summary>The single space between two things on a line: one instance for all.</summary>
    public static readonly DocText Space
        = new(" ");
}

/// <summary>A potential line break whose behavior depends on its enclosing group.</summary>
public sealed record DocLine(
    LineMode Mode)
    : Doc
{
    /// <summary>A line break in every form: one instance for all.</summary>
    public static readonly DocLine Hard
        = new(LineMode.Hard);
}

/// <summary>
/// A unit of layout that either fits flat or breaks. The renderer tries flat first.
/// Setting <paramref name="ShouldBreak"/> to <c>true</c> forces the broken form. With
/// <paramref name="Id"/>, a <see cref="DocIfBreak"/> after the group can follow its choice.
/// <paramref name="IsAtomJoin"/> marks the 80-column escape of an atom kept on the line of
/// what comes before it: a <see cref="DocFirstFit"/> form that fits only by breaking one does
/// not fit, so a list hugged to <c>(</c> moves in before an atom inside it breaks.
/// </summary>
public sealed record DocGroup(
    Doc Inner,
    bool ShouldBreak = false,
    DocGroupId? Id = null,
    bool IsAtomJoin = false)
    : Doc;

/// <summary>
/// Names a <see cref="DocGroup"/> for a <see cref="DocIfBreak"/> that follows it on its line
/// (Prettier's group id): what comes after a group can take one form when the group breaks
/// and another when it stays flat without being inside the group, where its fit test would
/// read it flat. A switch arm's result follows <c>=&gt;</c> beside a <c>when</c> clause kept on
/// the pattern's line, and starts a line of its own one level in below a clause that took
/// one, while the clause's fit test still measures the result's first line.
/// </summary>
public sealed class DocGroupId;

/// <summary>
/// <paramref name="Head"/>, a space, then <paramref name="Tail"/> on one line while that line
/// fits; otherwise the tail on the next line, <paramref name="Levels"/> deeper, when its first
/// line (and what follows it on that line) fits there, the head's groups then judged with the
/// line ending after the head; otherwise one line still, the head read flat, since the break
/// would leave the tail's line too long and gain nothing. Both are tried read flat first, then
/// read as the breaking line renders them: the type and name stay together while they fit.
/// The choice is made before the head renders, so the break comes first and a group in the
/// head breaks only if the head alone does not fit: a declaration's type kept whole above
/// its name, broken inside its
/// <c>&lt;...&gt;</c> only when it is too long by itself
/// (<c>private readonly Mapping&lt;CustomerState&gt;</c> above <c>    _customerStateMapping;</c>).
/// A head that broke puts the tail one level deeper still, below the head's own items.
/// With <paramref name="TailStays"/>, the tail never moves: one line while it fits;
/// otherwise the head with its groups judged as the line ending after it, then a space and
/// the tail on the head's last line, past the width if need be. A parameter's name stays
/// beside its type that way (names never wrap in parameter lists),
/// the type broken inside its <c>&lt;...&gt;</c> only when it is too long by itself.
/// </summary>
public sealed record DocBreakBeforeTail(
    Doc Head,
    Doc Tail,
    int Levels = 1,
    bool TailStays = false)
    : Doc;

/// <summary>Increases indent by <paramref name="Levels"/> while rendering <paramref name="Inner"/>.</summary>
public sealed record DocIndent(
    int Levels,
    Doc Inner)
    : Doc;

/// <summary>
/// Renders <paramref name="Inner"/> with its line breaks starting at the column where
/// <paramref name="Inner"/> starts, its own indents counted from there: the items of a
/// lambda's parameter list or a tuple, the first beside the <c>(</c>, line up one column
/// inside it (spec § 2).
/// </summary>
public sealed record DocAlign(
    Doc Inner)
    : Doc;

/// <summary>
/// <paramref name="Preferred"/>, unless one of its lines would run past the width while every
/// line of <paramref name="Fallback"/> fits, or both fit and only <paramref name="Preferred"/>
/// breaks an atom join (<see cref="DocGroup.IsAtomJoin"/>): then <paramref name="Fallback"/>. Each is tried as
/// it would render from the current column, with what follows it on its last line, and a
/// <c>//</c> comment counts for nothing, as in a group's fit test. A list hugged to its
/// parentheses prefers that form and falls back to <c>(</c> ending its line where lining up
/// under a <c>(</c> far to the right would pass the width (spec § 2). With
/// <paramref name="Head"/>, nothing is tried: <paramref name="Preferred"/> while
/// <paramref name="Head"/>, the text its first line holds whatever its groups do, fits flat
/// from the current column, else <paramref name="Fallback"/>; a single call on an atom keeps
/// <c>receiver.Name(</c> on one line that way (spec § 4).
/// </summary>
public sealed record DocFirstFit(
    Doc Preferred,
    Doc Fallback,
    Doc? Head = null)
    : Doc;

/// <summary>
/// Decreases indent by <paramref name="Levels"/> while rendering <paramref name="Inner"/>:
/// a label sits one level out from the statements around it.
/// </summary>
public sealed record DocOutdent(
    int Levels,
    Doc Inner)
    : Doc;

/// <summary>
/// Renders <paramref name="WhenBroken"/> if the enclosing group broke, else
/// <paramref name="WhenFlat"/>. With <paramref name="Follows"/>, it takes the branch of the
/// group that id names instead, a group written earlier on its line, and reads that group as
/// flat until it is walked, as a fit test does: the group's own fit test measures
/// <paramref name="WhenFlat"/> after it. Either branch renders in the enclosing mode.
/// </summary>
public sealed record DocIfBreak(
    Doc WhenBroken,
    Doc WhenFlat,
    DocGroupId? Follows = null)
    : Doc;

/// <summary>Concatenates a list of <see cref="Doc"/>s in order.</summary>
public sealed record DocConcat(
    IReadOnlyList<Doc> Items)
    : Doc;

/// <summary>Empty Doc — renders nothing.</summary>
public sealed record DocEmpty
    : Doc
{
    public static readonly DocEmpty Instance
        = new();
}

/// <summary>
/// A canonical blank line in the output. Renders as a single newline at clamped-zero
/// indent — when combined with the surrounding context's own hard line breaks, this
/// produces one visually blank line. Spec § 8.
/// </summary>
/// <remarks>
/// A dedicated kind lets <c>BlankLineNormalizer</c> find and collapse adjacent blank lines
/// in the IR rather than scrubbing rendered text.
/// </remarks>
public sealed record DocBlankLine
    : Doc
{
    public static readonly DocBlankLine Instance
        = new();
}

/// <summary>
/// A hard line break after which the cursor sits at column 0, ignoring the current
/// indent. Used for lines that must begin in column 0 regardless of nesting:
/// preprocessor directives (spec § 14), block-comment continuations, and disabled
/// text whose original indent is baked into its own literal text.
/// </summary>
/// <remarks>
/// Renders identically to <see cref="DocBlankLine"/> (a newline that resets the column
/// to zero without emitting indent), but is a <em>distinct</em> kind so that
/// <c>BlankLineNormalizer</c> does not mistake a column-zero directive line for a
/// collapsible blank line.
/// </remarks>
public sealed record DocColumnZeroLine
    : Doc
{
    public static readonly DocColumnZeroLine Instance
        = new();
}
