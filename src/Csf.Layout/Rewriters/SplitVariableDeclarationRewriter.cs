using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Splits a declaration that declares more than one variable in one statement into
/// one declaration per variable, preserving source order (spec § 4.x — "one variable
/// per declaration"). Covers <see cref="LocalDeclarationStatementSyntax"/> (split into
/// multiple statements in the enclosing statement list), <see cref="FieldDeclarationSyntax"/>
/// and <see cref="EventFieldDeclarationSyntax"/> (split into multiple members in the
/// enclosing type). Each split keeps the original's attribute lists, modifiers, and
/// type; each variable keeps its own initializer. A single-variable declaration is
/// untouched.
/// <para>
/// This must run before later passes and the renderer so they observe single-variable
/// declarations. The follow-on newline-before-<c>=</c> rule for declarations then
/// applies to each split declaration independently. The round-trip check compares
/// against the rewritten tree, so splitting in the tree is round-trip-safe.
/// </para>
/// </summary>
public sealed class SplitVariableDeclarationRewriter
    : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitBlock(
        BlockSyntax node)
    {
        node
            = (BlockSyntax)base
                .VisitBlock(
                    node)!;

        return node
            .WithStatements(
                SplitStatements(
                    node.Statements));
    }

    public override SyntaxNode? VisitClassDeclaration(
        ClassDeclarationSyntax node)
    {
        node
            = (ClassDeclarationSyntax)base
                .VisitClassDeclaration(
                    node)!;

        return node
            .WithMembers(
                SplitMembers(
                    node.Members));
    }

    public override SyntaxNode? VisitInterfaceDeclaration(
        InterfaceDeclarationSyntax node)
    {
        node
            = (InterfaceDeclarationSyntax)base
                .VisitInterfaceDeclaration(
                    node)!;

        return node
            .WithMembers(
                SplitMembers(
                    node.Members));
    }

    public override SyntaxNode? VisitRecordDeclaration(
        RecordDeclarationSyntax node)
    {
        node
            = (RecordDeclarationSyntax)base
                .VisitRecordDeclaration(
                    node)!;

        return node
            .WithMembers(
                SplitMembers(
                    node.Members));
    }

    public override SyntaxNode? VisitStructDeclaration(
        StructDeclarationSyntax node)
    {
        node
            = (StructDeclarationSyntax)base
                .VisitStructDeclaration(
                    node)!;

        return node
            .WithMembers(
                SplitMembers(
                    node.Members));
    }

    public override SyntaxNode? VisitSwitchSection(
        SwitchSectionSyntax node)
    {
        node
            = (SwitchSectionSyntax)base
                .VisitSwitchSection(
                    node)!;

        return node
            .WithStatements(
                SplitStatements(
                    node.Statements));
    }

    private static SyntaxList<StatementSyntax> SplitStatements(
        SyntaxList<StatementSyntax> statements)
    {
        if (!statements
            .Any(
                IsMultiVariableLocal))
        {
            return statements;
        }

        List<StatementSyntax> result
            = new(
                statements.Count);

        foreach (StatementSyntax statement in statements)
        {
            result
                .AddRange(
                    SplitStatement(
                        statement));
        }

        return SyntaxFactory
            .List(
                result);
    }

    private static bool IsMultiVariableLocal(
        StatementSyntax statement)
        => statement is LocalDeclarationStatementSyntax local
            && IsMultiVariable(
                local.Declaration);

    private static IEnumerable<StatementSyntax> SplitStatement(
        StatementSyntax statement)
    {
        if (statement is not LocalDeclarationStatementSyntax local
            || !IsMultiVariable(local.Declaration))
        {
            return [
                statement
            ];
        }

        return SplitKeepingComments(
            static local => local.Declaration,
            local,
            static (local, declaration, semicolon) =>
                local
                    .WithDeclaration(
                        declaration)
                    .WithSemicolonToken(
                        semicolon),
            static local => local.SemicolonToken);
    }

    public override SyntaxNode? VisitUnionDeclaration(
        UnionDeclarationSyntax node)
    {
        node
            = (UnionDeclarationSyntax)base
                .VisitUnionDeclaration(
                    node)!;

        return node
            .WithMembers(
                SplitMembers(
                    node.Members));
    }

    private static SyntaxList<MemberDeclarationSyntax> SplitMembers(
        SyntaxList<MemberDeclarationSyntax> members)
    {
        if (!members
            .Any(
                IsMultiVariableMember))
        {
            return members;
        }

        List<MemberDeclarationSyntax> result
            = new(
                members.Count);

        foreach (MemberDeclarationSyntax member in members)
        {
            result
                .AddRange(
                    SplitMember(
                        member));
        }

        return SyntaxFactory
            .List(
                result);
    }

    private static bool IsMultiVariableMember(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field => IsMultiVariable(
                field.Declaration),
            EventFieldDeclarationSyntax eventField => IsMultiVariable(
                eventField.Declaration),
            _ => false,
        };

    private static IEnumerable<MemberDeclarationSyntax> SplitMember(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field
                when IsMultiVariable(field.Declaration) => SplitKeepingComments(
                    static field => field.Declaration,
                    field,
                    static (field, declaration, semicolon) =>
                        field
                            .WithDeclaration(
                                declaration)
                            .WithSemicolonToken(
                                semicolon),
                    static field => field.SemicolonToken),
            EventFieldDeclarationSyntax eventField
                when IsMultiVariable(eventField.Declaration) =>
                    SplitKeepingComments(
                        static eventField => eventField.Declaration,
                        eventField,
                        static (eventField, declaration, semicolon) =>
                            eventField
                                .WithDeclaration(
                                    declaration)
                                .WithSemicolonToken(
                                    semicolon),
                        static eventField => eventField.SemicolonToken),
            _ => [
                member
            ],
        };

    private static bool IsMultiVariable(
        VariableDeclarationSyntax declaration)
        => declaration.Variables.Count > 1;

    /// <summary>
    /// One declaration per variable, each comment kept once and in order (none dropped,
    /// none copied): the first piece keeps everything above the declaration (a doc comment,
    /// a <c>// note</c>) and the comments in its attributes, modifiers and type; the last
    /// keeps the original <c>;</c> with the comment after it; a comment ending the line
    /// after a comma (<c>a = 1, // note</c>) follows that piece's <c>;</c>; and a comment
    /// before a later variable (an inline <c>/* label */</c> after the comma, or one on its
    /// own line) goes above that piece. See <see cref="SplitTrivia"/>.
    /// </summary>
    private static IEnumerable<T> SplitKeepingComments<T>(
        Func<T, VariableDeclarationSyntax> declarationOf,
        T owner,
        Func<T, VariableDeclarationSyntax, SyntaxToken, T> rebuild,
        Func<T, SyntaxToken> semicolonOf)
        where T : SyntaxNode
    {
        var declaration
            = declarationOf(
                owner);

        var variables
            = declaration
                .Variables;

        var lastIndex
            = variables.Count - 1;

        // The later pieces repeat the attributes, modifiers and type: without their
        // comments, which stay on the first piece.
        var prefixEnd
            = variables[0]
                .SpanStart;

        var bareOwner
            = owner
                .ReplaceTokens(
                    owner
                        .DescendantTokens()
                        .Where(
                            token =>
                                token.Span.End <= prefixEnd),
                    static (_, token) => SplitTrivia.WithoutComments(token));

        for (
            var index = 0;
            index <= lastIndex;
            index++)
        {
            var semicolon
                = index == lastIndex
                    ? semicolonOf(
                        owner)
                    : SyntaxFactory
                        .Token(
                            SyntaxKind.SemicolonToken)
                        .WithTrailingTrivia(
                            SplitTrivia
                                .After(
                                    variables
                                        .GetSeparator(
                                            index)));

            if (index == 0)
            {
                var first
                    = declaration
                        .WithVariables(
                            SyntaxFactory
                                .SingletonSeparatedList(
                                    variables[0]));

                yield return rebuild(owner, first, semicolon);

                continue;
            }

            var variable
                = variables[index];

            var single
                = declarationOf(
                    bareOwner)
                    .WithVariables(
                        SyntaxFactory
                            .SingletonSeparatedList(
                                variable
                                    .WithLeadingTrivia(
                                        SyntaxTriviaList.Empty)));

            var leading
                = SplitTrivia
                    .Before(
                        variable,
                        variables
                            .GetSeparator(
                                index - 1));

            var piece
                = rebuild(
                    bareOwner,
                    single,
                    semicolon)
                    .WithLeadingTrivia(
                        leading);

            yield return piece;
        }
    }
}
