using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a local variable declaration statement: <c>var x = expr;</c>,
/// <c>int x = 0;</c>, <c>const int X = 1;</c>, <c>int a, b;</c>. Spec § 4.9 (spaces);
/// the visitor preserves the author's <c>var</c>/explicit-type choice as written.
/// </summary>
/// <remarks>
/// Plan 2 / Task 17 migrates the single-initializer path to render the right-hand
/// side via <see cref="ExpressionVisitor.Build"/>, so invocation arg-list chop,
/// initializer brace blocks, ternary chops etc. fire end-to-end through the local
/// declaration. Multi-declarator declarations (<c>int a, b;</c>, <c>int a = 1, b = 2;</c>)
/// and the rare <c>int[] x[5]</c> argument-list form continue to use
/// <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/> for now — kind-specific
/// layout for those is a future refinement and they are uncommon in real code.
/// </remarks>
internal static class LocalDeclarationVisitor
{
    public static Doc Build(
        LocalDeclarationStatementSyntax local)
    {
        if (TryBuildSingleInitializerDoc(
                local) is { } singleInitializerDoc)
        {
            return singleInitializerDoc;
        }

        // Multi-declarator or no-initializer fallback — preserve canonical
        // spacing via NormalizeWhitespace; layout for these forms is uncommon
        // and spec-quiet. Strip trivia first so leading-line comments (which
        // BlockVisitor already emitted) don't leak into the rendered statement.
        var declarationText
            = local
                .WithoutTrivia()
                .NormalizeWhitespace()
                .ToFullString()
                .Trim();

        return new DocText(
            declarationText);
    }

    private static DocConcat? TryBuildSingleInitializerDoc(
        LocalDeclarationStatementSyntax local)
    {
        if (local.Declaration.Variables.Count != 1)
        {
            return null;
        }

        var variableDeclaratorSyntax
            = local
                .Declaration
                .Variables[0];

        if (variableDeclaratorSyntax.Initializer is null
            || variableDeclaratorSyntax.ArgumentList is not null)
        {
            return null;
        }

        // Plan 4 / Task 24c: a local declaration with an initializer wraps the `=`
        // onto its own indented continuation line — EXCEPT a lambda initializer
        // (Plan 4 Task 24f gap 5), which keeps `name = params =>` on one line and
        // lets the lambda's own layout wrap any chain body below.
        var doc
            = EqualsClauseDoc.BuildClause(
                "=",
                new DocText(
                    HeaderText(
                        variableDeclaratorSyntax,
                        local)),
                variableDeclaratorSyntax
                    .Initializer
                    .Value);

        return new DocConcat(
            [
                doc,
                new DocText(
                    ";"),
            ]);
    }

    private static string HeaderText(
        VariableDeclaratorSyntax declarator,
        LocalDeclarationStatementSyntax local)
    {
        // We need everything to the LEFT of the initializer expression —
        // `[await ][using ][modifiers ]<Type> <name>` — canonically spaced.
        // Rebuilding the local with an initializer-less declarator and running
        // NormalizeWhitespace handles every optional component (await, using,
        // modifiers, generic types) without a one-off builder per component.
        // We then drop the trailing semicolon NormalizeWhitespace appends; the
        // caller glues the `=` clause on via EqualsClauseDoc.
        var variableDeclaratorSyntax
            = SyntaxFactory.VariableDeclarator(
                declarator
                    .Identifier);

        var variableDeclarationSyntax
            = local
                .Declaration
                .WithVariables(
                    SyntaxFactory.SingletonSeparatedList(
                        variableDeclaratorSyntax));

        var localDeclarationStatementSyntax
            = local
                .WithDeclaration(
                    variableDeclarationSyntax)
                .WithoutTrivia();

        var withoutInitializer
            = localDeclarationStatementSyntax
                .WithoutTrivia()
                .NormalizeWhitespace()
                .ToFullString()
                .Trim();

        return withoutInitializer
            .EndsWith(
                ';')
            ? withoutInitializer[..^1]
            : withoutInitializer;
    }
}
