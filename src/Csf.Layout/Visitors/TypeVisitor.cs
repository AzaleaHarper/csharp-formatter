using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a type declaration: an empty type inline as <c>{ }</c> (spec § 5), one
/// blank line between members (spec § 8), the base list on its own line (spec § 3) and a
/// type-parameter list that fits or chops.
/// </summary>
internal static class TypeVisitor
{
    public static Doc Build(
        TypeDeclarationSyntax type)
        => new DocConcat(
            [
                BuildAsMember(
                    type),
                DocLine.Hard
            ]);

    /// <summary>
    /// <see cref="Build"/> without the trailing hard line, for a type that is a member of
    /// another: <see cref="BuildMemberList"/> places the lines between members, and one here
    /// would leave a blank line before the closing brace.
    /// </summary>
    public static Doc BuildAsMember(
        TypeDeclarationSyntax type)
    {
        if (IsBodylessType(
            type))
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
        // Roslyn marks an absent brace pair with SyntaxKind.None; IsMissing is the
        // parse-recovery case.
        => type
            .OpenBraceToken
            .IsKind(
                SyntaxKind.None);

    private static DocConcat BuildBodylessType(
        TypeDeclarationSyntax type)
        => new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        type),
                AttributeVisitor
                    .Build(
                        type
                            .AttributeLists),
                HeaderDoc(
                    type),
                BuildPositionalParameters(
                    type),
                BaseListVisitor
                    .Build(
                        type
                            .BaseList),
                ConstraintClauseVisitor
                    .Build(
                        type
                            .ConstraintClauses),
                new DocText(
                    ";"),
            ]);

    private static DocConcat BuildEmptyType(
        TypeDeclarationSyntax type)
    {
        // Comments in a member-less body sit in the close brace's leading trivia and need the
        // Allman form to survive; so does a header ending in a line comment, which would
        // swallow an inline `{ }`.
        if (BodyHasComments(
            type)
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
                        type
                            .AttributeLists),
                HeaderDoc(
                    type),
                BuildPositionalParameters(
                    type),
                BaseListVisitor
                    .Build(
                        type
                            .BaseList),
                ConstraintClauseVisitor
                    .Build(
                        type
                            .ConstraintClauses),
                new DocText(
                    " { }"),
                StraySemicolon(
                    type
                        .SemicolonToken),
            ]);
    }

    private static bool BodyHasComments(
        TypeDeclarationSyntax type)
        => CommentVisitor
            .HasLeadingCommentOrDirective(
                type
                    .CloseBraceToken)
            || CommentVisitor
                .HasLeadingCommentOrDirective(
                    type
                        .OpenBraceToken);

    private static DocConcat BuildEmptyTypeWithComments(
        TypeDeclarationSyntax type)
        => new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        type),
                AttributeVisitor
                    .Build(
                        type
                            .AttributeLists),
                HeaderDoc(
                    type),
                BuildPositionalParameters(
                    type),
                BaseListVisitor
                    .Build(
                        type
                            .BaseList),
                ConstraintClauseVisitor
                    .Build(
                        type
                            .ConstraintClauses),
                DocLine.Hard,
                CommentVisitor
                    .BuildLeading(
                        type
                            .OpenBraceToken),
                new DocText(
                    "{"),
                new DocIndent(
                    1,
                    CommentVisitor
                        .BuildLeadingAsPreceding(
                            type
                                .CloseBraceToken)),
                DocLine.Hard,
                new DocText(
                    "}"),
                StraySemicolon(
                    type
                        .SemicolonToken),
            ]);

    private static DocConcat BuildTypeWithMembers(
        TypeDeclarationSyntax type)
        // A pragma or comment between the header and `{`, or between the last member and `}`
        // (an `#endregion`), sits in the brace's leading trivia.
        => new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        type),
                AttributeVisitor
                    .Build(
                        type
                            .AttributeLists),
                HeaderDoc(
                    type),
                BuildPositionalParameters(
                    type),
                BaseListVisitor
                    .Build(
                        type
                            .BaseList),
                ConstraintClauseVisitor
                    .Build(
                        type
                            .ConstraintClauses),
                DocLine.Hard,
                CommentVisitor
                    .BuildLeading(
                        type
                            .OpenBraceToken),
                new DocText(
                    "{"),
                new DocIndent(
                    1,
                    BuildMemberList(
                        type
                            .Members)),
                DocLine.Hard,
                CommentVisitor
                    .BuildLeading(
                        type
                            .CloseBraceToken),
                new DocText(
                    "}"),
                StraySemicolon(
                    type
                        .SemicolonToken),
            ]);

    private static DocConcat HeaderDoc(
        TypeDeclarationSyntax type)
    {
        // Modifiers in tree order; ModifierOrderRewriter has already sorted them.
        var modifiers
            = type.Modifiers.Count == 0
                ? ""
                : string
                    .Join(
                        " ",
                        type
                            .Modifiers
                            .Select(
                                m => m
                                    .ValueText))
                    + """ """;

        var keyword
            = KeywordText(
                type);

        var name
            = type
                .Identifier
                .IdentifierText();

        // An extension block is nameless: `extension` hugs its `<T>(receiver)`.
        var head
            = type is ExtensionBlockDeclarationSyntax
                ? $"{modifiers}{keyword}"
                : $"{modifiers}{keyword} {name}";

        return new DocConcat(
            [
                new DocText(
                    head),
                TypeParameterVisitor
                    .Build(
                        type
                            .TypeParameterList),
            ]);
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
        // Plain `record Foo` leaves ClassOrStructKeyword a None-kind token.
        => type is RecordDeclarationSyntax record
            && !record
                .ClassOrStructKeyword
                .IsKind(
                    SyntaxKind.None);

    private static Doc BuildPositionalParameters(
        TypeDeclarationSyntax type)
        => type
            .ParameterList is null
            ? DocEmpty.Instance
            : ParameterListVisitor
                .Build(
                    type
                        .ParameterList);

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
        // One blank line between members (spec § 8).
        if (previous is not null)
        {
            docList
                .Add(
                    LayoutConstants.BlankLine());
        }

        docList
            .Add(
                DocLine.Hard);
    }

    private static Doc BuildMember(
        MemberDeclarationSyntax member)
        => member switch
        {
            BaseFieldDeclarationSyntax field => FieldVisitor
                .Build(
                    field),
            ConstructorDeclarationSyntax constructor => ConstructorVisitor
                .Build(
                    constructor),
            ConversionOperatorDeclarationSyntax conversionOperator => OperatorVisitor
                .Build(
                    conversionOperator),
            DelegateDeclarationSyntax @delegate => DelegateVisitor
                .BuildAsMember(
                    @delegate),
            DestructorDeclarationSyntax destructor => DestructorVisitor
                .Build(
                    destructor),
            EnumDeclarationSyntax @enum => EnumVisitor
                .BuildAsMember(
                    @enum),
            EventDeclarationSyntax @event => EventVisitor
                .Build(
                    @event),
            IndexerDeclarationSyntax indexer => IndexerVisitor
                .Build(
                    indexer),
            MethodDeclarationSyntax method => MethodVisitor
                .Build(
                    method),
            OperatorDeclarationSyntax @operator => OperatorVisitor
                .Build(
                    @operator),
            PropertyDeclarationSyntax property => PropertyVisitor
                .Build(
                    property),
            TypeDeclarationSyntax nestedType => BuildAsMember(
                nestedType),
            _ => throw new NotImplementedException(
                $"member kind {member.GetType().Name} is not supported"),
        };

    /// <summary>
    /// The <c>;</c> after a body's <c>}</c> (<c>record R { … };</c>):
    /// <see cref="Rewriters.RedundantEmptyStatementRewriter"/> removes it, and one that
    /// carries a comment or directive stays and renders here. Also used for an enum's and a
    /// block namespace's <c>}</c>.
    /// </summary>
    internal static Doc StraySemicolon(
        SyntaxToken semicolon)
        => semicolon
            .IsKind(
                SyntaxKind.SemicolonToken)
            && !semicolon
                .IsMissing
            ? new DocText(
                ";")
            : DocEmpty.Instance;
}
