using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a type's inheritance list (<c>: A, B, C</c>). Spec § 4.6 — the
/// list always chops onto its own line(s): the leading <c>:</c> sits at +4, the
/// first base type follows after <c>: </c>, and each continuation base lines up
/// visually with the first one at column +6 of the enclosing declaration.
/// </summary>
/// <remarks>
/// Plan 2 / Task 20. The +6 continuation alignment is one column unit (+4) plus a
/// literal 2-space lead, since the renderer's indent multiplier is 4 — there is no
/// half-step. Base type bodies render via <see cref="Microsoft.CodeAnalysis.SyntaxNodeExtensions.NormalizeWhitespace"/>
/// since most identifiers/generics fit inline; Task 20's deferred type-reference
/// helper handles the cases where a base spans multiple lines.
/// </remarks>
internal static class BaseListVisitor
{
    public static Doc Build(BaseListSyntax? baseList)
    {
        if (baseList is null || baseList.Types.Count == 0)
        {
            return DocEmpty.Instance;
        }

        return new DocIndent(1, Body(baseList));
    }

    private static DocConcat Body(BaseListSyntax baseList)
    {
        var types = baseList.Types;
        var items = new List<Doc>(types.Count * 3);
        items.Add(new DocLine(LineMode.Hard));
        items.Add(new DocText(": "));
        items.Add(new DocText(TypeText(types[0])));
        for (var typeIndex = 1; typeIndex < types.Count; typeIndex++)
        {
            items.Add(new DocText(","));
            items.Add(new DocLine(LineMode.Hard));
            items.Add(new DocText("  "));
            items.Add(new DocText(TypeText(types[typeIndex])));
        }

        return new DocConcat(items);
    }

    private static string TypeText(BaseTypeSyntax baseType)
        // BaseTypeSyntax wraps a TypeSyntax (plus optional primary-ctor args for
        // records); strip the wrapper so the central type renderer canonicalizes the
        // inner type uniformly.
        => baseType is SimpleBaseTypeSyntax simple
            ? TypeReferenceVisitor.Render(simple.Type)
            : baseType.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim();
}
