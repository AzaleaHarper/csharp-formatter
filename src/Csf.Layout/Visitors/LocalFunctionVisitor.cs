using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a local function declaration — a function-shaped statement
/// inside a block. It follows the same § 4.3 (chop_always parameter list) and
/// § 4.5 (Allman braces) rules as a method; a local function takes no access
/// modifier. Leading/trailing comments and statement separation are the
/// caller's (<see cref="BlockVisitor"/>) responsibility.
/// </summary>
internal static class LocalFunctionVisitor
{
    public static Doc Build(
        LocalFunctionStatementSyntax localFunction)
        => new DocConcat(
            [
                AttributeVisitor
                    .Build(
                        localFunction.AttributeLists),
                new DocText(
                    HeaderText(
                        localFunction)),
                ParameterListVisitor
                    .Build(
                        localFunction.ParameterList),
                ConstraintClauseVisitor
                    .Build(
                        localFunction.ConstraintClauses),
                MethodBodyDoc
                    .BuildBody(
                        localFunction.Body,
                        localFunction.ExpressionBody,
                        localFunction.SemicolonToken),
            ]);

    private static string HeaderText(
        LocalFunctionStatementSyntax localFunction)
    {
        // Modifiers (static / async / unsafe / extern) preserved in author order;
        // ModifierOrderRewriter does not touch local functions.
        var modifiers
            = localFunction.Modifiers.Count == 0
                ? ""
                : string
                    .Join(
                        " ",
                        localFunction
                            .Modifiers
                            .Select(m => m.ValueText))
                    + """ """;

        var returnType
            = TypeReferenceVisitor
                .Render(
                    localFunction.ReturnType);

        var typeParameters
            = TypeParameterVisitor
                .Render(
                    localFunction.TypeParameterList);

        return $"{modifiers}{returnType} {localFunction
            .Identifier
            .IdentifierText()}{typeParameters}";
    }
}
