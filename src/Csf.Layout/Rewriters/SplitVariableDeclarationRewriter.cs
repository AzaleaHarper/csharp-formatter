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
    private static bool IsMultiVariable(
        VariableDeclarationSyntax declaration)
        => declaration.Variables.Count > 1;

    private static bool IsMultiVariableLocal(
        StatementSyntax statement)
        => statement is LocalDeclarationStatementSyntax local
            && IsMultiVariable(
                local
                    .Declaration);

    private static bool IsMultiVariableMember(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field => IsMultiVariable(
                field
                    .Declaration),
            EventFieldDeclarationSyntax eventField => IsMultiVariable(
                eventField
                    .Declaration),
            _ => false,
        };

    // One-variable declaration carrying a single chosen variable. The leading/
    // trailing trivia of the original declaration is reused so the split set
    // occupies exactly the original's vertical space; the layout engine then
    // re-spaces each statement.
    private static VariableDeclarationSyntax SingleVariable(
        VariableDeclarationSyntax declaration,
        VariableDeclaratorSyntax variable)
        => declaration
            .WithVariables(
                SyntaxFactory.SingletonSeparatedList(
                    variable));

    private static IEnumerable<MemberDeclarationSyntax> SplitMember(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field when IsMultiVariable(field.Declaration) =>
                field
                    .Declaration
                    .Variables
                    .Select(
                        variable =>
                            (MemberDeclarationSyntax)field
                                .WithDeclaration(
                                    SingleVariable(
                                        field
                                            .Declaration,
                                        variable))),
            EventFieldDeclarationSyntax eventField when IsMultiVariable(eventField.Declaration) =>
                eventField
                    .Declaration
                    .Variables
                    .Select(
                        variable =>
                            (MemberDeclarationSyntax)eventField
                                .WithDeclaration(
                                    SingleVariable(
                                        eventField
                                            .Declaration,
                                        variable))),
            _ => [
                member
            ],
        };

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
                members
                    .Count);

        foreach (MemberDeclarationSyntax member in members)
        {
            result
                .AddRange(
                    SplitMember(
                        member));
        }

        return SyntaxFactory.List(
            result);
    }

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

        return local
            .Declaration
            .Variables
            .Select(
                variable =>
                    (StatementSyntax)local
                        .WithDeclaration(
                            SingleVariable(
                                local
                                    .Declaration,
                                variable)));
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
                statements
                    .Count);

        foreach (StatementSyntax statement in statements)
        {
            result
                .AddRange(
                    SplitStatement(
                        statement));
        }

        return SyntaxFactory.List(
            result);
    }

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
                    node
                        .Statements));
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
                    node
                        .Members));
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
                    node
                        .Members));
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
                    node
                        .Members));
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
                    node
                        .Members));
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
                    node
                        .Statements));
    }
}
