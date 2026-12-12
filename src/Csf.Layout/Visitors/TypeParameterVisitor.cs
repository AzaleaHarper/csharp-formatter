using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Central renderer for type-parameter declaration lists — the <c>&lt;T, U&gt;</c>
/// segment on generic classes, structs, records, methods, and delegates. Spec
/// § 4.3 (fits-or-chop, not chop_always); inline form via <see cref="Render"/>
/// covers every shape encountered in practice — multi-line generic param lists
/// are rare.
/// </summary>
/// <remarks>
/// Plan 2 / Task 20. Consolidates the <c>NormalizeWhitespace().ToFullString().Trim()</c>
/// pattern that <see cref="TypeVisitor"/>, <see cref="MethodVisitor"/>, and
/// <see cref="DelegateVisitor"/> were duplicating.
/// </remarks>
internal static class TypeParameterVisitor
{
    /// <summary>
    /// The list as a Doc: the text <see cref="Render"/> gives while it fits, otherwise one
    /// type parameter per line one level in, the closing <c>&gt;</c> on the last one's
    /// line (spec § 4.3 fits-or-chop; wrap to 80, plan family 2). A list of one type
    /// parameter, and a list holding a comment, stay the text they always were: a list of
    /// one never chops (her rulings, 2026-12-12, as <see cref="TypeArgumentListDoc.CanChop"/>).
    /// </summary>
    public static Doc Build(
        TypeParameterListSyntax? list)
    {
        if (list is null
            || list.Parameters.Count < 2
            || SemanticContext.InFlatInterpolationHole
            || !CommentVisitor
                .HasNothingButWhitespaceInside(
                    list))
        {
            return new DocText(
                Render(
                    list));
        }

        var parameterDocs
            = list
                .Parameters
                .Select(
                    parameter =>
                        (Doc)new DocText(
                            parameter
                                .WithoutTrivia()
                                .NormalizeSpacing()
                                .ToFullString()
                                .Trim()))
                .ToList();

        return new DocGroup(
            new DocIfBreak(
                WhenBroken: ArgumentListVisitor
                    .BuildChopped(
                        argumentDocs: parameterDocs,
                        brackets: (
                            "<",
                            ">"),
                        closeLeading: DocEmpty.Instance,
                        linePrefix: "",
                        openParenTrailing: DocEmpty.Instance,
                        separatorComments: parameterDocs
                            .Select(_ => (Doc)DocEmpty.Instance)
                            .ToList()),
                WhenFlat: new DocText(
                    Render(
                        list))));
    }

    public static string Render(
        TypeParameterListSyntax? list)
        => list is null
            ? ""
            : list
                .WithoutTrivia()
                .NormalizeSpacing()
                .ToFullString()
                .Trim();
}
