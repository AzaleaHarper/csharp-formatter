using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a local function: the chopped parameter list (spec § 3) and Allman
/// body (spec § 5) of a method.
/// </summary>
internal static class LocalFunctionVisitor
{
    public static Doc Build(
        LocalFunctionStatementSyntax localFunction)
        => new DocConcat(
            [
                AttributeVisitor
                    .Build(
                        localFunction
                            .AttributeLists),
                new DocText(
                    HeaderText(
                        localFunction)),
                ParameterListVisitor
                    .Build(
                        localFunction
                            .ParameterList),
                ConstraintClauseVisitor
                    .Build(
                        localFunction
                            .ConstraintClauses),
                MethodBodyDoc
                    .BuildBody(
                        localFunction
                            .Body,
                        localFunction
                            .ExpressionBody,
                        localFunction
                            .SemicolonToken),
            ]);

    private static string HeaderText(
        LocalFunctionStatementSyntax localFunction)
    {
        // Author order: ModifierOrderRewriter does not visit local functions.
        var modifiers
            = localFunction.Modifiers.Count == 0
                ? ""
                : string
                    .Join(
                        " ",
                        localFunction
                            .Modifiers
                            .Select(
                                m => m
                                    .ValueText))
                    + """ """;

        var returnType
            = TypeReferenceVisitor
                .Render(
                    localFunction
                        .ReturnType);

        var typeParameters
            = TypeParameterVisitor
                .Render(
                    localFunction
                        .TypeParameterList);

        return $"{modifiers}{returnType} {localFunction
            .Identifier
            .IdentifierText()}{typeParameters}";
    }
}
