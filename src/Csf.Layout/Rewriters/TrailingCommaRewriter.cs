using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Adds a trailing comma to every multi-element separated list that allows one.
/// Spec § 4.6 (Trailing comma) + § 4.12 (Add trailing comma). The grammar permits
/// trailing comma only in initializers, enums, anonymous objects, and switch
/// expression arms; argument/parameter/tuple/type-arg lists are left alone.
/// </summary>
public sealed class TrailingCommaRewriter
    : CSharpSyntaxRewriter
{
    private static SeparatedSyntaxList<T> EnsureTrailingComma<T>(
        SeparatedSyntaxList<T> list,
        int minimumCount = 2)
        where T : SyntaxNode
    {
        if (list.Count < minimumCount)
        {
            return list;
        }

        if (list.SeparatorCount >= list.Count)
        {
            return list; // already has trailing comma
        }

        // The comma must sit directly against the last element, before that
        // element's trailing trivia — otherwise "C }" becomes "C ,}". Move the
        // element's trailing trivia onto the new comma instead.
        var lastElement
            = list[^1];

        var syntaxToken
            = SyntaxFactory
                .Token(
                    SyntaxKind.CommaToken)
                .WithTrailingTrivia(
                    lastElement.GetTrailingTrivia());

        var syntaxNodeOrTokenList
            = list
                .Replace(
                    lastElement,
                    lastElement.WithTrailingTrivia())
                .GetWithSeparators()
                .Add(
                    syntaxToken);

        return SyntaxFactory
            .SeparatedList<T>(
                syntaxNodeOrTokenList);
    }

    public override SyntaxNode? VisitAnonymousObjectCreationExpression(
        AnonymousObjectCreationExpressionSyntax node)
    {
        node
            = (AnonymousObjectCreationExpressionSyntax)base
                .VisitAnonymousObjectCreationExpression(
                    node)!;

        return node
            .WithInitializers(
                EnsureTrailingComma(
                    node.Initializers));
    }

    public override SyntaxNode? VisitEnumDeclaration(
        EnumDeclarationSyntax node)
    {
        node
            = (EnumDeclarationSyntax)base
                .VisitEnumDeclaration(
                    node)!;

        // An enum chops one member per line with a comma after each, the last
        // included (spec § 4.6), however many members it has, and EnumVisitor writes
        // that comma; so a one-member enum needs the token too, or the output has one
        // more token than the tree and the round-trip check refuses the whole file.
        return node
            .WithMembers(
                EnsureTrailingComma(
                    node.Members,
                    minimumCount: 1));
    }

    public override SyntaxNode? VisitInitializerExpression(
        InitializerExpressionSyntax node)
    {
        node
            = (InitializerExpressionSyntax)base
                .VisitInitializerExpression(
                    node)!;

        // A ComplexElementInitializerExpression is the `{ key, value }` pair form of a
        // dictionary initializer. C# forbids a trailing comma between its expressions
        // (CS1525) — skip it. All other initializer kinds (object / collection / array)
        // permit and require the trailing comma per spec § 4.6.
        if (node.IsKind(SyntaxKind.ComplexElementInitializerExpression))
        {
            return node;
        }

        return node
            .WithExpressions(
                EnsureTrailingComma(
                    node.Expressions));
    }

    public override SyntaxNode? VisitSwitchExpression(
        SwitchExpressionSyntax node)
    {
        node
            = (SwitchExpressionSyntax)base
                .VisitSwitchExpression(
                    node)!;

        return node
            .WithArms(
                EnsureTrailingComma(
                    node.Arms));
    }
}
