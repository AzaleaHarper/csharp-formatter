namespace Csf.Domain;

/// <summary>
/// The Doc Intermediate Representation for layout. Walked by <c>DocRenderer</c> with a
/// width budget; <see cref="DocGroup"/> nodes break or stay flat to fit.
/// </summary>
/// <remarks>
/// The hierarchy is sealed-by-private-constructor: external assemblies cannot subclass
/// <see cref="Doc"/>. To extend with a new node kind, add the record here AND update
/// every switch statement that pattern-matches on <see cref="Doc"/>
/// (<see cref="Csf.Render.DocRenderer.Walk"/>, <see cref="Csf.Render.DocRenderer.MeasureFlat"/>).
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
        = new(
            " ");
}

/// <summary>A potential line break whose behavior depends on its enclosing group.</summary>
public sealed record DocLine(
    LineMode Mode)
    : Doc
{
    /// <summary>A line break in every form: one instance for all.</summary>
    public static readonly DocLine Hard
        = new(
            LineMode.Hard);
}

/// <summary>
/// A unit of layout that either fits flat or breaks. The renderer tries flat first.
/// Setting <paramref name="ShouldBreak"/> to <c>true</c> forces the broken form.
/// <paramref name="Id"/> names the group for a later <see cref="DocIfBreak"/> that
/// follows its choice.
/// </summary>
public sealed record DocGroup(
    Doc Inner,
    bool ShouldBreak = false,
    DocGroupId? Id = null)
    : Doc;

/// <summary>
/// A choice between two layouts made by the first line of the first. The renderer takes
/// <paramref name="WhenFirstLineFits"/> when its first line, read as a flat group reads it
/// (a group not forced to break read flat, a hard line or a forced group's line break
/// ending the line), and what follows it on that line fit in the width; otherwise
/// <paramref name="Otherwise"/>. The one taken renders in the enclosing mode, so a group
/// inside it decides for itself. For an option that holds a line break by its shape, such
/// as a switch arm's result kept on the arm's line (<c>pattern => Head(</c> then chopped
/// arguments), which a <see cref="DocGroup"/> would never find to fit flat; Prettier's
/// conditional group measures its states the same way.
/// </summary>
public sealed record DocFirstLineChoice(
    Doc WhenFirstLineFits,
    Doc Otherwise)
    : Doc;

/// <summary>
/// <paramref name="Head"/>, a space, then <paramref name="Tail"/> on one line while that line
/// fits; otherwise the tail on the next line, <paramref name="Levels"/> deeper, when its first
/// line (and what follows it on that line) fits there, the head's groups then judged with the
/// line ending after the head; otherwise one line still, the head read flat, since the break
/// would leave the tail's line too long and gain nothing. Both are tried read flat first, a
/// <see cref="DocFirstLineChoice"/> taking its first option (a parameter's default on the
/// name's line), then read as the breaking line renders them, a choice not yet judged taking
/// its broken option (the default below): the type and name stay together while they fit.
/// The choice is made before the head renders, so the break comes first and a group in the
/// head breaks only if the head alone does not fit: a declaration's type kept whole above
/// its name, broken inside its
/// <c>&lt;...&gt;</c> only when it is too long by itself (her rulings, 2026-12-12:
/// <c>private readonly Mapping&lt;CustomerState&gt;</c> above <c>    _customerStateMapping;</c>).
/// A head that broke puts the tail one level deeper still, below the head's own items.
/// With <paramref name="Fallback"/>, the last resort puts that in place of the tail: a
/// <c>when</c> clause read as one line to choose its place, whose condition is too long even
/// for a line of its own, stays on the pattern's line with its condition broken there.
/// With <paramref name="TailStays"/>, the tail never moves: one line while it fits;
/// otherwise the head with its groups judged as the line ending after it, then a space and
/// the tail on the head's last line, past the width if need be. A parameter's name stays
/// beside its type that way (her ruling, 2026-12-14: names never wrap in parameter lists),
/// the type broken inside its <c>&lt;...&gt;</c> only when it is too long by itself.
/// </summary>
public sealed record DocBreakBeforeTail(
    Doc Head,
    Doc Tail,
    int Levels = 1,
    Doc? Fallback = null,
    bool TailStays = false)
    : Doc;

/// <summary>
/// Names a <see cref="DocGroup"/> so that a <see cref="DocIfBreak"/> after it can follow
/// that group's choice rather than its own enclosing group's (Prettier's group id, as
/// in its <c>indentIfBreak</c>): what continues a line a group may break onto is
/// indented from that line only when the group broke. Compared by reference.
/// </summary>
public sealed class DocGroupId { }

/// <summary>Increases indent by <paramref name="Levels"/> while rendering <paramref name="Inner"/>.</summary>
public sealed record DocIndent(
    int Levels,
    Doc Inner)
    : Doc;

/// <summary>
/// Decreases indent by <paramref name="Levels"/> while rendering <paramref name="Inner"/>.
/// Used for chained-call dots that visually hang outside the body indent.
/// </summary>
public sealed record DocOutdent(
    int Levels,
    Doc Inner)
    : Doc;

/// <summary>
/// Renders <paramref name="WhenBroken"/> if the enclosing group broke, else
/// <paramref name="WhenFlat"/>. Common use: trailing comma (`,` when broken, empty when flat).
/// With <paramref name="GroupId"/>, follows that group's choice instead, a group rendered
/// before this node; one not yet rendered counts as flat.
/// </summary>
public sealed record DocIfBreak(
    Doc WhenBroken,
    Doc WhenFlat,
    DocGroupId? GroupId = null)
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
/// produces one visually blank line. Spec § 4.8.
/// </summary>
/// <remarks>
/// Introduced by Plan 2 / Task 23 to replace the <c>DocOutdent(1024, DocLine(Hard))</c>
/// workaround that earlier tasks used (see <c>LayoutConstants.BlankLine</c>). Having a
/// dedicated primitive lets <c>BlankLineNormalizer</c> identify and collapse adjacent
/// blank lines at the IR level rather than scrubbing rendered text.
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
/// preprocessor directives (spec § 4.14), block-comment continuations, and disabled
/// text whose original indent is baked into its own literal text.
/// </summary>
/// <remarks>
/// Renders identically to <see cref="DocBlankLine"/> (a newline that resets the column
/// to zero without emitting indent), but is a <em>distinct</em> kind so that
/// <c>BlankLineNormalizer</c> does not mistake a column-zero directive line for a
/// collapsible blank line. Replaces the <c>DocOutdent(1024, DocLine(Hard))</c> trick
/// that drove the indent hugely negative to exploit the renderer's zero-clamp — the
/// same workaround <see cref="DocBlankLine"/> retired for blank lines.
/// </remarks>
public sealed record DocColumnZeroLine
    : Doc
{
    public static readonly DocColumnZeroLine Instance
        = new();
}
