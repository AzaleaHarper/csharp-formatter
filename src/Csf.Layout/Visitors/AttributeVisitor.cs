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
    public static Doc Build(
        SyntaxList<AttributeListSyntax> attributeLists)
        => Build(attributeLists, includeFirstListLeadingComment: false);

    /// <summary>
    /// Builds the attribute lists. When <paramref name="includeFirstListLeadingComment"/>
    /// is true the leading comment trivia of the FIRST list is emitted too — callers
    /// decorating a member pass <c>false</c> because the member visitor already routed
    /// that comment via <see cref="CommentVisitor.BuildLeading(SyntaxNode)"/>; the
    /// compilation-unit (<c>[assembly:]</c> / <c>[module:]</c>) caller has no member
    /// node and passes <c>true</c> so a file-header comment survives.
    /// </summary>
    public static Doc Build(
        SyntaxList<AttributeListSyntax> attributeLists,
        bool includeFirstListLeadingComment)
    {
        if (attributeLists.Count == 0)
        {
            return DocEmpty.Instance;
        }

        List<Doc> docList
            = new();

        for (
            var index
                = 0;
            index < attributeLists.Count;
            index++)
        {
            // A comment leading a list is parked in the list's leading trivia. The
            // first list's leading trivia is also the decorated member's leading
            // trivia, so it is skipped here unless the caller asks for it (no member
            // node); a comment leading a SUBSEQUENT list is only reachable here.
            if (index > 0
                || includeFirstListLeadingComment)
            {
                docList
                    .Add(
                        CommentVisitor.BuildLeading(
                            attributeLists[index]));
            }

            AppendAttributeList(
                attributeLists[index],
                docList);
        }

        // A comment stranded between the last attribute list's `]` and the decorated
        // type/member (`[Obsolete] /* note */ class C`) is parked in the `]` token's
        // trailing trivia, which AppendAttributeList does not route. Emit it here so it
        // survives on its own line above the declaration.
        docList
            .Add(
                CommentVisitor.BuildBetween(
                    attributeLists[^1]
                        .CloseBracketToken));

        return new DocConcat(
            docList);
    }

    private static void AppendAttributeList(
        AttributeListSyntax attributeList,
        List<Doc> docList)
    {
        var target
            = TargetPrefix(
                attributeList
                    .Target);

        var attributes
            = attributeList
                .Attributes;

        for (
            var index
                = 0;
            index < attributes.Count;
            index++)
        {
            docList
                .Add(
                    BuildAttribute(
                        attributes[index],
                        target));

            // A same-line comment after the list's `]` (`[InlineData("42")] // note`)
            // is parked in the CloseBracketToken's trailing trivia; route it through
            // CommentVisitor so it survives on the same line as the last attribute of
            // the list, before the hard break that ends the attribute line.
            if (index == attributes.Count - 1)
            {
                docList
                    .Add(
                        CommentVisitor.BuildSameLineTrailing(
                            attributeList
                                .CloseBracketToken));
            }

            docList
                .Add(
                    new DocLine(
                        LineMode.Hard));
        }
    }

    private static string TargetPrefix(
        AttributeTargetSpecifierSyntax? target)
        => target is null
            ? ""
            : $"{target
                .Identifier
                .ValueText}: ";

    private static DocConcat BuildAttribute(
        AttributeSyntax attribute,
        string target)
    {
        // The closing `]` glues to whatever the argument-list visitor emitted
        // (which itself ends with `)` glued to the last argument's line).
        var nameText
            = attribute
                .Name
                .WithoutTrivia()
                .NormalizeWhitespace()
                .ToFullString()
                .Trim();

        List<Doc> docList
            = new(
                3)
            {
                new DocText(
                    $"[{target}{nameText}")
            };

        AppendAttributeArguments(
            attribute
                .ArgumentList,
            docList);

        docList
            .Add(
                new DocText(
                    "]"));

        return new DocConcat(
            docList);
    }

    private static void AppendAttributeArguments(
        AttributeArgumentListSyntax? argumentList,
        List<Doc> docList)
    {
        if (argumentList is null)
        {
            return;
        }

        docList
            .Add(
                ArgumentListVisitor.Build(
                    argumentList));
    }
}
