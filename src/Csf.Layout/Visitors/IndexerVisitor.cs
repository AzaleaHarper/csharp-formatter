using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for an indexer declaration. Spec § 4.6: indexer bodies follow the
/// property rules — expression-bodied <c>=&gt;</c> wraps to its own line indented +1;
/// accessor blocks use Allman. The parameter list is bracketed (<c>[int i]</c>) and
/// follows § 4.3 chop_always.
/// </summary>
/// <remarks>
/// Three shapes mirror <see cref="PropertyVisitor"/>: expression-bodied, auto-accessor
/// list (rare for indexers but legal as an abstract declaration), and multi-line
/// accessor list. The parameter list reuses <see cref="ParameterListVisitor"/> via the
/// <c>BracketedParameterListSyntax</c> overload introduced for this visitor.
/// </remarks>
internal static class IndexerVisitor
{
    public static Doc Build(
        IndexerDeclarationSyntax indexer)
    {
        return new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        indexer),
                AttributeVisitor
                    .Build(
                        indexer.AttributeLists),
                new DocText(
                    HeaderText(
                        indexer)),
                ParameterListVisitor
                    .Build(
                        indexer.ParameterList),
                BuildBody(
                    indexer),
                CommentVisitor
                    .BuildTrailing(
                        indexer),
            ]);
    }

    private static string HeaderText(
        IndexerDeclarationSyntax indexer)
    {
        // Modifiers in tree order; ModifierOrderRewriter has already sorted them.
        var modifiers
            = indexer.Modifiers.Count == 0
                ? ""
                : string
                    .Join(
                        " ",
                        indexer
                            .Modifiers
                            .Select(m => m.ValueText))
                    + """ """;

        var type
            = TypeReferenceVisitor
                .Render(
                    indexer.Type);

        // An explicitly-implemented interface indexer qualifies the `this` keyword
        // with the interface: `int IBag.this[int i]`. Dropping it silently changes
        // the member from an interface implementation to an ordinary indexer.
        var explicitInterface
            = ExplicitInterfaceVisitor
                .Render(
                    indexer.ExplicitInterfaceSpecifier);

        return $"{modifiers}{type} {explicitInterface}this";
    }

    private static Doc BuildBody(
        IndexerDeclarationSyntax indexer)
    {
        if (HasExpressionBody(indexer))
        {
            return ExpressionBodyDoc
                .IndentedArrowLine(
                    indexer
                        .ExpressionBody!);
        }

        // No expression body and no accessor list = abstract declaration with `;`.
        if (indexer
                .AccessorList is null)
        {
            return new DocText(
                ";");
        }

        return AccessorListVisitor
            .Build(
                indexer.AccessorList);
    }

    private static bool HasExpressionBody(
        IndexerDeclarationSyntax indexer)
        => indexer.ExpressionBody is not null;
}
