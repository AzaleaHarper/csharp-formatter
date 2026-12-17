using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for operator and conversion-operator declarations: the chopped parameter
/// list (spec § 3) and the body shape of <see cref="MethodBodyDoc"/> (spec § 5).
/// </summary>
internal static class OperatorVisitor
{
    public static Doc Build(
        BaseMethodDeclarationSyntax @operator)
    {
        return new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        @operator),
                AttributeVisitor
                    .Build(
                        @operator
                            .AttributeLists),
                new DocText(
                    HeaderText(
                        @operator)),
                ParameterListVisitor
                    .Build(
                        @operator
                            .ParameterList),
                MethodBodyDoc
                    .Build(
                        @operator),
                CommentVisitor
                    .BuildTrailing(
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
            _ => throw new NotImplementedException(
                $"operator kind {@operator.GetType().Name} is not supported"),
        };

    private static string ConversionOperatorHeaderText(
        ConversionOperatorDeclarationSyntax @operator)
    {
        var modifiers
            = ModifierPrefix(
                @operator
                    .Modifiers);

        var implicitOrExplicit
            = @operator
                .ImplicitOrExplicitKeyword
                .ValueText;

        var explicitInterface
            = ExplicitInterfaceVisitor
                .Render(
                    @operator
                        .ExplicitInterfaceSpecifier);

        var @checked
            = CheckedPrefix(
                @operator
                    .CheckedKeyword);

        var targetType
            = TypeReferenceVisitor
                .Render(
                    @operator
                        .Type);

        return $"{modifiers}{implicitOrExplicit} {explicitInterface}operator {@checked}{targetType}";
    }

    private static string OperatorHeaderText(
        OperatorDeclarationSyntax @operator)
    {
        var modifiers
            = ModifierPrefix(
                @operator
                    .Modifiers);

        var returnType
            = TypeReferenceVisitor
                .Render(
                    @operator
                        .ReturnType);

        var explicitInterface
            = ExplicitInterfaceVisitor
                .Render(
                    @operator
                        .ExplicitInterfaceSpecifier);

        var @checked
            = CheckedPrefix(
                @operator
                    .CheckedKeyword);

        var operatorToken
            = @operator
                .OperatorToken
                .ValueText;

        return $"{modifiers}{returnType} {explicitInterface}operator {@checked}{operatorToken}";
    }

    private static string ModifierPrefix(
        SyntaxTokenList modifiers)
        => modifiers.Count == 0
            ? ""
            : string.Join(" ", modifiers.Select(m => m.ValueText)) + """ """;

    private static string CheckedPrefix(
        SyntaxToken checkedKeyword)
        => checkedKeyword
            .IsKind(
                SyntaxKind.CheckedKeyword)
            ? "checked "
            : "";
}
