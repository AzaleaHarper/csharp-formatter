using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for an anonymous object creation: <c>new { Name = 1, Count = 2 }</c>.
/// The member list renders as an Allman brace block — <c>{</c> and <c>}</c> aligned
/// with the enclosing statement, members one level deeper — identical in shape to
/// object initializers (<see cref="InitializerVisitor"/>) and <c>with</c> expressions.
/// </summary>
/// <remarks>
/// Before this visitor an anonymous object fell through
/// <see cref="ExpressionVisitor"/>'s <c>NormalizeWhitespace</c> fallback, which
/// emitted a flat multi-line <see cref="DocText"/> — the renderer has no indent to
/// apply to embedded newlines, so the braces landed at column 0. Routing the
/// construct through Doc IR with a real <see cref="DocIndent"/> fixes the brace
/// indent, the same fix Task 24a applied to <see cref="WithExpressionVisitor"/>.
/// <para>
/// A member is an <see cref="AnonymousObjectMemberDeclaratorSyntax"/>: either a
/// named member (<c>Name = expr</c>, carrying a <see cref="NameEqualsSyntax"/>) or a
/// bare projection member (<c>expr</c>, e.g. <c>new { value }</c>). The trailing
/// comma after the last member is the author's choice (the trailing-comma rewriter
/// makes it unconditional); this visitor preserves what is present.
/// </para>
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
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "{"),
                new DocIndent(
                    1,
                    BuildMemberList(
                        anonymousObject)),
                new DocLine(
                    LineMode.Hard),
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
                    new DocLine(
                        LineMode.Hard));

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
        // #305 ruling 2026-08-28 (refined same day): anonymous-object
        // members follow the ARGUMENT rule — a value atom keeps
        // `Name = value` inline, anything deeper splits at `=`;
        // collection values keep `Name = [` inline with the block below.
        var doc
            = ExpressionVisitor
                .BuildBodyLevelInline(
                    member.Expression);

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

        if (ExpressionWrapping.IsValueAtom(member.Expression))
        {
            // The atom keeps `Name = value` on one line while the line fits, and otherwise
            // splits at `=` as a deeper value does, the atom kept whole (wrap to 80).
            DocConcat atom
                = new(
                    [
                        new DocText(
                            NormalizedText
                                .SafeNormalizedText(
                                    member.Expression)
                                .Trim()),
                        CommentVisitor
                            .OwnedTrailingCommentOfText(
                                member.Expression),
                    ]);

            return FlatWhileItFits
                .Build(
                    member,
                    new DocConcat(
                        [
                            name,
                            new DocText(
                                " = "),
                            atom
                        ]),
                    () => EqualsClauseDoc.BuildWrapped("=", name, atom));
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
