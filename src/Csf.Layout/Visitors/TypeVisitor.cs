using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a type declaration. Empty types render inline as
/// <c>[modifiers] class Name { }</c> (spec § 4.5). Plan 2 / Task 6 added the
/// minimal expansion for types with method-only members; Tasks 7/8 added
/// properties and fields; Task 9 added constructors / destructors / events /
/// indexers / operators. Task 10 generalizes the dispatch and adds support for
/// nested types, positional records, and bodyless records.
/// </summary>
/// <remarks>
/// Inter-member blank lines: every pair of consecutive members is separated by
/// exactly one blank line, in every type kind (class / struct / record /
/// interface), so all members "breathe". No blank precedes the first member or
/// follows the last. Task 20 routes the inheritance list through
/// <see cref="BaseListVisitor"/> so it chops onto its own line per spec § 4.6;
/// type parameter lists still render inline via <c>NormalizeWhitespace</c> since
/// multi-line generic param lists are rare.
/// </remarks>
internal static class TypeVisitor
{
    public static Doc Build(
        TypeDeclarationSyntax type)
        => new DocConcat(
            [
                BuildAsMember(
                    type),
                new DocLine(
                    LineMode.Hard)
            ]);

    /// <summary>
    /// Variant of <see cref="Build"/> that does NOT emit the trailing hard line, for use
    /// when a type appears as a member of another type. The enclosing
    /// <see cref="BuildMemberList"/> places hard lines BETWEEN members; appending one
    /// here would produce a spurious blank line before the closing brace.
    /// </summary>
    public static Doc BuildAsMember(
        TypeDeclarationSyntax type)
    {
        if (IsBodylessType(type))
        {
            return BuildBodylessType(
                type);
        }

        if (type.Members.Count == 0)
        {
            return BuildEmptyType(
                type);
        }

        return BuildTypeWithMembers(
            type);
    }

    private static bool IsBodylessType(
        TypeDeclarationSyntax type)
        // Roslyn represents a missing brace pair via SyntaxKind.None (NOT IsMissing,
        // which is reserved for the parse-recovery "I expected this token" case). A
        // bodyless declaration has no braces and a semicolon terminator: positional
        // record, bodyless record, or C# 12 `class C;` / `struct C;`.
        => type
            .OpenBraceToken
            .IsKind(
                SyntaxKind.None);

