using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for an indexer: the bracketed parameter list chops one per line
/// (spec § 3); an expression body puts <c>=&gt;</c> on its own line and accessors take
/// Allman braces (spec § 6).
/// </summary>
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
                        indexer
                            .AttributeLists),
                new DocText(
                    HeaderText(
                        indexer)),
                ParameterListVisitor
                    .Build(
                        indexer
                            .ParameterList),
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
        var modifiers
            = indexer.Modifiers.Count == 0
                ? ""
                : string
                    .Join(
                        " ",
                        indexer
                            .Modifiers
                            .Select(
                                m => m
                                    .ValueText))
                    + """ """;

        var type
            = TypeReferenceVisitor
                .Render(
                    indexer
                        .Type);

        var explicitInterface
            = ExplicitInterfaceVisitor
                .Render(
                    indexer
                        .ExplicitInterfaceSpecifier);

        return $"{modifiers}{type} {explicitInterface}this";
    }

    private static Doc BuildBody(
        IndexerDeclarationSyntax indexer)
    {
        if (HasExpressionBody(
            indexer))
        {
            return ExpressionBodyDoc
                .IndentedArrowLine(
                    indexer
                        .ExpressionBody!);
        }

        if (indexer
                .AccessorList is null)
        {
            return new DocText(
                ";");
        }

        return AccessorListVisitor
            .Build(
                indexer
                    .AccessorList);
    }

    private static bool HasExpressionBody(
        IndexerDeclarationSyntax indexer)
        => indexer
            .ExpressionBody is not null;
}
