using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for an assignment expression, plain or compound: as a statement the
/// operator starts a continuation line (spec § 3); as an initializer member the value
/// follows the argument rule for atoms (spec § 3).
/// </summary>
internal static class AssignmentVisitor
{
    public static Doc Build(
        AssignmentExpressionSyntax assignment)
    {
        // An atom value stays beside the operator while it fits, a deeper value splits
        // after it, and a collection value keeps `Member = [` on one line so the three
        // tokens do not strand on three lines (spec § 3).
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
            var operatorText
                = assignment
                    .OperatorToken
                    .Text;

            // Rendered as text, the value must carry the trailing comment it owns itself.
            DocConcat atom
                = new(
                    [
                        new DocText(
                            NormalizedText
                                .SafeFlatText(
                                    assignment.Right)),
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

    /// <summary>
    /// Builds the Doc IR for an assignment used as a statement: the operator starts its
    /// own continuation line (spec § 3).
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

        // A collection-expression value keeps `=` on the statement's line and opens `[`
        // below (spec § 3).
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

    // A comment on its own line above the operator is parked in the operator token's
    // leading trivia and must keep that line, as it does above a declaration's `=`.
    private static Doc OperatorComment(
        AssignmentExpressionSyntax assignment)
        => CommentVisitor
            .BuildLeading(
                assignment.OperatorToken);

    // A comment that keeps its own line above the operator forces the wrapped shape, as it
    // does for a declaration.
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
}
