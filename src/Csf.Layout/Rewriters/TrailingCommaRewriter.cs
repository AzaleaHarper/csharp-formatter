using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Adds a trailing comma to every list of one or more elements the grammar allows one in:
/// initializers, collection expressions, enum members, anonymous objects, switch-expression
/// arms, property patterns and list patterns (spec § 12).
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
                    node.Initializers));
    }

    public override SyntaxNode? VisitCollectionExpression(
        CollectionExpressionSyntax node)
    {
        node
            = (CollectionExpressionSyntax)base
                .VisitCollectionExpression(
                    node)!;

        return node
            .WithElements(
                EnsureTrailingComma(
                    node.Elements));
    }

    public override SyntaxNode? VisitEnumDeclaration(
        EnumDeclarationSyntax node)
    {
        node
            = (EnumDeclarationSyntax)base
                .VisitEnumDeclaration(
                    node)!;

        return node
            .WithMembers(
                EnsureTrailingComma(
                    node.Members));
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
                    node.Expressions));
    }

    public override SyntaxNode? VisitListPattern(
        ListPatternSyntax node)
    {
        node
            = (ListPatternSyntax)base
                .VisitListPattern(
                    node)!;

        return node
            .WithPatterns(
                EnsureTrailingComma(
                    node.Patterns));
    }

    public override SyntaxNode? VisitPropertyPatternClause(
        PropertyPatternClauseSyntax node)
    {
        node
            = (PropertyPatternClauseSyntax)base
                .VisitPropertyPatternClause(
                    node)!;

        return node
            .WithSubpatterns(
                EnsureTrailingComma(
                    node.Subpatterns));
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

    private static SeparatedSyntaxList<T> EnsureTrailingComma<T>(
        SeparatedSyntaxList<T> list)
        where T : SyntaxNode
    {
        if (list.Count == 0)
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
            = SyntaxFactory.Token(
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

        return SyntaxFactory.SeparatedList<T>(
            syntaxNodeOrTokenList);
    }
}
