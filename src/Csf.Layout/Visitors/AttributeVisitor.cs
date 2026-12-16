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
            var index = 0;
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
                        CommentVisitor
                            .BuildLeading(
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
                CommentVisitor
                    .BuildBetween(
                        attributeLists[^1].CloseBracketToken));

        // A comment or directive between the last list and the decorated member
        // (`[Obsolete]` / `#pragma warning restore CS0618` / `public int F;`) is parked in
        // the leading trivia of the member's first token after the lists. Emitted here for
        // every member kind; only types and methods routed it before, and a field, property,
        // constructor or accessor dropped it, failing the round-trip check. The
        // compilation-unit caller has no member to decorate: the next member's own visitor
        // emits that token's trivia there.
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
                attributeList.Target);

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

            // A same-line comment after the arguments' `)` (`Location.Source) // note`)
            // is parked in the CloseParenToken's trailing trivia. The `]` glues to the `)`,
            // so the comment follows the `]`, on the same line.
            if (attributes[index]
                    .ArgumentList is { } argumentList)
            {
                docList
                    .Add(
                        CommentVisitor
                            .BuildSameLineTrailing(
                                argumentList.CloseParenToken));
            }

            // A same-line comment after the list's `]` (`[InlineData("42")] // note`)
            // is parked in the CloseBracketToken's trailing trivia; route it through
            // CommentVisitor so it survives on the same line as the last attribute of
            // the list, before the hard break that ends the attribute line.
            if (index == attributes.Count - 1)
            {
                docList
                    .Add(
                        CommentVisitor
                            .BuildSameLineTrailing(
                                attributeList.CloseBracketToken));
            }

            docList
                .Add(
                    new DocLine(
                        LineMode.Hard));
        }

        // An own-line comment before the list's `]` (the arguments' `)` on one line, the
        // comment on the next, the `]` below it) is parked in the CloseBracketToken's
        // leading trivia. The `]` glues to the `)`, so the comment takes its own line
        // after the list, keeping its order. Dropped, it failed the round-trip check.
        docList
            .Add(
                CommentVisitor
                    .BuildLeading(
                        attributeList.CloseBracketToken));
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
        // The closing `]` glues to whatever the argument-list visitor emitted
        // (which itself ends with `)` glued to the last argument's line).
        var nameText
            = attribute
                .Name
                .WithoutTrivia()
                .NormalizeSpacing()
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
            attribute.ArgumentList,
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
