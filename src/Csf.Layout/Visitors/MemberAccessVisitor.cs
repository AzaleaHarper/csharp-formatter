using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a member-access expression: <c>receiver.Name</c> (or the rare
/// pointer form <c>p-&gt;Name</c>). Spec § 4.4 — chained-call chop is part of this
/// rule, but its detection root is the surrounding <c>InvocationExpressionSyntax</c>
/// (Task 17). For Task 15, this visitor only renders the inline form.
/// </summary>
/// <remarks>
/// Plan 2 / Task 15. Recurses into the receiver via <see cref="ExpressionVisitor"/>.
/// The member name (<see cref="SimpleNameSyntax"/>, including <see cref="GenericNameSyntax"/>)
/// renders via <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/> as a placeholder
/// since generic-name layout is out of Task 15 scope.
///
/// Chain-chop (spec § 4.4): when this <c>MemberAccess</c> is part of a 2+-call chain,
/// the chain root is the outermost <c>InvocationExpression</c>, not this node. Task 17
/// implements that detection inside <c>InvocationVisitor</c>; this visitor stays
/// strictly inline.
/// </remarks>
internal static class MemberAccessVisitor
{
    public static Doc Build(MemberAccessExpressionSyntax memberAccess)
        => new DocConcat(
            [
                ExpressionVisitor.Build(memberAccess.Expression),
                DotComment(memberAccess.OperatorToken),
                new DocText(memberAccess.OperatorToken.Text),
                new DocText(memberAccess.Name.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim()),
            ]);

    /// <summary>
    /// A <c>//</c> / <c>/* */</c> comment stranded between the receiver and the
    /// <c>.</c> of a member access (a comment mid a short fluent call that is too
    /// short — fewer than two segments — for the chain chopper to handle) is parked
    /// in the dot token's leading trivia. Emit it on its own line(s) before the dot
    /// so it survives the round-trip; whitespace-only trivia yields no break.
    /// </summary>
    private static Doc DotComment(SyntaxToken operatorToken)
    {
        var leadingComment = CommentVisitor.BuildLeading(operatorToken);
        if (leadingComment is DocEmpty)
        {
            return DocEmpty.Instance;
        }
        return new DocConcat([new DocLine(LineMode.Hard), leadingComment]);
    }
}
