using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a delegate declaration: the parameter list chops one per
/// line and each <c>where</c> constraint takes its own line (spec § 3); attribute
/// lists sit on their own lines above it (spec § 6).
/// </summary>
internal static class DelegateVisitor
{
    /// <summary>
    /// Builds a top-level delegate, with the trailing hard line that
    /// <see cref="BuildAsMember"/> leaves to the enclosing type.
    /// </summary>
    public static Doc Build(
        DelegateDeclarationSyntax @delegate)
        => new DocConcat(
            [
                BuildAsMember(
                    @delegate),
                DocLine.Hard
            ]);

    public static Doc BuildAsMember(
        DelegateDeclarationSyntax @delegate)
        => new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        @delegate),
                AttributeVisitor
                    .Build(
                        @delegate
                            .AttributeLists),
                new DocText(
                    HeaderText(
                        @delegate)),
                ParameterListVisitor
                    .Build(
                        @delegate
                            .ParameterList),
                ConstraintClauseVisitor
                    .Build(
                        @delegate
                            .ConstraintClauses),
                new DocText(
                    ";"),
                CommentVisitor
                    .BuildTrailing(
                        @delegate),
            ]);

    private static string HeaderText(
        DelegateDeclarationSyntax @delegate)
    {
        var modifiers
            = @delegate.Modifiers.Count == 0
                ? ""
                : string
                    .Join(
                        " ",
                        @delegate
                            .Modifiers
                            .Select(
                                m => m
                                    .ValueText))
                    + """ """;

        var returnType
            = TypeReferenceVisitor
                .Render(
                    @delegate
                        .ReturnType);

        var identifier
            = @delegate
                .Identifier
                .IdentifierText();

        var typeParameters
            = TypeParameterVisitor
                .Render(
                    @delegate
                        .TypeParameterList);

        return $"{modifiers}delegate {returnType} {identifier}{typeParameters}";
    }
}
