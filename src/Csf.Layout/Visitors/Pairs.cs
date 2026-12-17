using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// The pairs of spec § 3: two atoms joined by one binary operator, whichever operator
/// (<c>i &lt; n</c>, <c>a + b</c>, <c>a &amp;&amp; b</c>, <c>name ?? "none"</c>,
/// <c>int or long</c>), written whole on one line wherever they stand. An operand that
/// opens a block (<c>o == new Order { Id = 1 }</c>) counts as an atom here: the pair's
/// line holds <c>o == new Order</c> and the block opens below it. A pair is not an atom:
/// as an operand of an enclosing operator it has parts, so that chain breaks
/// (<c>a + b > 0</c> breaks at <c>&gt;</c>), and so does a parenthesised expression.
/// </summary>
internal static class Pairs
{
    public static bool IsPair(
        BinaryExpressionSyntax binary)
        => IsPairOperand(
            binary.Left)
        && IsPairOperand(
            binary.Right);

    private static bool IsPairOperand(
        ExpressionSyntax operand)
        => Atoms.IsAtom(
            operand)
        || OpensABlock(
            operand);

    /// <summary>
    /// True when <paramref name="operand"/> is laid out as a header on its line and an
    /// Allman block below it, nothing of it breaking before the block: an object creation
    /// with an initializer and no arguments, a collection expression with elements, an
    /// anonymous object, an array creation with an initializer, a <c>with</c> on an atom or
    /// a switch expression. A lambda never stands here: the grammar gives it no place as a
    /// binary operand.
    /// </summary>
    public static bool OpensABlock(
        ExpressionSyntax operand)
        => operand switch
        {
            BaseObjectCreationExpressionSyntax
            {
                ArgumentList: null
                    or
                    {
                        Arguments.Count: 0,
                    },
                Initializer.Expressions.Count: > 0,
            } => true,
            CollectionExpressionSyntax
            {
                Elements.Count: > 0,
            } => true,
            AnonymousObjectCreationExpressionSyntax
                or SwitchExpressionSyntax => true,
            ArrayCreationExpressionSyntax
            {
                Initializer.Expressions.Count: > 0,
            } => true,
            ImplicitArrayCreationExpressionSyntax
            {
                Initializer.Expressions.Count: > 0,
            } => true,
            WithExpressionSyntax with => Atoms.IsAtom(
                with.Expression),
            _ => false,
        };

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
