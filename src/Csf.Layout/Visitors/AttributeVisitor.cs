using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a declaration's attribute lists: one attribute per line in its own
/// bracket pair, the target (<c>assembly:</c>, <c>return:</c>) repeated on each (spec § 6).
/// </summary>
internal static class AttributeVisitor
{
    public static Doc Build(
        SyntaxList<AttributeListSyntax> attributeLists)
        => Build(
            attributeLists,
            includeFirstListLeadingComment: false);

    /// <summary>
    /// Builds the attribute lists. The first list's leading trivia is also the decorated
    /// member's, which the member visitor has already emitted; only the compilation-unit
    /// caller (<c>[assembly:]</c>), which has no member, passes
    /// <paramref name="includeFirstListLeadingComment"/> as <c>true</c>.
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
            var index = 0;
            index < attributeLists.Count;
            index++)
        {
            if (index > 0
                || includeFirstListLeadingComment)
            {
                docList
                    .Add(
                        CommentVisitor
                            .BuildLeading(
                                attributeLists[index]));
            }

            AppendAttributeList(
                attributeLists[index],
                docList);
        }

        // A comment between the last `]` and the declaration (`[Obsolete] /* note */ class C`)
        // sits in the `]` token's trailing trivia, which AppendAttributeList does not route.
        docList
            .Add(
                CommentVisitor
                    .BuildBetween(
                        attributeLists[^1]
                            .CloseBracketToken));

        // A comment or directive on its own line between the last list and the member sits
        // in the leading trivia of the member's first token after the lists. The
        // compilation-unit caller has no member: the next member's visitor emits that
        // token's trivia.
        if (!includeFirstListLeadingComment)
        {
            docList
                .Add(
                    CommentVisitor
                        .BuildLeading(
                            attributeLists[^1]
                                .GetLastToken()
                                .GetNextToken()));
        }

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
            var index = 0;
            index < attributes.Count;
            index++)
        {
            docList
                .Add(
                    BuildAttribute(
                        attributes[index],
                        target));

            // The `]` glues to the `)`, so a comment after the `)` follows the `]`.
            if (attributes[index]
                    .ArgumentList is { } argumentList)
            {
                docList
                    .Add(
                        CommentVisitor
                            .BuildSameLineTrailing(
                                argumentList
                                    .CloseParenToken));
            }

            if (index
                == attributes.Count - 1)
            {
                docList
                    .Add(
                        CommentVisitor
                            .BuildSameLineTrailing(
                                attributeList
                                    .CloseBracketToken));
            }

            docList
                .Add(
                    DocLine.Hard);
        }

        // The `]` glues to the `)`, so a comment on its own line before the `]` takes its
        // line after the list instead, keeping its order.
        docList
            .Add(
                CommentVisitor
                    .BuildLeading(
                        attributeList
                            .CloseBracketToken));
    }

    private static string TargetPrefix(
        AttributeTargetSpecifierSyntax? target)
        => target is null
            ? ""
            : $"{target
                .Identifier
                .IdentifierText()}: ";

    private static DocConcat BuildAttribute(
        AttributeSyntax attribute,
        string target)
    {
        var nameText
            = NormalizedText
                .FlatText(
                    attribute
                        .Name);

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
                ArgumentListVisitor
                    .Build(
                        argumentList));
    }
}
