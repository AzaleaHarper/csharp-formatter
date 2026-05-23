using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for operator declarations — both arithmetic / unary / comparison
/// operators (<see cref="OperatorDeclarationSyntax"/>, e.g. <c>operator +</c>) and
/// conversion operators (<see cref="ConversionOperatorDeclarationSyntax"/>, e.g.
/// <c>implicit operator int</c>). Spec § 4.3 (chop_always parameter list), § 4.5
/// (Allman braces), § 4.6 (block-bodied only — expression bodies are rejected).
/// </summary>
/// <remarks>
/// The two header shapes differ only in the "what comes after <c>operator</c>" segment:
/// the symbolic operator token for arithmetic/unary/comparison; the target type for
/// conversion operators. <see cref="HeaderText"/> dispatches on the syntax kind.
/// Statement bodies and expression bodies throw <see cref="NotImplementedException"/>
/// until Phase C / Task 11 lands <c>BlockVisitor</c>.
/// </remarks>
internal static class OperatorVisitor
{
    public static Doc Build(
        BaseMethodDeclarationSyntax @operator)
    {
        MethodBodyDoc.RejectExpressionBody(
            @operator,
            "operators");

        return new DocConcat(
            [
                CommentVisitor.BuildLeading(
                    @operator),
                AttributeVisitor.Build(
                    @operator
                        .AttributeLists),
                new DocText(
                    HeaderText(
                        @operator)),
                ParameterListVisitor.Build(
                    @operator
                        .ParameterList),
                MethodBodyDoc.Build(
                    @operator),
                CommentVisitor.BuildTrailing(
                    @operator),
            ]);
    }

    private static string HeaderText(
        BaseMethodDeclarationSyntax @operator)
        => @operator switch
        {
            ConversionOperatorDeclarationSyntax conversionOperator => ConversionOperatorHeaderText(
                conversionOperator),
            OperatorDeclarationSyntax operatorDecl => OperatorHeaderText(
                operatorDecl),
            _ => throw new NotImplementedException($"operator kind {@operator.GetType().Name} is not supported"),
        };

    private static string ConversionOperatorHeaderText(
        ConversionOperatorDeclarationSyntax @operator)
    {
        // Header: `[modifiers] [implicit|explicit] operator [target-type]`.
        var modifiers
            = ModifierPrefix(
                @operator
                    .Modifiers);

        var implicitOrExplicit
            = @operator
                .ImplicitOrExplicitKeyword
                .ValueText;

        var targetType
            = TypeReferenceVisitor.Render(
                @operator
                    .Type);

        return $"{modifiers}{implicitOrExplicit} operator {targetType}";
    }

    private static string ModifierPrefix(
        SyntaxTokenList modifiers)
        => modifiers.Count == 0
            ? ""
            : string.Join(" ", modifiers.Select(m => m.ValueText)) + """ """;

    private static string OperatorHeaderText(
        OperatorDeclarationSyntax @operator)
    {
        // Header: `[modifiers] [return-type] operator [op-token]`.
        var modifiers
            = ModifierPrefix(
                @operator
                    .Modifiers);

        var returnType
            = TypeReferenceVisitor.Render(
                @operator
                    .ReturnType);

        var operatorToken
            = @operator
                .OperatorToken
                .ValueText;

        return $"{modifiers}{returnType} operator {operatorToken}";
    }
}
