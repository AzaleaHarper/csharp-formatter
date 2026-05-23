using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Wraps the bare (non-block) embedded statement of every control-flow statement in
/// a <see cref="BlockSyntax"/> so the body is always brace-delimited. Spec § 4.5
/// ("Allman braces required, even single-statement bodies") for <c>if</c>,
/// <c>else</c>, <c>while</c>, <c>for</c>, <c>foreach</c>, <c>do</c>, <c>lock</c>,
/// <c>fixed</c> and <c>using</c>.
/// <para>
/// CORRECTNESS: bracing a single embedded statement is semantically safe — it cannot
/// change variable scope, because a bare (non-block) embedded statement that is a
/// <see cref="LocalDeclarationStatementSyntax"/> is illegal C# anyway
/// (<c>if (x) int y = 1;</c> does not compile), so a bare embedded body never
/// declares a local.
/// </para>
/// <para>
/// TWO IDIOMS ARE PRESERVED, NOT BRACED:
/// <list type="bullet">
/// <item><c>else if</c> — an <see cref="ElseClauseSyntax"/> whose statement is an
/// <see cref="IfStatementSyntax"/>. Bracing it would turn <c>else if</c> into
/// <c>else { if }</c> and break the chain idiom.</item>
/// <item>A chained <c>using (a) using (b) { ... }</c> — the outer using's body is the
/// inner using. Bracing it would split the chain. The recursion still visits the
/// inner using, so a bare body at the END of the chain is wrapped.</item>
/// </list>
/// </para>
/// </summary>
public sealed class BareEmbeddedStatementBraceRewriter
    : CSharpSyntaxRewriter
{
    /// <summary>
    /// Returns <paramref name="body"/> unchanged when it is already a block; otherwise
    /// wraps it in a single-statement <see cref="BlockSyntax"/>.
    /// </summary>
    private static StatementSyntax Brace(
        StatementSyntax body)
    {
        if (body is BlockSyntax)
        {
            return body;
        }

        if (StraddlesConditionalDirective(body))
        {
            return body;
        }

        return SyntaxFactory.Block(
            SyntaxFactory.SingletonList(
                body));
    }

    // A bare body that carries a conditional directive (#if/#elif/#else/#endif)
    // anywhere in its span cannot be safely braced: csf parses one symbol
    // configuration, so a synthetic brace can land inside a branch that is
    // disabled under a *different* configuration, unbalancing the build there
    // (Serilog JsonValueFormatter, CS1513). DescendantTrivia covers the directive
    // wherever it sits — the body's leading/trailing boundary OR inside a
    // sub-expression — matching AlphabetizeSwitchCasesRewriter's guard. Leave such
    // a body bare.
    private static bool StraddlesConditionalDirective(
        StatementSyntax body)
        => body
            .DescendantTrivia()
            .Any(
                IsConditionalDirective);

    private static bool IsConditionalDirective(
        SyntaxTrivia trivia)
        => trivia.Kind()is SyntaxKind.IfDirectiveTrivia or SyntaxKind.ElifDirectiveTrivia or SyntaxKind.ElseDirectiveTrivia or SyntaxKind.EndIfDirectiveTrivia;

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

        // `else if` — the embedded statement IS an if; leave the chain intact.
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

        // A chained `using (a) using (b) ...` keeps its inner using as the body — the
        // recursion already visited that inner using, so a bare body at the chain's
        // end is wrapped without splitting the chain.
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
}