    private static DocConcat BuildBodylessType(
        TypeDeclarationSyntax type)
        // A type with no braces and a trailing semicolon — positional bodyless record
        // (`record Point(int X, int Y);`), bodyless record with no params
        // (`record Foo;`), or C# 12 bodyless class/struct (`class C;`). Header + optional
        // params + base list + constraints + semicolon, no Allman block.
        => new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        type),
                AttributeVisitor
                    .Build(
                        type.AttributeLists),
                BuildBetweenAttributesAndKeyword(
                    type),
                new DocText(
                    HeaderText(
                        type)),
                BuildPositionalParameters(
                    type),
                BaseListVisitor
                    .Build(
                        type.BaseList),
                ConstraintClauseVisitor
                    .Build(
                        type.ConstraintClauses),
                new DocText(
                    ";"),
            ]);

    /// <summary>
    /// A comment stranded between a type's attribute lists and its keyword
    /// (<c>[Obsolete]\n// note\npublic class C</c>) is parked in the leading trivia
    /// of the type's first modifier/keyword token — <see cref="CommentVisitor.BuildLeading(SyntaxNode)"/>
    /// reads the first token of the WHOLE node (the attribute's <c>[</c>), so it
    /// never sees this comment. Route it here, after the attribute lists are emitted.
    /// </summary>
    private static Doc BuildBetweenAttributesAndKeyword(
        TypeDeclarationSyntax type)
    {
        if (type.AttributeLists.Count == 0)
        {
            return DocEmpty.Instance;
        }

        return CommentVisitor
            .BuildLeading(
                FirstKeywordOrModifierToken(
                    type));
    }

    private static SyntaxToken FirstKeywordOrModifierToken(
        TypeDeclarationSyntax type)
        => type.Modifiers.Count > 0
            ? type
                .Modifiers[0]
            : type
                .Keyword;

    private static string HeaderText(
        TypeDeclarationSyntax type)
    {
        // Modifiers: preserved in author order (Plan 3 normalizes).
        var modifiers
            = type.Modifiers.Count == 0
                ? ""
                : string.Join(" ", type.Modifiers.Select(m => m.ValueText)) + """ """;

        var keyword
            = KeywordText(
                type);

        var name
            = type
                .Identifier
                .ValueText;

        // TypeParameterList renders inline via the central renderer — typically fits.
        // Base list is owned by BaseListVisitor (Task 20) so it can chop onto its own
        // line(s).
        var typeParameters
            = TypeParameterVisitor
                .Render(
                    type.TypeParameterList);

        return $"{modifiers}{keyword} {name}{typeParameters}";
    }

    private static string KeywordText(
        TypeDeclarationSyntax type)
    {
        if (!HasExplicitRecordCategoryKeyword(
            type))
        {
            return type
                .Keyword
                .ValueText;
        }

        var recordDeclarationSyntax
            = (RecordDeclarationSyntax)type;

        return $"{recordDeclarationSyntax
            .Keyword
            .ValueText} {recordDeclarationSyntax
            .ClassOrStructKeyword
            .ValueText}";
    }

    private static bool HasExplicitRecordCategoryKeyword(
        TypeDeclarationSyntax type)
        // `record class Foo` / `record struct Foo` carry the second keyword on
        // RecordDeclarationSyntax.ClassOrStructKeyword; plain `record Foo` leaves it
        // as a None-kind token.
        => type is RecordDeclarationSyntax record
            && !record
                .ClassOrStructKeyword
                .IsKind(
                    SyntaxKind.None);

    private static Doc BuildPositionalParameters(
        TypeDeclarationSyntax type)
        // Records carry a positional parameter list; C# 12 added the same shape to
        // class / struct for primary constructors. `TypeDeclarationSyntax.ParameterList`
        // covers all of them — null when absent.
        => type
            .ParameterList is null
            ? DocEmpty.Instance
            : ParameterListVisitor
                .Build(
                    type.ParameterList);

    private static DocConcat BuildEmptyType(
        TypeDeclarationSyntax type)
    {
        // A member-less body that contains only comments parks them in the
        // CloseBraceToken's leading trivia. Render the Allman `{ … }` form so the
        // comments survive; a truly empty body keeps the inline `{ }` — unless the
        // header ends with a line comment (`: IBase // note`), which would swallow it.
        if (BodyHasComments(type)
            || CommentVisitor
                .EndsWithLineComment(
                    type
                        .OpenBraceToken
                        .GetPreviousToken()))
        {
            return BuildEmptyTypeWithComments(
                type);
        }

        return new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        type),
                AttributeVisitor
                    .Build(
                        type.AttributeLists),
                BuildBetweenAttributesAndKeyword(
                    type),
                new DocText(
                    HeaderText(
                        type)),
                BuildPositionalParameters(
                    type),
                BaseListVisitor
                    .Build(
                        type.BaseList),
                ConstraintClauseVisitor
                    .Build(
                        type.ConstraintClauses),
                new DocText(
                    " { }"),
            ]);
    }

    private static bool BodyHasComments(
        TypeDeclarationSyntax type)
        => CommentVisitor
            .BuildLeading(
                type.CloseBraceToken) is not DocEmpty
            || CommentVisitor
                .BuildLeading(
                    type.OpenBraceToken) is not DocEmpty;

    private static DocConcat BuildEmptyTypeWithComments(
        TypeDeclarationSyntax type)
        => new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        type),
                AttributeVisitor
                    .Build(
                        type.AttributeLists),
                BuildBetweenAttributesAndKeyword(
                    type),
                new DocText(
                    HeaderText(
                        type)),
                BuildPositionalParameters(
                    type),
                BaseListVisitor
                    .Build(
                        type.BaseList),
                ConstraintClauseVisitor
                    .Build(
                        type.ConstraintClauses),
                new DocLine(
                    LineMode.Hard),
                CommentVisitor
                    .BuildLeading(
                        type.OpenBraceToken),
                new DocText(
                    "{"),
                new DocIndent(
                    1,
                    CommentVisitor
                        .BuildLeadingAsPreceding(
                            type.CloseBraceToken)),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "}"),
            ]);

    private static DocConcat BuildTypeWithMembers(
        TypeDeclarationSyntax type)
        // Leading trivia of OpenBraceToken catches a pragma or comment stranded
        // between the type header and the opening `{` (e.g.
        // `class Foo : IBar\n#pragma warning restore CA1812\n{`).
        // Leading trivia of CloseBraceToken catches the same between the last
        // member and the closing `}` — e.g. `#endregion`.
        => new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        type),
                AttributeVisitor
                    .Build(
                        type.AttributeLists),
                BuildBetweenAttributesAndKeyword(
                    type),
                new DocText(
                    HeaderText(
                        type)),
                BuildPositionalParameters(
                    type),
                BaseListVisitor
                    .Build(
                        type.BaseList),
                ConstraintClauseVisitor
                    .Build(
                        type.ConstraintClauses),
                new DocLine(
                    LineMode.Hard),
                CommentVisitor
                    .BuildLeading(
                        type.OpenBraceToken),
                new DocText(
                    "{"),
                new DocIndent(
                    1,
                    BuildMemberList(
                        type.Members)),
                new DocLine(
                    LineMode.Hard),
                CommentVisitor
                    .BuildLeading(
                        type.CloseBraceToken),
                new DocText(
                    "}"),
            ]);

    private static DocConcat BuildMemberList(
        SyntaxList<MemberDeclarationSyntax> members)
    {
        List<Doc> docList
            = new(
                members.Count * 3);

        MemberDeclarationSyntax? memberDeclarationSyntax
            = null;

        foreach (var member in members)
        {
            AppendMemberSeparator(
                docList,
                memberDeclarationSyntax);

            docList
                .Add(
                    BuildMember(
                        member));

            memberDeclarationSyntax
                = member;
        }

        return new DocConcat(
            docList);
    }

    private static void AppendMemberSeparator(
        List<Doc> docList,
        MemberDeclarationSyntax? previous)
    {
        // Hard line BEFORE each member places it on its own line at the indent level
        // set by the enclosing DocIndent. Every pair of consecutive members is
        // separated by exactly one blank line so all members "breathe"; no blank
        // precedes the first member.
        if (previous is not null)
        {
            docList
                .Add(
                    LayoutConstants.BlankLine());
        }

        docList
            .Add(
                new DocLine(
                    LineMode.Hard));
    }

    private static Doc BuildMember(
        MemberDeclarationSyntax member)
        => member switch
        {
            BaseFieldDeclarationSyntax field =>
                FieldVisitor
                    .Build(
                        field),
            ConstructorDeclarationSyntax constructor =>
                ConstructorVisitor
                    .Build(
                        constructor),
            ConversionOperatorDeclarationSyntax conversionOperator =>
                OperatorVisitor
                    .Build(
                        conversionOperator),
            DelegateDeclarationSyntax @delegate =>
                DelegateVisitor
                    .BuildAsMember(
                        @delegate),
            DestructorDeclarationSyntax destructor =>
                DestructorVisitor
                    .Build(
                        destructor),
            EnumDeclarationSyntax @enum =>
                EnumVisitor
                    .BuildAsMember(
                        @enum),
            EventDeclarationSyntax @event =>
                EventVisitor
                    .Build(
                        @event),
            IndexerDeclarationSyntax indexer =>
                IndexerVisitor
                    .Build(
                        indexer),
            MethodDeclarationSyntax method =>
                MethodVisitor
                    .Build(
                        method),
            OperatorDeclarationSyntax @operator =>
                OperatorVisitor
                    .Build(
                        @operator),
            PropertyDeclarationSyntax property =>
                PropertyVisitor
                    .Build(
                        property),
            TypeDeclarationSyntax nestedType => BuildAsMember(
                nestedType),
            _ => throw new NotImplementedException($"member kind {member.GetType().Name} is Plan 3+ scope"),
        };
}
