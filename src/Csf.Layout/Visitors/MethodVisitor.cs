using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a method declaration: the chopped parameter list and one constraint
/// clause per line (spec § 3) and the body shape of <see cref="MethodBodyDoc"/> (spec § 5,
/// § 6).
/// </summary>
internal static class MethodVisitor
{
    public static Doc Build(
        MethodDeclarationSyntax method)
    {
        return new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        method),
                AttributeVisitor
                    .Build(
                        method
                            .AttributeLists),
                new DocText(
                    HeaderText(
                        method)),
                ParameterListVisitor
                    .Build(
                        method
                            .ParameterList),
                ConstraintClauseVisitor
                    .Build(
                        method
                            .ConstraintClauses),
                MethodBodyDoc
                    .Build(
                        method),
                CommentVisitor
                    .BuildTrailing(
                        method),
            ]);
    }

    private static string HeaderText(
        MethodDeclarationSyntax method)
    {
        // Modifiers in tree order; ModifierOrderRewriter has already sorted them.
        var modifiers
            = method.Modifiers.Count == 0
                ? ""
                : string
                    .Join(
                        " ",
                        method
                            .Modifiers
                            .Select(
                                m => m
                                    .ValueText))
                    + """ """;

        // The central renderers keep canonicalisation (`int[,]`, not `int[, ]`) consistent
        // across visitors.
        var returnType
            = TypeReferenceVisitor
                .Render(
                    method
                        .ReturnType);

        var typeParameters
            = TypeParameterVisitor
                .Render(
                    method
                        .TypeParameterList);

        var explicitInterface
            = ExplicitInterfaceVisitor
                .Render(
                    method
                        .ExplicitInterfaceSpecifier);

        var identifier
            = method
                .Identifier
                .IdentifierText();

        return $"{modifiers}{returnType} {explicitInterface}{identifier}{typeParameters}";
    }
}
