using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for an assignment expression: <c>lhs = rhs</c> (and the compound forms
/// <c>+=</c>, <c>-=</c>, <c>*=</c>, <c>/=</c>, <c>%=</c>, <c>&amp;=</c>, <c>|=</c>,
/// <c>^=</c>, <c>&lt;&lt;=</c>, <c>&gt;&gt;=</c>, <c>??=</c>). Spec § 4.9 — single space
/// around the operator.
/// </summary>
/// <remarks>
/// Plan 2 / Task 16 introduced the inline form. Plan 4 / Task 24c adds the wrapping
/// rule for an assignment STATEMENT (an expression statement <c>lhs = rhs;</c>):
/// <see cref="BuildStatement"/> moves the operator onto its own continuation line when
/// the right-hand side is multi-line (a 2+-link chain, a wrapped binary, a chopped
/// argument list, etc.), and keeps a simple right-hand side inline.
/// <para>
/// <see cref="Build"/> stays the inline-only form: it is used for an
/// <c>AssignmentExpressionSyntax</c> that is NOT a statement — most importantly a
/// <c>Member = value</c> entry inside <c>{ }</c> initializer braces, where the operator
/// never wraps. Recurses into both sides via <see cref="ExpressionVisitor"/>.
/// </para>
/// </remarks>
internal static class AssignmentVisitor
{
    public static Doc Build(
        AssignmentExpressionSyntax assignment)
        => new DocConcat(
            [
                ExpressionVisitor.Build(
                    assignment
                        .Left),
                new DocText(
                    $" {assignment
                        .OperatorToken
                        .Text} "),
                ExpressionVisitor.Build(
                    assignment
                        .Right),]);

    /// <summary>
    /// Builds Doc IR for an assignment used as a statement. Plan 4 / Task 24h: the
    /// operator moves onto its own indented continuation line iff the right-hand side
    /// wraps under the unified rule (<see cref="ExpressionWrapping.Wraps"/>); a simple
    /// right-hand side keeps the assignment inline.
    /// </summary>
    public static Doc BuildStatement(
        AssignmentExpressionSyntax assignment)
    {
        var target = ExpressionVisitor.Build(
            assignment
                .Left);

        var operatorText = OperatorText(
            assignment);

        if (WrapsEquals(assignment))
        {
            // BuildBodyLevelInline so a binary right-hand side keeps its first operand
            // on the `=` line; the wrapped binary is still the "wrapping RHS" that makes
            // the `=` itself wrap.
            var wrappedValue = ExpressionVisitor.BuildBodyLevelInline(
                assignment
                    .Right);

            return EqualsClauseDoc.BuildWrapped(
                operatorText,
                target,
                wrappedValue);
        }

        return EqualsClauseDoc.BuildInline(
            operatorText,
            target,
            ExpressionVisitor.Build(
                assignment
                    .Right));
    }

    private static string OperatorText(
        AssignmentExpressionSyntax assignment)
        => assignment
            .OperatorToken
            .Text;

    /// <summary>
    /// True when the assignment's <c>=</c> moves onto its own continuation line: either
    /// the right-hand side wraps under the unified rule (Plan 4 Task 24h), or the
    /// assignment is a deconstruction DECLARATION (Plan 4 Task 24g gap 4) — its left-hand
    /// side introduces variables, so it wraps like any declaration-with-initializer.
    /// </summary>
    private static bool WrapsEquals(
        AssignmentExpressionSyntax assignment)
        => ExpressionWrapping.Wraps(assignment.Right) || IsDeconstructionDeclaration(assignment);

    /// <summary>
    /// True when the assignment's left-hand side declares variables — <c>var (a, b)</c>
    /// or <c>(var a, var b)</c>. Both contain a <see cref="DeclarationExpressionSyntax"/>;
    /// detecting one anywhere on the left-hand side distinguishes a declaration from a
    /// plain re-assignment.
    /// </summary>
    private static bool IsDeconstructionDeclaration(
        AssignmentExpressionSyntax assignment)
        => assignment
            .Left
            .DescendantNodesAndSelf()
            .OfType<DeclarationExpressionSyntax>()
            .Any();
}
