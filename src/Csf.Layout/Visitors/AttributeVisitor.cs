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
/// arguments is preserved here; Plan 3 alphabetizes. Plan 2 / Task 17 (May-9 spec
/// lock-in) routes attribute argument lists through <see cref="ArgumentListVisitor"/>
/// so the chop_always rule fires identically to ordinary invocations.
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
        // A comment stranded between the last attribute list's `]` and the decorated
        // type/member (`[Obsolete] /* note */ class C`) is parked in the `]` token's
        // trailing trivia, which AppendAttributeList does not route. Emit it here so it
        // survives on its own line above the declaration.
        docList.Add(CommentVisitor.BuildBetween(attributeLists[^1].CloseBracketToken));
        return new DocConcat(docList);
    }

    private static void AppendAttributeList(List<Doc> docList, AttributeListSyntax attributeList)
    {
        var target = TargetPrefix(attributeList.Target);
        foreach (var attribute in attributeList.Attributes)
        {
            docList.Add(BuildAttribute(target, attribute));
            docList.Add(new DocLine(LineMode.Hard));
        }
    }

    private static DocConcat BuildAttribute(string target, AttributeSyntax attribute)
    {
        // The closing `]` glues to whatever the argument-list visitor emitted
        // (which itself ends with `)` glued to the last argument's line).
        var nameText = attribute.Name.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim();
        var docList = new List<Doc>(3) { new DocText($"[{target}{nameText}") };
        AppendAttributeArguments(docList, attribute.ArgumentList);
        docList.Add(new DocText("]"));
        return new DocConcat(docList);
    }

    private static void AppendAttributeArguments(List<Doc> docList, AttributeArgumentListSyntax? argumentList)
    {
        if (argumentList is null)
        {
            return;
        }
        docList.Add(ArgumentListVisitor.Build(argumentList));
    }

    private static string TargetPrefix(AttributeTargetSpecifierSyntax? target)
        => target is null ? "" : $"{target.Identifier.ValueText}: ";
}
