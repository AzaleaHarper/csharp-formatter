namespace Csf.Razor;

/// <summary>What a piece of C# is in its view.</summary>
public enum PieceKind
{
    /// <summary>An expression, without what a statement adds to it.</summary>
    Expression,
    /// <summary>The members between the braces of <c>@functions</c>.</summary>
    Members,
    /// <summary>One statement, such as <c>if (...) { ... }</c>.</summary>
    Statement,
    /// <summary>The statements between the braces of <c>@{ ... }</c>.</summary>
    Statements,
}

/// <summary>
/// Lays out the C# of a view by csf's C# rules. Both methods throw
/// <see cref="UnreadableViewException"/> for a piece that is not C# on its own or that C#'s
/// round-trip check refuses.
/// </summary>
public interface ICSharpPieces
{
    /// <summary>An expression on one line, as csf writes one inside a string.</summary>
    string Flat(
        string expression);

    /// <summary>
    /// The piece laid out from <paramref name="margin"/> on: every line but the first carries
    /// that indent already, and the first starts with <paramref name="prefix"/>.
    /// <paramref name="suffix"/> is the width to leave free behind the last line.
    /// </summary>
    string LayOut(
        string code,
        PieceKind kind,
        int margin,
        string prefix,
        int suffix);
}
