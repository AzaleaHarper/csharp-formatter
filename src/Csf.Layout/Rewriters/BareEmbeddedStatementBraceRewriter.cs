using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Wraps the bare embedded statement of every <c>if</c>, <c>else</c>, loop, <c>lock</c>,
/// <c>fixed</c> and <c>using</c> statement in a <see cref="BlockSyntax"/> (spec § 5).
/// </summary>
/// <remarks>
/// Bracing cannot change scope: a bare embedded statement may not be a local declaration.
/// An <c>else</c> whose statement is an <c>if</c>, and a <c>using</c> whose statement is a
/// <c>using</c>, are left alone so the chains stay chains; the recursion still braces a bare
/// body at the end of either chain.
/// </remarks>
public sealed class BareEmbeddedStatementBraceRewriter
    : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitDoStatement(
        DoStatementSyntax node)
    {
        node
            = (DoStatementSyntax)base
                .VisitDoStatement(
                    node)!;

        return node
            .WithStatement(
                Brace(
                    node
                        .Statement));
    }

    public override SyntaxNode? VisitElseClause(
        ElseClauseSyntax node)
    {
        node
            = (ElseClauseSyntax)base
                .VisitElseClause(
                    node)!;

        if (node.Statement is IfStatementSyntax)
        {
            return node;
        }

        return node
            .WithStatement(
                Brace(
                    node
                        .Statement));
    }

    public override SyntaxNode? VisitFixedStatement(
        FixedStatementSyntax node)
    {
        node
            = (FixedStatementSyntax)base
                .VisitFixedStatement(
                    node)!;

        return node
            .WithStatement(
                Brace(
                    node
                        .Statement));
    }

    public override SyntaxNode? VisitForEachStatement(
        ForEachStatementSyntax node)
    {
        node
            = (ForEachStatementSyntax)base
                .VisitForEachStatement(
                    node)!;

        return node
            .WithStatement(
                Brace(
                    node
                        .Statement));
    }

    public override SyntaxNode? VisitForEachVariableStatement(
        ForEachVariableStatementSyntax node)
    {
        node
            = (ForEachVariableStatementSyntax)base
                .VisitForEachVariableStatement(
                    node)!;

        return node
            .WithStatement(
                Brace(
                    node
                        .Statement));
    }

    public override SyntaxNode? VisitForStatement(
        ForStatementSyntax node)
    {
        node
            = (ForStatementSyntax)base
                .VisitForStatement(
                    node)!;

        return node
            .WithStatement(
                Brace(
                    node
                        .Statement));
    }

    public override SyntaxNode? VisitIfStatement(
        IfStatementSyntax node)
    {
        node
            = (IfStatementSyntax)base
                .VisitIfStatement(
                    node)!;

        return node
            .WithStatement(
                Brace(
                    node
                        .Statement));
    }

    public override SyntaxNode? VisitLockStatement(
        LockStatementSyntax node)
    {
        node
            = (LockStatementSyntax)base
                .VisitLockStatement(
                    node)!;

        return node
            .WithStatement(
                Brace(
                    node
                        .Statement));
    }

    public override SyntaxNode? VisitUsingStatement(
        UsingStatementSyntax node)
    {
        node
            = (UsingStatementSyntax)base
                .VisitUsingStatement(
                    node)!;

        if (node.Statement is UsingStatementSyntax)
        {
            return node;
        }

        return node
            .WithStatement(
                Brace(
                    node
                        .Statement));
    }

    public override SyntaxNode? VisitWhileStatement(
        WhileStatementSyntax node)
    {
        node
            = (WhileStatementSyntax)base
                .VisitWhileStatement(
                    node)!;

        return node
            .WithStatement(
                Brace(
                    node
                        .Statement));
    }

    private static StatementSyntax Brace(
        StatementSyntax body)
    {
        if (body is BlockSyntax)
        {
            return body;
        }

        if (StraddlesConditionalDirective(
            body))
        {
            return body;
        }

        return SyntaxFactory
            .Block(
                SyntaxFactory
                    .SingletonList(
                        body));
    }

    // csf parses one symbol configuration at a time, so a synthetic brace around a body
    // holding a conditional directive could land inside a branch another configuration
    // turns off, unbalancing the build there (CS1513).
    private static bool StraddlesConditionalDirective(
        StatementSyntax body)
        => body
            .DescendantTrivia()
            .Any(
                ConditionalDirectives.IsConditionalDirective);
}
