using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for an enum declaration: Allman braces (spec § 5), one member
/// per line with a trailing comma after the last (spec § 6); an empty enum stays
/// inline as <c>{ }</c>.
/// </summary>
internal static class EnumVisitor
{
    /// <summary>
    /// Builds a top-level enum, with the trailing hard line that
    /// <see cref="BuildAsMember"/> leaves to the enclosing type.
    /// </summary>
    public static Doc Build(
        EnumDeclarationSyntax @enum)
        => new DocConcat(
            [
                BuildAsMember(@enum),
                DocLine.Hard,
            ]);

    public static Doc BuildAsMember(
        EnumDeclarationSyntax @enum)
    {
        if (@enum
            .Members
            .Count
            == 0)
        {
            return BuildEmptyEnum(@enum);
        }

        return BuildEnumWithMembers(@enum);
    }

    private static DocConcat BuildEmptyEnum(
        EnumDeclarationSyntax @enum)
        => new DocConcat(
            [
                CommentVisitor.BuildLeading(@enum),
                AttributeVisitor.Build(@enum.AttributeLists),
                // `enum E;` has no braces at all.
                new DocText(
                    @enum
                        .OpenBraceToken
                        .IsKind(SyntaxKind.None)
                        ? HeaderText(@enum)
                        : $"{HeaderText(@enum)} {{ }}"),
                TypeVisitor.StraySemicolon(@enum.SemicolonToken),
                CommentVisitor.BuildTrailing(@enum),
            ]);

    private static DocConcat BuildEnumWithMembers(
        EnumDeclarationSyntax @enum)
        => new DocConcat(
            [
                CommentVisitor.BuildLeading(@enum),
                AttributeVisitor.Build(@enum.AttributeLists),
                new DocText(
                    HeaderText(@enum)),
                // The comments at the end of the header's line, of the `{` line and of the
                // `}` line stay there (spec § 6).
                CommentVisitor.BuildSameLineTrailing(
                    @enum
                        .OpenBraceToken
                        .GetPreviousToken()),
                DocLine.Hard,
                new DocText("{"),
                CommentVisitor.BuildSameLineTrailing(@enum.OpenBraceToken),
                new DocIndent(
                    1,
                    BuildMemberList(@enum.Members)),
                DocLine.Hard,
                new DocText("}"),
                TypeVisitor.StraySemicolon(@enum.SemicolonToken),
                CommentVisitor.BuildTrailing(@enum),
            ]);

    private static string HeaderText(
        EnumDeclarationSyntax @enum)
    {
        var modifiers
            = @enum
                .Modifiers
                .Count
            == 0
            ? ""
            : string.Join(
                " ",
                @enum
                    .Modifiers
                    .Select(m => m.ValueText))
                + """ """;

        var identifier
            = @enum
                .Identifier
                .IdentifierText();

        var baseList
            = @enum.BaseList is null
            ? ""
            : " "
                + NormalizedText.FlatText(@enum.BaseList);

        return $"{modifiers}enum {identifier}{baseList}";
    }

    private static DocConcat BuildMemberList(
        SeparatedSyntaxList<EnumMemberDeclarationSyntax> members)
    {
        List<Doc> docList
            = new(
                members.Count * 3);

        for (var index = 0;
             index < members.Count;
             index++)
        {
            docList.Add(DocLine.Hard);

            docList.Add(
                BuildMember(
                    index < members.SeparatorCount,
                    members[index]));

            // A comment between the member and its comma is the member's trailing trivia;
            // one after the comma is the separator's. Both go after the emitted `,`, the
            // member's first.
            docList.Add(
                CommentVisitor.SameLineTrailingComments(
                    members[index].GetLastToken()));

            docList.Add(
                TrailingSeparatorComment(
                    index,
                    members));
        }

        return new DocConcat(docList);
    }

    // The last member has its comma from the rewriters; a layout without them adds no token.
    private static DocConcat BuildMember(
        bool hasSeparator,
        EnumMemberDeclarationSyntax member)
        => new DocConcat(
            [
                CommentVisitor.BuildLeading(member),
                AttributeVisitor.Build(member.AttributeLists),
                MemberDoc(member),
                hasSeparator
                    ? new DocText(",")
                    : DocEmpty.Instance,
            ]);

    /// <summary>
    /// An atom value stays beside <c>=</c> as an initializer member's does; any other value
    /// splits at <c>=</c> as a declaration's does (spec § 3). A member holding a comment
    /// keeps its one-line text (spec § 3, exception 7).
    /// </summary>
    private static Doc MemberDoc(
        EnumMemberDeclarationSyntax member)
    {
        DocText flat
            = new(
                MemberBodyText(member));

        if (member.EqualsValue is not { } equalsValueClause)
        {
            return flat;
        }

        if (!CanRebuild.FromParts(member))
        {
            return flat;
        }

        DocText name
            = new(
                member
                    .Identifier
                    .IdentifierText());

        var wrapped
            = EqualsClauseDoc.BuildWrapped(
                DocEmpty.Instance,
                "=",
                equalsValueClause.EqualsToken,
                name,
                ExpressionVisitor.BuildValueAfter(
                    equalsValueClause.EqualsToken,
                    equalsValueClause.Value),
                equalsValueClause.Value);

        if (!Atoms.IsAtom(equalsValueClause.Value))
        {
            return wrapped;
        }

        // An atom value stays beside `=` while the member's line fits in 80 columns, and
        // past it splits after `=` as any other value does (spec § 3).
        var joined
            = EqualsClauseDoc.BuildInline(
                "=",
                equalsValueClause.EqualsToken,
                name,
                Atoms.Text(equalsValueClause.Value),
                equalsValueClause.Value);

        return AtomJoin.BesideOperatorWhileItFits(
            joined,
            asAnyOther: wrapped,
            operatorToken: equalsValueClause.EqualsToken,
            value: equalsValueClause.Value);
    }

    private static string MemberBodyText(
        EnumMemberDeclarationSyntax member)
    {
        // AttributeVisitor has already emitted the attribute lists on their own lines.
        var enumMemberDeclarationSyntax
            = member
                .WithAttributeLists(default)
                .WithoutTrivia();

        return NormalizedText.SafeFlatText(enumMemberDeclarationSyntax);
    }

    private static Doc TrailingSeparatorComment(
        int index,
        SeparatedSyntaxList<EnumMemberDeclarationSyntax> members)
    {
        if (index >= members.SeparatorCount)
        {
            return DocEmpty.Instance;
        }

        return CommentVisitor.BuildTrailing(
            members.GetSeparator(index));
    }
}
