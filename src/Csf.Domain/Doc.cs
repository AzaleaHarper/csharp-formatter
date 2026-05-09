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
    private protected Doc() { }
}

/// <summary>Literal text. Never contains newlines (use <see cref="DocLine"/> for those).</summary>
public sealed record DocText(string Value) : Doc;

/// <summary>A potential line break whose behavior depends on its enclosing group.</summary>
public sealed record DocLine(LineMode Mode) : Doc;

/// <summary>
/// A unit of layout that either fits flat or breaks. The renderer tries flat first.
/// Setting <paramref name="ShouldBreak"/> to <c>true</c> forces the broken form.
/// </summary>
public sealed record DocGroup(Doc Inner, bool ShouldBreak = false) : Doc;

/// <summary>Increases indent by <paramref name="Levels"/> while rendering <paramref name="Inner"/>.</summary>
public sealed record DocIndent(int Levels, Doc Inner) : Doc;

/// <summary>
/// Decreases indent by <paramref name="Levels"/> while rendering <paramref name="Inner"/>.
/// Used for chained-call dots that visually hang outside the body indent.
/// </summary>
public sealed record DocOutdent(int Levels, Doc Inner) : Doc;

/// <summary>
/// Renders <paramref name="WhenBroken"/> if the enclosing group broke, else
/// <paramref name="WhenFlat"/>. Common use: trailing comma (`,` when broken, empty when flat).
/// </summary>
public sealed record DocIfBreak(Doc WhenBroken, Doc WhenFlat) : Doc;

/// <summary>Concatenates a list of <see cref="Doc"/>s in order.</summary>
public sealed record DocConcat(IReadOnlyList<Doc> Items) : Doc;

/// <summary>Empty Doc — renders nothing.</summary>
public sealed record DocEmpty : Doc
{
    public static readonly DocEmpty Instance = new();
}
