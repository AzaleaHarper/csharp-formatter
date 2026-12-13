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
    {
        // #305 ruling 2026-08-28 (refined same day): initializer members
        // follow the ARGUMENT rule — a value atom (a literal, an
        // identifier, `parameter.value`, a zero-arg static call) keeps
        // `Member = value` inline; anything deeper splits at `=` like
        // every other assignment. A collection-expression value holds
        // `Member = [` inline with the block below (kept exception —
        // `Member` ⏎ `=` ⏎ `[` reads as three stranded lines).
        var target
            = ExpressionVisitor
                .Build(
                    assignment.Left);

        var operatorComment
            = OperatorComment(
                assignment);

        if (operatorComment is DocEmpty
            && ExpressionWrapping
                .IsValueAtom(
                    assignment.Right))
        {
            // The atom keeps `Member = value` on one line while the line fits, and otherwise
            // splits at the operator as a deeper value does, the atom kept whole (wrap to 80).
            var operatorText
                = assignment
                    .OperatorToken
                    .Text;

            // The value owns the comment after the assignment's last token
            // (CommentVisitor.OwnsTrailingComment); as text it carries it itself.
            DocConcat atom
                = new(
                    [
                        new DocText(
                            NormalizedText
                                .SafeNormalizedText(
                                    assignment.Right)
                                .Trim()),
                        CommentVisitor
                            .OwnedTrailingComment(
                                assignment.Right),
                    ]);

            return FlatWhileItFits
                .Build(
                    assignment,
                    EqualsClauseDoc
                        .BuildInline(
                            operatorText,
                            assignment.OperatorToken,
                            target,
                            atom,
                            assignment.Right),
                    () =>
                        EqualsClauseDoc
                            .BuildWrapped(
                                DocEmpty.Instance,
                                operatorText,
                                assignment.OperatorToken,
                                target,
                                atom,
                                assignment.Right));
        }

        if (assignment
                .Right is CollectionExpressionSyntax
            {
                Elements.Count: > 0
            } collectionExpression)
        {
            return BuildCollectionValue(
                collectionExpression,
                operatorComment,
                assignment.OperatorToken,
                target);
        }

        return EqualsClauseDoc
            .BuildWrapped(
                operatorComment,
                assignment
                    .OperatorToken
                    .Text,
                assignment.OperatorToken,
                target,
                ExpressionVisitor
                    .BuildBodyLevelInline(
                        assignment.Right),
                assignment.Right);
    }

    // An own-line comment parked in the operator token's LEADING trivia
    // (`node.Children[i]` / `// why` / `??= new Node()`) keeps its own line above the
    // operator, as the `=` of a declaration does (#238). Dropped, it failed the round-trip
    // check and the whole file went unformatted.
    private static Doc OperatorComment(
        AssignmentExpressionSyntax assignment)
        => CommentVisitor
            .BuildLeading(
                assignment.OperatorToken);

    // A collection value keeps `target = [` inline with the block below, unless a comment
    // must keep its own line above the operator: then the wrapped shape, as
    // EqualsClauseDoc.BuildClause does for a declaration.
    private static Doc BuildCollectionValue(
        CollectionExpressionSyntax collectionExpression,
        Doc operatorComment,
        SyntaxToken operatorToken,
        Doc target)
    {
        DocConcat collectionBlock
            = new(
                [
                    CollectionExpressionVisitor
                        .BuildBlock(
                            collectionExpression),
                    CommentVisitor
                        .OwnedTrailingComment(
                            collectionExpression),
                ]);

        return operatorComment is DocEmpty
            ? EqualsClauseDoc
                .BuildInline(
                    operatorText: operatorToken.Text,
                    operatorToken: operatorToken,
                    target: target,
                    value: collectionBlock,
                    valueNode: collectionExpression,
                    valueOpensItsOwnLine: true)
            : EqualsClauseDoc
                .BuildWrapped(
                    leadingComment: operatorComment,
                    operatorText: operatorToken.Text,
                    operatorToken: operatorToken,
                    target: target,
                    value: collectionBlock,
                    valueNode: collectionExpression,
                    valueOpensItsOwnLine: true);
    }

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
            = ExpressionVisitor
                .Build(
                    assignment.Left);

        var operatorText
            = OperatorText(
                assignment);

        var operatorComment
            = OperatorComment(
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
            return BuildCollectionValue(
                collectionExpression,
                operatorComment,
                assignment.OperatorToken,
                target);
        }

        // BuildBodyLevelInline so a binary right-hand side keeps its first operand on the
        // `=` line; later operators still wrap below.
        var wrappedValue
            = ExpressionVisitor
                .BuildBodyLevelInline(
                    assignment.Right);

        return EqualsClauseDoc
            .BuildWrapped(
                operatorComment,
                operatorText,
                assignment.OperatorToken,
                target,
                wrappedValue,
                assignment.Right);
    }

    private static string OperatorText(
        AssignmentExpressionSyntax assignment)
        => assignment
            .OperatorToken
            .Text;
}
