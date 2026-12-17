using Csf.Domain;
using Microsoft.CodeAnalysis;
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
                BuildAsMember(
                    @enum),
                DocLine.Hard
            ]);

    public static Doc BuildAsMember(
        EnumDeclarationSyntax @enum)
    {
        if (@enum.Members.Count == 0)
        {
            return BuildEmptyEnum(
                @enum);
        }

        return BuildEnumWithMembers(
            @enum);
    }

    private static DocConcat BuildEmptyEnum(
        EnumDeclarationSyntax @enum)
        => new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        @enum),
                AttributeVisitor
                    .Build(
                        @enum
                            .AttributeLists),
                new DocText(
                    $"{HeaderText(
                        @enum)} {{ }}"),
            ]);

    private static DocConcat BuildEnumWithMembers(
        EnumDeclarationSyntax @enum)
        => new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        @enum),
                AttributeVisitor
                    .Build(
                        @enum
                            .AttributeLists),
                new DocText(
                    HeaderText(
                        @enum)),
                DocLine.Hard,
                new DocText(
                    "{"),
                new DocIndent(
                    1,
                    BuildMemberList(
                        @enum
                            .Members)),
                DocLine.Hard,
                new DocText(
                    "}"),
                TypeVisitor
                    .StraySemicolon(
                        @enum
                            .SemicolonToken),
            ]);

    private static string HeaderText(
        EnumDeclarationSyntax @enum)
    {
        var modifiers
            = @enum.Modifiers.Count == 0
                ? ""
                : string
                    .Join(
                        " ",
                        @enum
                            .Modifiers
                            .Select(
                                m => m
                                    .ValueText))
                    + """ """;

        var identifier
            = @enum
                .Identifier
                .IdentifierText();

        var baseList
            = @enum
                .BaseList is null
                ? ""
                : " " + NormalizedText.FlatText(@enum.BaseList);

        return $"{modifiers}enum {identifier}{baseList}";
    }

    private static DocConcat BuildMemberList(
        SeparatedSyntaxList<EnumMemberDeclarationSyntax> members)
    {
        List<Doc> docList
            = new(
                members.Count * 3);

        for (
            var index = 0;
            index < members.Count;
            index++)
        {
            docList
                .Add(
                    DocLine.Hard);

            docList
                .Add(
                    BuildMember(
                        members[index]));

            // A comment between the member and its comma is the member's trailing trivia;
            // one after the comma is the separator's. Both go after the emitted `,`, the
            // member's first.
            docList
                .Add(
                    CommentVisitor
                        .SameLineTrailingComments(
                            members[index]
                                .GetLastToken()));

            docList
                .Add(
                    TrailingSeparatorComment(
                        index,
                        members));
        }

        return new DocConcat(
            docList);
    }

    private static DocConcat BuildMember(
        EnumMemberDeclarationSyntax member)
        => new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        member),
                AttributeVisitor
                    .Build(
                        member
                            .AttributeLists),
                MemberDoc(
                    member),
                new DocText(
                    ","),
            ]);

    /// <summary>
    /// Keeps the member and its <c>= value</c> on one line while the line fits; otherwise
    /// the value goes on the next line one level in and chops as an initialized
    /// declaration's value does (spec § 3). A member holding a comment keeps its one line.
    /// </summary>
    private static Doc MemberDoc(
        EnumMemberDeclarationSyntax member)
    {
        DocText flat
            = new(
                MemberBodyText(
                    member));

        if (member
                .EqualsValue is not { } equalsValueClause)
        {
            return flat;
        }

        // An atom value stays beside `=` as an initializer member's does; a deeper value
        // splits at `=` as a declaration does (spec § 3). A member holding a comment keeps its
        // one line (exception 8).
        if (!CanRebuild
            .FromParts(
                member))
        {
            return flat;
        }

        DocText name
            = new(
                member
                    .Identifier
                    .IdentifierText());

        return Atoms
            .IsAtom(
                equalsValueClause
                    .Value)
            ? EqualsClauseDoc
                .BuildInline(
                    "=",
                    equalsValueClause
                        .EqualsToken,
                    name,
                    Atoms
                        .Text(
                            equalsValueClause
                                .Value),
                    equalsValueClause
                        .Value)
            : EqualsClauseDoc
                .BuildWrapped(
                    DocEmpty.Instance,
                    "=",
                    equalsValueClause
                        .EqualsToken,
                    name,
                    ExpressionVisitor
                        .Build(
                            equalsValueClause
                                .Value),
                    equalsValueClause
                        .Value);
    }

    private static string MemberBodyText(
        EnumMemberDeclarationSyntax member)
    {
        // AttributeVisitor has already emitted the attribute lists on their own lines.
        var enumMemberDeclarationSyntax
            = member
                .WithAttributeLists(
                    default)
                .WithoutTrivia();

        return NormalizedText
            .SafeFlatText(
                enumMemberDeclarationSyntax);
    }

    private static Doc TrailingSeparatorComment(
        int index,
        SeparatedSyntaxList<EnumMemberDeclarationSyntax> members)
    {
        if (index >= members.SeparatorCount)
        {
            return DocEmpty.Instance;
        }

        return CommentVisitor
            .BuildTrailing(
                members
                    .GetSeparator(
                        index));
    }
}
