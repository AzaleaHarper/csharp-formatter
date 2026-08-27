using Csf.Domain;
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
        // BuildBodyLevelInline on the right-hand side so a wrapping binary chops
        // one operand per line below the `Member = first-operand` line — a `??`
        // chain inside `{ }` initializer braces shipped flat past the line limit
        // while a `.`-chain in the same position chopped (#303). Non-binary
        // right-hand sides render exactly as before.
        => new DocConcat(
            [
                ExpressionVisitor.Build(
                    assignment
                        .Left),
                new DocText(
                    $" {assignment
                        .OperatorToken
                        .Text} "),
                ExpressionVisitor.BuildBodyLevelInline(
                    assignment
                        .Right),
            ]);

    /// <summary>
    /// Builds Doc IR for an assignment used as a statement. Plan 4 / Task 24h: the
    /// operator moves onto its own indented continuation line iff the right-hand side
    /// wraps under the unified rule (<see cref="ExpressionWrapping.Wraps"/>); a simple
    /// right-hand side keeps the assignment inline.
    /// </summary>
    public static Doc BuildStatement(
        AssignmentExpressionSyntax assignment)
    {
        var target
            = ExpressionVisitor.Build(
                assignment
                    .Left);

        var operatorText
            = OperatorText(
                assignment);

        // A list/collection initializer keeps `=` inline and opens `[ … ]` as a block
        // below; every other assignment statement (including compound operators) puts the
        // operator on its own continuation line.
        if (assignment
                .Right is CollectionExpressionSyntax
            {
                Elements.Count: > 0
            } collectionExpression)
        {
            return EqualsClauseDoc.BuildInline(
                operatorText,
                target,
                CollectionExpressionVisitor.BuildBlock(
                    collectionExpression));
        }

        // BuildBodyLevelInline so a binary right-hand side keeps its first operand on the
        // `=` line; later operators still wrap below.
        var wrappedValue
            = ExpressionVisitor.BuildBodyLevelInline(
                assignment
                    .Right);

        return EqualsClauseDoc.BuildWrapped(
            operatorText,
            target,
            wrappedValue);
    }

    private static string OperatorText(
        AssignmentExpressionSyntax assignment)
        => assignment
            .OperatorToken
            .Text;
}
