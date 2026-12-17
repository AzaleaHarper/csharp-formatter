using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for an element access <c>receiver[args]</c>; the bracketed
/// argument list never chops and takes no inner spaces (spec § 9).
/// </summary>
internal static class ElementAccessVisitor
{
    public static Doc Build(
        ElementAccessExpressionSyntax elementAccess)
        => new DocConcat(
            [
                ExpressionVisitor
                    .Build(
                        elementAccess
                            .Expression),
                new DocText(
                    NormalizedText
                        .SafeFlatText(
                            elementAccess
                                .ArgumentList)),
            ]);
}
