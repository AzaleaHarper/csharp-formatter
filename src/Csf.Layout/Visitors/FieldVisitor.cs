using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a field declaration. Handles both
/// <see cref="FieldDeclarationSyntax"/> (regular and <c>const</c> fields) and
/// <see cref="EventFieldDeclarationSyntax"/> (the <c>event EventHandler Foo;</c>
/// shape, NOT the property-like accessor form). Spec § 4.6 — modifier order is
/// preserved as authored in Plan 2; Plan 3 normalizes.
/// </summary>
/// <remarks>
/// A field declaration with no initializer (or with multiple declarators) is a leaf:
/// the whole body renders on a single line via
/// <see cref="SyntaxNodeExtensions.NormalizeWhitespace{TNode}"/> for canonical spacing.
/// <para>
/// Plan 4 / Task 24c: a single-declarator field WITH an initializer always wraps the
/// <c>=</c> onto its own indented continuation line — <c>private const int Pi</c> /
/// <c>    = 3;</c>. The header (<c>[attrs] modifiers Type name</c>) renders via
/// NormalizeWhitespace; the initializer value routes through
/// <see cref="ExpressionVisitor"/> so a multi-line right-hand side keeps its layout.
/// </para>
/// The visitor emits NO leading or trailing newline; <see cref="TypeVisitor"/> arranges
/// separation between members and inserts the blank-line-after-content rule from
/// spec § 4.8.
/// </remarks>
internal static class FieldVisitor
{
    public static Doc Build(
        BaseFieldDeclarationSyntax field)
    {
        return new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        field),
                AttributeVisitor
                    .Build(
                        field.AttributeLists),
                BodyDoc(
                    field),
                CommentVisitor
                    .BuildTrailing(
                        field),
            ]);
    }

    private static Doc BodyDoc(
        BaseFieldDeclarationSyntax field)
    {
        if (TryBuildInitializedDoc(
                field) is { } initializedDoc)
        {
            return initializedDoc;
        }

        return new DocText(
            BodyText(
                field));
    }

    private static DocConcat? TryBuildInitializedDoc(
        BaseFieldDeclarationSyntax field)
    {
        if (field.Declaration.Variables.Count != 1)
        {
            return null;
        }

        var variableDeclaratorSyntax
            = field
                .Declaration
                .Variables[0];

        if (variableDeclaratorSyntax.Initializer is null
            || variableDeclaratorSyntax.ArgumentList is not null)
        {
            return null;
        }

        // Plan 4 / Task 24c: a field declaration with an initializer wraps the `=`
        // onto its own indented continuation line — except a lambda initializer
        // (Plan 4 Task 24f gap 5), which stays inline.
        var doc
            = EqualsClauseDoc
                .BuildClause(
                    variableDeclaratorSyntax.Initializer,
                    "=",
                    new DocText(
                        HeaderText(
                            variableDeclaratorSyntax,
                            field)));

        return new DocConcat(
            [
                doc,
                new DocText(
                    ";"),
            ]);
    }

    private static string HeaderText(
        VariableDeclaratorSyntax declarator,
        BaseFieldDeclarationSyntax field)
    {
        // Everything to the LEFT of the initializer — `modifiers <Type> <name>` —
        // canonically spaced. Rebuilding the declaration with an initializer-less
        // declarator and running NormalizeWhitespace handles every optional component
        // (modifiers, generic types) without a one-off builder. The trailing semicolon
        // NormalizeWhitespace appends is dropped; the caller glues the `=` clause on.
        var variableDeclaratorSyntax
            = SyntaxFactory
                .VariableDeclarator(
                    declarator.Identifier);

        var variableDeclarationSyntax
            = field
                .Declaration
                .WithVariables(
                    SyntaxFactory
                        .SingletonSeparatedList(
                            variableDeclaratorSyntax));

        var baseFieldDeclarationSyntax
            = field
                .WithAttributeLists(
                    default)
                .WithDeclaration(
                    variableDeclarationSyntax)
                .WithoutTrivia();

        var withoutInitializer
            = baseFieldDeclarationSyntax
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

    private static string BodyText(
        BaseFieldDeclarationSyntax field)
    {
        // Strip attribute lists from the rendered text — AttributeVisitor already
        // emitted them on their own lines. Stripping leading / trailing trivia keeps
        // the rendered output as a single bare statement. A MULTI-declarator field
        // (the only initialized field that reaches here — the single-declarator path
        // routes through EqualsClauseDoc) may carry a corrupting verbatim interpolated
        // string, so route through SafeNormalizedText rather than the raw
        // NormalizeWhitespace idiom, mirroring LocalDeclarationVisitor (#241).
        var baseFieldDeclarationSyntax
            = field
                .WithAttributeLists(
                    default)
                .WithoutTrivia();

        return NormalizedText
            .SafeNormalizedText(
                baseFieldDeclarationSyntax)
            .Trim();
    }
}
