using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a conditional-access expression: <c>receiver?.WhenNotNull</c>.
/// Spec § 4.4 — chop_always for <c>?.</c>-chains of 2+ calls is part of this rule,
/// but the chain detection root is the surrounding <c>InvocationExpressionSyntax</c>
/// (Task 17). For Task 15, this visitor only renders the inline form.
/// </summary>
/// <remarks>
/// Plan 2 / Task 15. The <see cref="ConditionalAccessExpressionSyntax.WhenNotNull"/>
/// branch holds the rest of the chain — typically a <see cref="MemberBindingExpressionSyntax"/>
/// (<c>.Length</c>) optionally followed by further accesses. We render that branch
/// via <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/> for now since member-
/// binding has no dedicated visitor in Task 15. Recursion into the receiver uses
/// <see cref="ExpressionVisitor"/>.
///
/// Chain-chop (spec § 4.4): same deferral as <see cref="MemberAccessVisitor"/> —
/// the chain root is the outermost invocation, handled in Task 17.
/// </remarks>
internal static class ConditionalAccessVisitor
{
    public static Doc Build(
        ConditionalAccessExpressionSyntax conditionalAccess)
        => new DocConcat(
            [
                ExpressionVisitor.Build(
                    conditionalAccess
                        .Expression),
                new DocText(
                    conditionalAccess
                        .OperatorToken
                        .Text),
                new DocText(
                    conditionalAccess
                        .WhenNotNull
                        .WithoutTrivia()
                        .NormalizeWhitespace()
                        .ToFullString()
                        .Trim()),
            ]);
}
