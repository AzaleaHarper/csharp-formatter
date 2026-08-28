using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Shared scope-collision analysis for the rewriters that <em>lift</em> a statement
/// subtree out of its nesting and into an enclosing <see cref="BlockSyntax"/> —
/// <see cref="InvertIfRewriter"/> (lifts an <c>if</c> body into the method block) and
/// <see cref="RedundantElseRewriter"/> (lifts an <c>else</c> body to follow the
/// <c>if</c>). Both must answer the same question before lifting: would the locals the
/// lifted subtree declares clash with locals already declared in the destination block?
/// </summary>
/// <remarks>
/// <para>
/// Lifting a subtree's statements into a block puts the locals they declare into that
/// block's scope. If such a name is also declared elsewhere in the destination block — a
/// sibling statement, or a nested block such as a <c>foreach</c> — the lift makes one of
/// the two declarations illegal: CS0128 when the clash is in the <em>same</em> scope, or
/// CS0136 when the surviving declaration is in a <em>nested</em> scope that would now
/// shadow the lifted local. Either way the rewrite must be declined and the subtree left
/// where it is.
/// </para>
/// <para>
/// "Declared local names" is intentionally a <em>name</em> comparison rather than a
/// symbol comparison: the clash is a compile-time scoping rule keyed on the identifier
/// text, so two locals named <c>x</c> collide regardless of type, and the check stays
/// sound even when the <see cref="SemanticModel"/> cannot bind the subtree. The collected
/// declaration forms are catch variables, <c>foreach</c> variables, local functions,
/// out-var / pattern designations (<see cref="SingleVariableDesignationSyntax"/>), and
/// ordinary local declarations (<see cref="VariableDeclaratorSyntax"/>).
/// </para>
/// </remarks>
internal static class LiftedLocalScope
{
    /// <summary>
    /// Whether <paramref name="liftedSubtree"/> declares a local whose name is also declared
    /// by any of <paramref name="destinationSubtrees"/> — the subtrees the lifted statements
    /// will sit beside (a same-scope sibling clash is CS0128) or come to enclose (a now-nested
    /// scope is CS0136) after the lift. A shared name means the lift would not compile, so it
    /// must be declined. The caller supplies the exact destination set, because what the lift
    /// joins differs per rewriter — e.g. <see cref="RedundantElseRewriter"/> must include the
    /// surviving then-branch, which the lifted else-body comes to enclose.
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
                liftedLocalNames
                    .Contains);
    }

    /// <summary>
    /// The names of every local declared anywhere in <paramref name="node"/>'s subtree
    /// (inclusive) — catch variables, <c>foreach</c> variables, local functions,
    /// out-var / pattern designations, and local-variable declarators.
    /// </summary>
    public static IEnumerable<string> DeclaredLocalNames(
        SyntaxNode node)
        => node
            .DescendantNodesAndSelf()
            .SelectMany(
                LocalNamesOf);

    /// <summary>
    /// Whether lifting <paramref name="liftedSubtree"/>'s declared locals into
    /// <paramref name="enclosingBlock"/> would collide (CS0128 / CS0136) with a local
    /// declared by any statement of the block <em>other than</em>
    /// <paramref name="excludedStatement"/> — the statement being removed or replaced by
    /// the lift, whose own declarations must not count against it.
    /// </summary>
    public static bool LiftingCollides(
        BlockSyntax enclosingBlock,
        StatementSyntax excludedStatement,
        SyntaxNode liftedSubtree)
        => CollidesWith(
            enclosingBlock
                .Statements
                .Where(statement => statement != excludedStatement),
            liftedSubtree);

    private static IEnumerable<string> LocalNamesOf(
        SyntaxNode node)
        => node switch
        {
            CatchDeclarationSyntax catchDeclaration when !catchDeclaration
                .Identifier
                .IsKind(
                    SyntaxKind.None) => [
                catchDeclaration
                    .Identifier
                    .ValueText
            ],
            ForEachStatementSyntax forEach => [
                forEach
                    .Identifier
                    .ValueText
            ],
            LocalFunctionStatementSyntax localFunction => [
                localFunction
                    .Identifier
                    .ValueText
            ],
            SingleVariableDesignationSyntax designation => [
                designation
                    .Identifier
                    .ValueText
            ],
            VariableDeclaratorSyntax declarator => [
                declarator
                    .Identifier
                    .ValueText
            ],
            _ => [],
        };
}
