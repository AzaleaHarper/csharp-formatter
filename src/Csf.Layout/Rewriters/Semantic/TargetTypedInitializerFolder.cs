using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// The shared skeleton of the target-typing rewriters (<see cref="TargetTypedDefaultRewriter"/>,
/// <see cref="TargetTypedNewRewriter"/>): in every <see cref="VariableDeclarationSyntax"/> with
/// an explicit declared type, each declarator whose initializer value is a
/// <typeparamref name="TValue"/> that <see cref="MatchesDeclaredType"/> proves equal to the
/// declared type has that value replaced by its target-typed form
/// (<see cref="FoldToTargetTyped"/>). A <c>var</c> declaration goes to
/// <see cref="FoldVarDeclaration"/> instead, which keeps it unchanged unless a rewriter
/// overrides it.
/// </summary>
/// <remarks>
/// The <see cref="SemanticModel"/> is bound to the tree BEFORE this pass, so every type query
/// reads the original node; the folded value is spliced into the visited copy so any inner
/// rewrites survive. The proof each rewriter supplies must be POSITIVE: csf's per-file
/// compilation can be incomplete, so an unresolved type is never taken as a match.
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

    // The target-typed form of `value`, carrying over its trivia so surrounding spacing and
    // comments survive.
    protected abstract ExpressionSyntax FoldToTargetTyped(
        TValue value);

    // What becomes of a `var` declaration: unchanged by default. `node` is the original
    // (bound to the SemanticModel), `visitedDeclaration` the copy with inner rewrites applied.
    protected virtual VariableDeclarationSyntax FoldVarDeclaration(
        VariableDeclarationSyntax node,
        VariableDeclarationSyntax visitedDeclaration)
        => visitedDeclaration;

    // Whether `value` (the initializer of a declarator of `declaredType`) names exactly the
    // declared type, so that its target-typed form means the same thing. Equality, not
    // assignability: `object o = default(int)` and `IList<int> x = new List<int>()` must be
    // kept.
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

        // `var` is not a type to prove equality against; the rewriter decides what, if
        // anything, happens to such a declaration.
        if (node.Type.IsVar)
        {
            return FoldVarDeclaration(
                node,
                variableDeclarationSyntax);
        }

        // Each declarator is checked independently against the shared declared type: only
        // the initializers whose value matches the type are folded. The original `node` is
        // read for type queries (the visited copy is detached from the SemanticModel); the
        // folded value is spliced into the visited declarator so any inner rewrites survive.
        var variableDeclaratorSyntaxes
            = variableDeclarationSyntax
                .Variables
                .Select(
                    (visitedDeclarator, index) =>
                        FoldDeclarator(
                            node.Type,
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
