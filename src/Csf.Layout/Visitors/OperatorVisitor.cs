using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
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
/// conversion operators. Both may carry a C# 11 <c>checked</c> between <c>operator</c>
/// and that segment (<c>operator checked +</c>, <c>explicit operator checked int</c>) and
/// an explicit interface before <c>operator</c> (<c>static S IAdd&lt;S&gt;.operator +</c>);
/// the header dropped both until 2026-12-16, and the round-trip token count caught the
/// loss. <see cref="HeaderText"/> dispatches on the syntax kind.
/// Statement bodies and expression bodies throw <see cref="NotImplementedException"/>
/// until Phase C / Task 11 lands <c>BlockVisitor</c>.
/// </remarks>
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
                        @operator.AttributeLists),
                new DocText(
                    HeaderText(
                        @operator)),
                ParameterListVisitor
                    .Build(
                        @operator.ParameterList),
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
            ConversionOperatorDeclarationSyntax conversionOperator =>
                ConversionOperatorHeaderText(
                    conversionOperator),
            OperatorDeclarationSyntax operatorDecl => OperatorHeaderText(
                operatorDecl),
            _ =>
                throw new NotImplementedException(
                    $"operator kind {@operator.GetType().Name} is not supported"),
        };

    private static string ConversionOperatorHeaderText(
        ConversionOperatorDeclarationSyntax @operator)
    {
        // Header: `[modifiers] [implicit|explicit] [I.]operator [checked] [target-type]`.
        var modifiers
            = ModifierPrefix(
                @operator.Modifiers);

        var implicitOrExplicit
            = @operator
                .ImplicitOrExplicitKeyword
                .ValueText;

        var explicitInterface
            = ExplicitInterfaceVisitor
                .Render(
                    @operator.ExplicitInterfaceSpecifier);

        var @checked
            = CheckedPrefix(
                @operator.CheckedKeyword);

        var targetType
            = TypeReferenceVisitor
                .Render(
                    @operator.Type);

        return $"{modifiers}{implicitOrExplicit} {explicitInterface}operator {@checked}{targetType}";
    }

    private static string OperatorHeaderText(
        OperatorDeclarationSyntax @operator)
    {
        // Header: `[modifiers] [return-type] [I.]operator [checked] [op-token]`.
        var modifiers
            = ModifierPrefix(
                @operator.Modifiers);

        var returnType
            = TypeReferenceVisitor
                .Render(
                    @operator.ReturnType);

        var explicitInterface
            = ExplicitInterfaceVisitor
                .Render(
                    @operator.ExplicitInterfaceSpecifier);

        var @checked
            = CheckedPrefix(
                @operator.CheckedKeyword);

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

    // `checked ` for a checked operator (`operator checked +`, `explicit operator checked
    // int`); empty when the declaration has no `checked` keyword (the token is `None`).
    private static string CheckedPrefix(
        SyntaxToken checkedKeyword)
        => checkedKeyword
            .IsKind(
                SyntaxKind.CheckedKeyword)
            ? "checked "
            : "";
}
