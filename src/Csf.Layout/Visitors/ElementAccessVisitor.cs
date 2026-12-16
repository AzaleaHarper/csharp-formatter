using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for an element access expression: <c>receiver[arg, ...]</c>. Spec
/// § 4.9 — no space between the receiver and the bracket, no space inside the
/// brackets.
/// </summary>
/// <remarks>
/// Recurses into the receiver via <see cref="ExpressionVisitor"/>. The argument list
/// (<c>BracketedArgumentListSyntax</c>) renders flat via
/// <c>NormalizedText.SafeFlatText</c>; indexer arguments never chop.
/// </remarks>
internal static class ElementAccessVisitor
{
    public static Doc Build(
        ElementAccessExpressionSyntax elementAccess)
        => new DocConcat(
            [
                ExpressionVisitor
                    .Build(
                        elementAccess.Expression),
                new DocText(
                    NormalizedText
                        .SafeFlatText(
                            elementAccess.ArgumentList)),
            ]);
}
