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
/// Plan 2 / Task 16. Renders inline only; the spec allows wrapping at <c>=</c> to line
/// start when the right-hand side overflows, but Plan 2 leaves that to the surrounding
/// statement context (e.g. local declarations, expression statements). Recurses into
/// both sides via <see cref="ExpressionVisitor"/>.
/// </remarks>
internal static class AssignmentVisitor
{
    public static Doc Build(AssignmentExpressionSyntax assignment)
        => new DocConcat(
            [
                ExpressionVisitor.Build(assignment.Left),
                new DocText($" {assignment.OperatorToken.Text} "),
                ExpressionVisitor.Build(assignment.Right),
            ]);
}
