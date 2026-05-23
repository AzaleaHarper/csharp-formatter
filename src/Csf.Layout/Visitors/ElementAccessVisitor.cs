using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for an element access expression: <c>receiver[arg, ...]</c>. Spec
/// § 4.9 — no space between the receiver and the bracket, no space inside the
/// brackets.
/// </summary>
/// <remarks>
/// Plan 2 / Task 15. Recurses into the receiver via <see cref="ExpressionVisitor"/>.
/// The argument list (<c>BracketedArgumentListSyntax</c>) renders via
/// <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/> as a placeholder; Task 17
/// introduces a dedicated argument-list visitor.
/// </remarks>
internal static class ElementAccessVisitor
{
    public static Doc Build(
        ElementAccessExpressionSyntax elementAccess)
        => new DocConcat(
            [
                ExpressionVisitor.Build(
                    elementAccess
                        .Expression),
                new DocText(
                    elementAccess
                        .ArgumentList
                        .WithoutTrivia()
                        .NormalizeWhitespace()
                        .ToFullString()
                        .Trim()),
            ]);
}
