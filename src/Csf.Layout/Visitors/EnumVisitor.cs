using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for an enum declaration. Spec § 4.5 (Allman braces around the
/// member block), § 4.6 (one enum member per line; trailing comma required even
/// on the final member). Empty enums collapse to <c>[modifiers] enum Name { }</c>
/// inline; non-empty enums chop with each member on its own line.
/// </summary>
/// <remarks>
/// Modifier order is preserved as authored (Plan 3 normalizes via Task 20). The
/// optional <c>: int</c> base type appears immediately after the identifier with
/// canonical spacing. Each member's optional <c>= value</c> initializer is
/// preserved via <c>NormalizeWhitespace</c>; member-level attributes render on
/// their own lines via <see cref="AttributeVisitor"/> per spec § 4.9.
/// <see cref="Build"/> emits a trailing hard line for top-level use;
/// <see cref="BuildAsMember"/> omits it for use as a nested-type member.
/// </remarks>
internal static class EnumVisitor
{
    public static Doc Build(
        EnumDeclarationSyntax @enum)
        => new DocConcat(
            [
                BuildAsMember(
                    @enum),
                new DocLine(
                    LineMode.Hard)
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
                        @enum.AttributeLists),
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
                        @enum.AttributeLists),
                new DocText(
                    HeaderText(
                        @enum)),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "{"),
                new DocIndent(
                    1,
                    BuildMemberList(
                        @enum.Members)),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "}"),
                TypeVisitor
                    .StraySemicolon(
                        @enum.SemicolonToken),
            ]);

    private static string HeaderText(
        EnumDeclarationSyntax @enum)
    {
        // Modifiers preserved in author order; Plan 3 normalizes.
        var modifiers
            = @enum.Modifiers.Count == 0
                ? ""
                : string
                    .Join(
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
            = @enum
                .BaseList is null
                ? ""
                : " "
                    + @enum
                        .BaseList
                        .WithoutTrivia()
                        .NormalizeSpacing()
                        .ToFullString()
                        .Trim();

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
                    new DocLine(
                        LineMode.Hard));

            docList
                .Add(
                    BuildMember(
                        members[index]));

            // A comment between the member and its comma (`A = 1 // note` with the comma on
            // the next line) is the member's own trailing trivia, and a `// note` after the
            // comma (`Missing, // note`) the SEPARATOR's: both go after the emitted `,`, the
            // member's first, as an argument list's do.
            docList
                .Add(
                    CommentVisitor
                        .SameLineTrailingComments(
                            members[index].GetLastToken()));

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
                        member.AttributeLists),
                MemberDoc(
                    member),
                new DocText(
                    ","),
            ]);

    /// <summary>
    /// The member's name and its <c>= value</c>, on one line while the line fits, as csf has
    /// always written it; otherwise the value goes on the next line one level in and is laid out
    /// as an initialized declaration's value is, so a long <c>A | B | C</c> chops (flat-island
    /// parity, spec § 4.3, 2026-12-13). A member holding a comment keeps its one line
    /// (<see cref="FlatWhileItFits"/>).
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

        return FlatWhileItFits
            .Build(
                code: member,
                flat: flat,
                wrapped: () =>
                    EqualsClauseDoc
                        .BuildWrapped(
                            "=",
                            new DocText(
                                member
                                    .Identifier
                                    .IdentifierText()),
                            ExpressionVisitor
                                .BuildBodyLevelInline(
                                    equalsValueClause.Value)));
    }

    private static string MemberBodyText(
        EnumMemberDeclarationSyntax member)
    {
        // Strip attribute lists from the rendered text — AttributeVisitor already
        // emitted them on their own lines. Identifier optionally followed by
        // `= value`; NormalizeWhitespace canonicalizes spacing around `=`.
        var enumMemberDeclarationSyntax
            = member
                .WithAttributeLists(
                    default)
                .WithoutTrivia();

        return NormalizedText
            .SafeNormalizedText(
                enumMemberDeclarationSyntax)
            .Trim();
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
