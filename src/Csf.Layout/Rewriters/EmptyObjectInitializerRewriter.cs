using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Drops an empty object initializer from a creation that has an argument list:
/// <c>new Coordinate(1, 2, 3) { }</c> becomes <c>new Coordinate(1, 2, 3)</c> (spec § 12).
/// </summary>
/// <remarks>
/// Without the argument list the result would be the incomplete <c>new Coordinate</c>, so
/// <c>new Coordinate { }</c> is left alone.
/// </remarks>
public sealed class EmptyObjectInitializerRewriter
    : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitImplicitObjectCreationExpression(
        ImplicitObjectCreationExpressionSyntax node)
    {
        node
            = (ImplicitObjectCreationExpressionSyntax)base
                .VisitImplicitObjectCreationExpression(
                    node)!;

        if (!HasRedundantEmptyInitializer(
            node
                .ArgumentList,
            node
                .Initializer))
        {
            return node;
        }

        return node
            .WithInitializer(
                null)
            .WithArgumentList(
                node
                    .ArgumentList
                    .WithTrailingTrivia(
                        node
                            .GetTrailingTrivia()));
    }

    public override SyntaxNode? VisitObjectCreationExpression(
        ObjectCreationExpressionSyntax node)
    {
        node
            = (ObjectCreationExpressionSyntax)base
                .VisitObjectCreationExpression(
                    node)!;

        if (!HasRedundantEmptyInitializer(
            node
                .ArgumentList,
            node
                .Initializer))
        {
            return node;
        }

        return node
            .WithInitializer(
                null)
            .WithArgumentList(
                node
                    .ArgumentList!
                    .WithTrailingTrivia(
                        node
                            .GetTrailingTrivia()));
    }

    private static bool HasRedundantEmptyInitializer(
        ArgumentListSyntax? argumentList,
        InitializerExpressionSyntax? initializer)
        => argumentList is not null
            && initializer is not null
            && initializer
                .IsKind(
                    SyntaxKind.ObjectInitializerExpression)
            && initializer.Expressions.Count == 0;
}
