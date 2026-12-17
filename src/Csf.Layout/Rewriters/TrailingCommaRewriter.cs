using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Adds a trailing comma to every multi-element list the grammar allows one in: initializers,
/// enum members, anonymous objects and switch-expression arms (spec § 6).
/// </summary>
public sealed class TrailingCommaRewriter
    : CSharpSyntaxRewriter
{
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
                    node
                        .Initializers));
    }

    public override SyntaxNode? VisitEnumDeclaration(
        EnumDeclarationSyntax node)
    {
        node
            = (EnumDeclarationSyntax)base
                .VisitEnumDeclaration(
                    node)!;

        // EnumVisitor writes a comma after every member, however few (spec § 6), so a
        // one-member enum needs the token too or the round-trip check sees one token more
        // in the output than in the tree.
        return node
            .WithMembers(
                EnsureTrailingComma(
                    node
                        .Members,
                    minimumCount: 1));
    }

    public override SyntaxNode? VisitInitializerExpression(
        InitializerExpressionSyntax node)
    {
        node
            = (InitializerExpressionSyntax)base
                .VisitInitializerExpression(
                    node)!;

        // The `{ key, value }` element of a dictionary initializer forbids a trailing comma
        // (CS1525).
        if (node
            .IsKind(
                SyntaxKind.ComplexElementInitializerExpression))
        {
            return node;
        }

        return node
            .WithExpressions(
                EnsureTrailingComma(
                    node
                        .Expressions));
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
                    node
                        .Arms));
    }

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
            return list;
        }

        // The element's trailing trivia moves onto the comma, or `C }` becomes `C ,}`.
        var lastElement
            = list[^1];

        var syntaxToken
            = SyntaxFactory
                .Token(
                    SyntaxKind.CommaToken)
                .WithTrailingTrivia(
                    lastElement
                        .GetTrailingTrivia());

        var syntaxNodeOrTokenList
            = list
                .Replace(
                    lastElement,
                    lastElement
                        .WithTrailingTrivia())
                .GetWithSeparators()
                .Add(
                    syntaxToken);

        return SyntaxFactory
            .SeparatedList<T>(
                syntaxNodeOrTokenList);
    }
}
