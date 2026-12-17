using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// The pairs of spec § 3: two atoms joined by one binary operator, whichever operator
/// (<c>i &lt; n</c>, <c>a + b</c>, <c>a &amp;&amp; b</c>, <c>name ?? "none"</c>,
/// <c>int or long</c>), written whole on one line wherever they stand. A pair is not an
/// atom: as an operand of an enclosing operator it has parts, so that chain breaks
/// (<c>a + b > 0</c> breaks at <c>&gt;</c>), and so does a parenthesised expression.
/// </summary>
internal static class Pairs
{
    public static bool IsPair(
        BinaryExpressionSyntax binary)
        => Atoms.IsAtom(
            binary.Left)
        && Atoms.IsAtom(
            binary.Right);

    public static bool IsPair(
        BinaryPatternSyntax pattern)
        => Atoms.IsAtomPattern(
            pattern.Left)
        && Atoms.IsAtomPattern(
            pattern.Right);

    /// <summary>
    /// True when <paramref name="expression"/> is written whole on one line wherever it
    /// stands: an atom, or a pair whose comments its one-line form carries
    /// (<see cref="BinaryExpressionVisitor.StaysWhole"/>).
    /// </summary>
    public static bool IsWrittenWhole(
        ExpressionSyntax expression)
        => Atoms.IsAtom(
            expression)
        || expression is BinaryExpressionSyntax binary
            && BinaryExpressionVisitor.StaysWhole(
                binary);
}
