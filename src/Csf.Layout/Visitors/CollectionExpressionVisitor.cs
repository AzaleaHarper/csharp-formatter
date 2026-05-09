using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a C# 12 collection expression: <c>[1, 2, 3]</c>. Spec § 4.3
/// (chop_always when ≥ 1 element; empty <c>[]</c> stays inline) — same rule as
/// argument lists and initializer braces, just with square brackets. Plan 2 /
/// Task 17.
/// </summary>
/// <remarks>
/// Each element is a <see cref="CollectionElementSyntax"/> — either a plain
/// <see cref="ExpressionElementSyntax"/> or a <see cref="SpreadElementSyntax"/>
/// (<c>..source</c>). The element renders via
/// <see cref="Microsoft.CodeAnalysis.SyntaxNodeExtensions.NormalizeWhitespace"/>
/// for the spread prefix and recurses through <see cref="ExpressionVisitor"/>
/// for the underlying expression so nested invocations / nested collection
/// literals chop independently.
///
/// Unlike the brace initializer, a collection expression does NOT emit a
/// leading hard line — its surrounding context (an argument, an assignment
/// RHS) controls placement. The chopped form is
/// <c>[\n    e1,\n    e2,\n    eN]</c> — closing <c>]</c> glued to the last
/// element's line, no trailing comma (parallel with argument lists).
/// </remarks>
internal static class CollectionExpressionVisitor
{
    public static Doc Build(CollectionExpressionSyntax collection)
    {
        if (collection.Elements.Count == 0)
        {
            return new DocText("[]");
        }
        return BuildChopped(collection.Elements.Select(BuildElement).ToList());
    }

    private static DocConcat BuildChopped(List<Doc> elementDocs)
        => new DocConcat(
            [
                new DocText("["),
                new DocIndent(1, BuildChoppedItems(elementDocs)),
            ]);

    private static DocConcat BuildChoppedItems(List<Doc> elementDocs)
    {
        var docList = new List<Doc>(elementDocs.Count * 3);
        for (var index = 0; index < elementDocs.Count; index++)
        {
            var isLast = index == elementDocs.Count - 1;
            docList.Add(new DocLine(LineMode.Hard));
            docList.Add(elementDocs[index]);
            docList.Add(new DocText(isLast ? "]" : ","));
        }
        return new DocConcat(docList);
    }

    private static Doc BuildElement(CollectionElementSyntax element) => element switch
    {
        ExpressionElementSyntax expressionElement => ExpressionVisitor.Build(expressionElement.Expression),
        SpreadElementSyntax spread => new DocConcat(
            [new DocText(".."), ExpressionVisitor.Build(spread.Expression)]),
        _ => throw new NotImplementedException(
            $"collection element kind {element.GetType().Name} is not supported"),
    };
}
