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
        if (anonymousObject
            .Initializers
            .Count
            == 0)
        {
            return new DocText("new { }");
        }

        return new DocConcat(
            [
                new DocText("new"),
                DocLine.Hard,
                new DocText("{"),
                new DocIndent(
                    1,
                    BuildMemberList(anonymousObject)),
                DocLine.Hard,
                new DocText("}"),
            ]);
    }

    private static DocConcat BuildMemberList(
        AnonymousObjectCreationExpressionSyntax anonymousObject)
    {
        var members
            = anonymousObject.Initializers;

        var hasTrailingComma
            = members.HasTrailingComma();

        List<Doc> docList
            = new(
                members.Count * 3);

        for (var index = 0;
             index < members.Count;
             index++)
        {
            var isLast
                = index
                == members.Count - 1;

            docList.Add(DocLine.Hard);

            docList.Add(
                BuildMember(members[index]));

            if (!isLast || hasTrailingComma)
            {
                docList.Add(
                    new DocText(","));
            }
        }

        return new DocConcat(docList);
    }

    private static Doc BuildMember(
        AnonymousObjectMemberDeclaratorSyntax member)
    {
        // Members follow the initializer rule: an atom value keeps `Name = value` on one
        // line while it fits in 80 columns; past it, and for anything deeper, the value
        // splits at `=` (spec § 3).
        if (member.NameEquals is null)
        {
            return Atoms.IsAtom(member.Expression)
                ? Atoms.Text(member.Expression)
                : ExpressionVisitor.Build(member.Expression);
        }

        DocText name
            = new(
                member
                    .NameEquals
                    .Name
                    .Identifier
                    .Text);

        var wrapped
            = EqualsClauseDoc.BuildWrapped(
                "=",
                name,
                member.Expression is CollectionExpressionSyntax
                {
                    Elements.Count: > 0,
                } collection
                    ? CollectionExpressionVisitor.BuildBlock(collection)
                    : ExpressionVisitor.BuildOnContinuationLine(
                        member.Expression));

        if (!Atoms.IsAtom(member.Expression))
        {
            return wrapped;
        }

        var joined
            = EqualsClauseDoc.BuildInline(
                "=",
                name,
                Atoms.Text(member.Expression));

        return AtomJoin.BesideOperatorWhileItFits(
            joined,
            asAnyOther: wrapped,
            operatorToken: member
                .NameEquals
                .EqualsToken,
            value: member.Expression);
    }
}
