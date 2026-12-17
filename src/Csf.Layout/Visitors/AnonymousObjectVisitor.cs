using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for an anonymous object creation, <c>new { Name = 1, Count = 2 }</c>,
/// as an Allman brace block in the shape of an object initializer (spec § 3).
/// </summary>
/// <remarks>
/// The trailing comma is preserved as written; the trailing-comma rewriter has already
/// made it unconditional.
/// </remarks>
internal static class AnonymousObjectVisitor
{
    public static Doc Build(
        AnonymousObjectCreationExpressionSyntax anonymousObject)
    {
        if (anonymousObject.Initializers.Count == 0)
        {
            return new DocText(
                "new { }");
        }

        return new DocConcat(
            [
                new DocText(
                    "new"),
                DocLine.Hard,
                new DocText(
                    "{"),
                new DocIndent(
                    1,
                    BuildMemberList(
                        anonymousObject)),
                DocLine.Hard,
                new DocText(
                    "}"),
            ]);
    }

    private static DocConcat BuildMemberList(
        AnonymousObjectCreationExpressionSyntax anonymousObject)
    {
        var members
            = anonymousObject
                .Initializers;

        var hasTrailingComma
            = members
                .HasTrailingComma();

        List<Doc> docList
            = new(
                members.Count * 3);

        for (
            var index = 0;
            index < members.Count;
            index++)
        {
            var isLast
                = index
                    == members.Count - 1;

            docList
                .Add(
                    DocLine.Hard);

            docList
                .Add(
                    BuildMember(
                        members[index]));

            if (!isLast
                || hasTrailingComma)
            {
                docList
                    .Add(
                        new DocText(
                            ","));
            }
        }

        return new DocConcat(
            docList);
    }

    private static Doc BuildMember(
        AnonymousObjectMemberDeclaratorSyntax member)
    {
        // Members follow the initializer rule: an atom value keeps `Name = value` on one
        // line, anything deeper splits at `=`, a collection keeps `Name = [` on one line
        // (spec § 3).
        var doc
            = Atoms
                .IsAtom(
                    member
                        .Expression)
                ? Atoms
                    .Text(
                        member
                            .Expression)
                : ExpressionVisitor
                    .Build(
                        member
                            .Expression);

        if (member
                .NameEquals is null)
        {
            return doc;
        }

        DocText name
            = new(
                member
                    .NameEquals
                    .Name
                    .Identifier
                    .Text);

        if (Atoms
            .IsAtom(
                member
                    .Expression))
        {
            return EqualsClauseDoc
                .BuildInline(
                    "=",
                    name,
                    doc);
        }

        if (member
                .Expression is CollectionExpressionSyntax
            {
                Elements.Count: > 0
            } collectionExpression)
        {
            return EqualsClauseDoc
                .BuildInline(
                    "=",
                    name,
                    CollectionExpressionVisitor
                        .BuildBlock(
                            collectionExpression));
        }

        return EqualsClauseDoc
            .BuildWrapped(
                "=",
                name,
                doc);
    }
}
