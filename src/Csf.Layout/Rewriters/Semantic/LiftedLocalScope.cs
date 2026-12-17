using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Scope-collision analysis shared by the rewriters that lift a statement subtree into an
/// enclosing <see cref="BlockSyntax"/> (<see cref="InvertIfRewriter"/>,
/// <see cref="RedundantElseRewriter"/>).
/// </summary>
/// <remarks>
/// Lifting puts the subtree's locals into the destination block's scope; a name already
/// declared there, in a sibling (CS0128) or in a nested scope that would now shadow it
/// (CS0136), makes the lifted code illegal, so the rewrite must be declined. Names are
/// compared as identifier text, not symbols: the clash is a scoping rule on the text, so two
/// locals named <c>x</c> collide whatever their types, and the check stays sound when the
/// <see cref="SemanticModel"/> cannot bind the subtree.
/// </remarks>
internal static class LiftedLocalScope
{
    /// <summary>
    /// Returns true when <paramref name="liftedSubtree"/> declares a local whose name is also
    /// declared in any of <paramref name="destinationSubtrees"/>. The caller supplies the
    /// destination set because what the lift joins differs per rewriter: a lifted else-body
    /// comes to enclose the surviving then-branch, which must therefore be included.
    /// </summary>
    public static bool CollidesWith(
        IEnumerable<SyntaxNode> destinationSubtrees,
        SyntaxNode liftedSubtree)
    {
        var liftedLocalNames
            = DeclaredLocalNames(
                liftedSubtree)
                .ToHashSet(
                    StringComparer.Ordinal);

        if (liftedLocalNames.Count == 0)
        {
            return false;
        }

        return destinationSubtrees
            .SelectMany(
                DeclaredLocalNames)
            .Any(
                liftedLocalNames.Contains);
    }

    /// <summary>
    /// Enumerates the name of every local declared in <paramref name="node"/>'s subtree,
    /// <paramref name="node"/> included.
    /// </summary>
    public static IEnumerable<string> DeclaredLocalNames(
        SyntaxNode node)
        => node
            .DescendantNodesAndSelf()
            .SelectMany(
                LocalNamesOf);

    private static IEnumerable<string> LocalNamesOf(
        SyntaxNode node)
        => node switch
        {
            CatchDeclarationSyntax catchDeclaration
                when !catchDeclaration
                    .Identifier
                    .IsKind(
                        SyntaxKind.None)
                =>
                [
                    catchDeclaration
                        .Identifier
                        .ValueText,
                ],
            ForEachStatementSyntax forEach
                =>
                [
                    forEach
                        .Identifier
                        .ValueText,
                ],
            LocalFunctionStatementSyntax localFunction
                =>
                [
                    localFunction
                        .Identifier
                        .ValueText,
                ],
            SingleVariableDesignationSyntax designation
                =>
                [
                    designation
                        .Identifier
                        .ValueText,
                ],
            VariableDeclaratorSyntax declarator
                =>
                [
                    declarator
                        .Identifier
                        .ValueText,
                ],
            _ => [],
        };

    /// <summary>
    /// Returns true when lifting <paramref name="liftedSubtree"/> into
    /// <paramref name="enclosingBlock"/> would collide with a local declared by a statement
    /// other than <paramref name="excludedStatement"/>, the statement the lift removes or
    /// replaces, whose own declarations must not count against it.
    /// </summary>
    public static bool LiftingCollides(
        BlockSyntax enclosingBlock,
        StatementSyntax excludedStatement,
        SyntaxNode liftedSubtree)
        => CollidesWith(
            enclosingBlock
                .Statements
                .Where(
                    statement => statement != excludedStatement),
            liftedSubtree);
}
