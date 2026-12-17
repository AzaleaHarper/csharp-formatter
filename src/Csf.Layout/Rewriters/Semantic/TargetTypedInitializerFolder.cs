using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Shared skeleton of the target-typing rewriters: in every explicitly typed
/// <see cref="VariableDeclarationSyntax"/>, replaces each <typeparamref name="TValue"/>
/// initializer that <see cref="MatchesDeclaredType"/> proves equal to the declared type with
/// its target-typed form.
/// </summary>
/// <remarks>
/// The <see cref="SemanticModel"/> is bound to the tree before this pass, so type queries read
/// the original node and the folded value is spliced into the visited copy to keep inner
/// rewrites. Each rewriter's proof must be positive: csf's per-file compilation can be
/// incomplete, so an unresolved type is never taken as a match.
/// </remarks>
public abstract class TargetTypedInitializerFolder<TValue>
    : CSharpSyntaxRewriter
    where TValue : ExpressionSyntax
{
    protected TargetTypedInitializerFolder(
        SemanticModel model)
    {
        ArgumentNullException
            .ThrowIfNull(
                model);

        Model
            = model;
    }

    protected SemanticModel Model { get; }

    /// <summary>
    /// Gets the target-typed form of <paramref name="value"/>, carrying over its trivia so
    /// surrounding comments survive.
    /// </summary>
    protected abstract ExpressionSyntax FoldToTargetTyped(
        TValue value);

    /// <summary>
    /// Rewrites a <c>var</c> declaration; unchanged unless overridden.
    /// </summary>
    /// <param name="node">The original declaration, bound to <see cref="Model"/>.</param>
    /// <param name="visitedDeclaration">The copy with inner rewrites applied.</param>
    protected virtual VariableDeclarationSyntax FoldVarDeclaration(
        VariableDeclarationSyntax node,
        VariableDeclarationSyntax visitedDeclaration)
        => visitedDeclaration;

    /// <summary>
    /// Returns true when <paramref name="value"/> names exactly <paramref name="declaredType"/>,
    /// so that its target-typed form means the same thing.
    /// </summary>
    /// <remarks>
    /// Equality, not assignability: <c>object o = default(int)</c> and
    /// <c>IList&lt;int&gt; x = new List&lt;int&gt;()</c> must be kept.
    /// </remarks>
    protected abstract bool MatchesDeclaredType(
        TypeSyntax declaredType,
        TValue value);

    public override SyntaxNode? VisitVariableDeclaration(
        VariableDeclarationSyntax node)
    {
        var variableDeclarationSyntax
            = (VariableDeclarationSyntax)base
                .VisitVariableDeclaration(
                    node)!;

        if (node
            .Type
            .IsVar)
        {
            return FoldVarDeclaration(
                node,
                variableDeclarationSyntax);
        }

        var variableDeclaratorSyntaxes
            = variableDeclarationSyntax
                .Variables
                .Select(
                    (visitedDeclarator, index) => FoldDeclarator(
                        node
                            .Type,
                        node
                            .Variables[index],
                        visitedDeclarator));

        return variableDeclarationSyntax
            .WithVariables(
                SeparatedList(
                    variableDeclaratorSyntaxes,
                    variableDeclarationSyntax
                        .Variables
                        .GetSeparators()));
    }

    private VariableDeclaratorSyntax FoldDeclarator(
        TypeSyntax declaredType,
        VariableDeclaratorSyntax originalDeclarator,
        VariableDeclaratorSyntax visitedDeclarator)
    {
        if (originalDeclarator
                .Initializer is not
            {
                Value: TValue value
            })
        {
            return visitedDeclarator;
        }

        if (!MatchesDeclaredType(
            declaredType,
            value))
        {
            return visitedDeclarator;
        }

        return visitedDeclarator
            .WithInitializer(
                visitedDeclarator
                    .Initializer!
                    .WithValue(
                        FoldToTargetTyped(
                            value)));
    }
}
