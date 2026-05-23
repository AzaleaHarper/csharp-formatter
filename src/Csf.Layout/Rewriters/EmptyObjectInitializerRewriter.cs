using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Drops a redundant empty object-initializer <c>{ }</c> from a constructor call:
/// <c>new Coordinate(1, 2, 3) { }</c> becomes <c>new Coordinate(1, 2, 3)</c>. An
/// empty initializer adds nothing — the constructor already produced the object —
/// so it is pure noise. Spec § 4.6 ("no empty initializer braces").
/// <para>
/// SAFETY: the empty initializer is removed ONLY when the creation also has an
/// argument list. <c>new Coordinate { }</c> with no <c>()</c> would become the
/// uncompilable <c>new Coordinate</c>; keeping the argument-list guard ensures the
/// result is always a complete object-creation expression. An initializer with
/// one or more members is never touched.
/// </para>
/// </summary>
public sealed class EmptyObjectInitializerRewriter
    : CSharpSyntaxRewriter
{
    /// <summary>
    /// True when the creation has both an argument list and an empty initializer —
    /// the only shape from which the initializer can be safely dropped.
    /// </summary>
    private static bool HasRedundantEmptyInitializer(
        ArgumentListSyntax? argumentList,
        InitializerExpressionSyntax? initializer)
        => argumentList is not null
            && initializer is not null
            && initializer
                .IsKind(
                    SyntaxKind.ObjectInitializerExpression)
            && initializer.Expressions.Count == 0;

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
}
