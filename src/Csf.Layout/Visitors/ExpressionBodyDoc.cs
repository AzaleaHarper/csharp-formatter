using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Shared builder for the "=> expr;" tail used by expression-bodied properties,
/// accessors, and (later) indexers / local functions. Spec § 4.6: <c>=&gt;</c> always at
/// line START — newline before <c>=&gt;</c>, indented +1 from the declaration header.
/// </summary>
internal static class ExpressionBodyDoc
{
    public static DocIndent IndentedArrowLine(ArrowExpressionClauseSyntax expressionBody)
    {
        var expressionText = expressionBody.Expression.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim();
        return new DocIndent(1, new DocConcat(
            [
                new DocLine(LineMode.Hard),
                new DocText($"=> {expressionText};"),
            ]));
    }
}
