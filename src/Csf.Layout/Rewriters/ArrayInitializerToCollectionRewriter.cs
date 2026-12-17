using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Rewrites the array initializer of a declaration, <c>int[] primes = { 2, 3 }</c>, to a
/// collection expression, <c>int[] primes = [2, 3]</c> (spec § 12). Collection expressions
/// are a C# 12 feature, so the rule is language-version gated in
/// <see cref="RewriterPipeline"/>.
/// </summary>
/// <remarks>
/// A collection expression cannot build a multi-dimensional array (CS9174), so
/// <c>int[,] grid = { { 1, 2 }, { 3, 4 } }</c> keeps its initializer; a jagged array's
/// outer initializer is a single-dimension list and converts.
/// </remarks>
public sealed class ArrayInitializerToCollectionRewriter
    : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitEqualsValueClause(
        EqualsValueClauseSyntax node)
    {
        node
            = (EqualsValueClauseSyntax)base
                .VisitEqualsValueClause(
                    node)!;

        if (node.Value is not InitializerExpressionSyntax initializer
            || !initializer
                .IsKind(
                    SyntaxKind.ArrayInitializerExpression)
            || !DeclaresASingleDimensionArray(
                node))
        {
            return node;
        }

        return node
            .WithValue(
                ToCollectionExpression(
                    initializer));
    }

    // Only a declaration with an explicit array type takes a bare `{ }` value: a variable
    // declarator's declaration or a property. The first rank specifier is the array the
    // initializer fills.
    private static bool DeclaresASingleDimensionArray(
        EqualsValueClauseSyntax clause)
    {
        var declaredType
            = clause.Parent switch
            {
                VariableDeclaratorSyntax
                {
                    Parent: VariableDeclarationSyntax declaration,
                } => declaration.Type,
                PropertyDeclarationSyntax property => property.Type,
                _ => null,
            };

        return declaredType is ArrayTypeSyntax
        {
            RankSpecifiers: [

                {
                    Rank: 1,
                },
                ..,
            ],
        };
    }

    // The braces become brackets with their trivia, every expression becomes an element and
    // the separators stay, so no comment moves. Brackets hug their contents (`[2, 3]`, not
    // `[ 2, 3 ]`), so the spaces that padded the braces go where they are only spaces.
    private static CollectionExpressionSyntax ToCollectionExpression(
        InitializerExpressionSyntax initializer)
    {
        var nodesAndSeparators
            = initializer
                .Expressions
                .GetWithSeparators();

        var elements
            = new SyntaxNodeOrToken[nodesAndSeparators.Count];

        for (
            var index = 0;
            index < nodesAndSeparators.Count;
            index++)
        {
            var nodeOrToken
                = nodesAndSeparators[index];

            if (index
                == nodesAndSeparators.Count - 1)
            {
                nodeOrToken
                    = nodeOrToken
                        .WithTrailingTrivia(
                            WithoutPadding(
                                nodeOrToken
                                    .GetTrailingTrivia()));
            }

            elements[index]
                = nodeOrToken.IsNode
                ? ExpressionElement(
                    (ExpressionSyntax)nodeOrToken
                        .AsNode()!)
                : nodeOrToken;
        }

        var openBracket
            = Token(
                initializer
                    .OpenBraceToken
                    .LeadingTrivia,
                SyntaxKind.OpenBracketToken,
                WithoutPadding(
                    initializer
                        .OpenBraceToken
                        .TrailingTrivia));

        var closeBracket
            = Token(
                initializer
                    .CloseBraceToken
                    .LeadingTrivia,
                SyntaxKind.CloseBracketToken,
                initializer
                    .CloseBraceToken
                    .TrailingTrivia);

        return CollectionExpression(
            openBracket,
            SeparatedList<CollectionElementSyntax>(
                elements),
            closeBracket);
    }

    private static SyntaxTriviaList WithoutPadding(
        SyntaxTriviaList trivia)
        => trivia
            .All(
                static item => item
                    .IsKind(
                        SyntaxKind.WhitespaceTrivia))
        ? SyntaxTriviaList.Empty
        : trivia;
}
