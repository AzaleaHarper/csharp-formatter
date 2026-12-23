using Csf.Domain;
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
        // An atom value stays beside the operator while that line fits in 80 columns; past
        // it, and for a deeper value, the value splits after the operator (spec § 3). So does
        // any value after a target that breaks (an initializer's chopped index key), as a
        // statement's assignment does.
        var target
            = ExpressionVisitor.Build(assignment.Left);

        var operatorComment
            = OperatorComment(assignment);

        var wrapped
            = BuildWrapped(
                assignment,
                operatorComment,
                target);

        if (operatorComment is not DocEmpty
            || !Atoms.IsAtom(assignment.Right)
            || DocShape.IsMultiLine(target))
        {
            return wrapped;
        }

        var joined
            = EqualsClauseDoc.BuildInline(
                OperatorText(assignment),
                assignment.OperatorToken,
                target,
                Atoms.Text(assignment.Right),
                assignment.Right);

        return AtomJoin.BesideOperatorWhileItFits(
            joined,
            asAnyOther: wrapped,
            operatorToken: assignment.OperatorToken,
            value: assignment.Right);
    }

    /// <summary>
    /// Builds the Doc IR for an assignment used as a statement: the operator starts its
    /// own continuation line (spec § 3).
    /// </summary>
    public static Doc BuildStatement(
        AssignmentExpressionSyntax assignment)
    {
        return BuildWrapped(
            assignment,
            OperatorComment(assignment),
            ExpressionVisitor.Build(assignment.Left));
    }

    private static DocConcat BuildWrapped(
        AssignmentExpressionSyntax assignment,
        Doc operatorComment,
        Doc target)
        => EqualsClauseDoc.BuildWrapped(
            operatorComment,
            OperatorText(assignment),
            assignment.OperatorToken,
            target,
            ExpressionVisitor.BuildValueAfter(
                assignment.OperatorToken,
                assignment.Right),
            assignment.Right);

    private static string OperatorText(
        AssignmentExpressionSyntax assignment)
        => assignment
            .OperatorToken
            .Text;

    // A comment on its own line above the operator is parked in the operator token's
    // leading trivia and must keep that line, as it does above a declaration's `=`.
    private static Doc OperatorComment(
        AssignmentExpressionSyntax assignment)
        => CommentVisitor.BuildLeading(assignment.OperatorToken);
}
