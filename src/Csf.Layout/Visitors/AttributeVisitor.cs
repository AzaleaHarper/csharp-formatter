using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for the attribute lists attached to a declaration. Plan 2 / Task 5:
/// each <see cref="AttributeSyntax"/> renders on its own line in its own bracket pair
/// (spec § 4.6 + § 4.9), regardless of whether the author grouped them with commas
/// inside one <see cref="AttributeListSyntax"/>. Targets (<c>assembly:</c>,
/// <c>return:</c>, etc.) are preserved on every emitted line. Author order of named
/// arguments is preserved here; Plan 3 alphabetizes.
/// </summary>
internal static class AttributeVisitor
{
    public static Doc Build(SyntaxList<AttributeListSyntax> attributeLists)
    {
        if (attributeLists.Count == 0)
        {
            return DocEmpty.Instance;
        }

        var docList = new List<Doc>();
        foreach (var attributeList in attributeLists)
        {
            AppendAttributeList(docList, attributeList);
        }
        return new DocConcat(docList);
    }

    private static void AppendAttributeList(List<Doc> docList, AttributeListSyntax attributeList)
    {
        var target = TargetPrefix(attributeList.Target);
        foreach (var attribute in attributeList.Attributes)
        {
            docList.Add(new DocText($"[{target}{NormalizedText(attribute)}]"));
            docList.Add(new DocLine(LineMode.Hard));
        }
    }

    private static string NormalizedText(AttributeSyntax attribute)
        // NormalizeWhitespace gives us canonical spacing inside the argument list
        // (space after commas, space around `=` of named args). TrimEnd removes the
        // trailing newline trivia NormalizeWhitespace appends.
        => attribute.NormalizeWhitespace().ToFullString().TrimEnd();

    private static string TargetPrefix(AttributeTargetSpecifierSyntax? target)
        => target is null ? "" : $"{target.Identifier.ValueText}: ";
}
