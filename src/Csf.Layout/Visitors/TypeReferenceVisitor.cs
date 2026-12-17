using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Renders a type reference: <see cref="Render"/> gives its text, <see cref="Build"/> a Doc
/// in which each generic argument list of two or more and each tuple type fits or chops
/// (spec § 3).
/// </summary>
internal static class TypeReferenceVisitor
{
    /// <summary>
    /// The type as a Doc: the text <see cref="Render"/> gives, except that each generic
    /// argument list that can chop and each tuple type is a fits-or-chop group; an outer list
    /// chops first, an inner one only if its line still does not fit.
    /// </summary>
    public static Doc Build(
        TypeSyntax type)
        => HoldsAList(
            type)
            ? BuildWithLists(
                type)
            : new DocText(
                Render(
                    type));

    private static Doc BuildWithLists(
        TypeSyntax type)
        => type switch
        {
            GenericNameSyntax generic
                when TypeArgumentListDoc
                    .HoldsAChop(
                        generic
                            .TypeArgumentList)
                => new DocConcat(
                    [
                        new DocText(
                            generic
                                .Identifier
                                .Text),
                        TypeArgumentListDoc
                            .Build(
                                generic
                                    .TypeArgumentList),
                    ]),
            QualifiedNameSyntax qualified => new DocConcat(
                [
                    Build(
                        qualified
                            .Left),
                    new DocText(
                        "."),
                    Build(
                        qualified
                            .Right),
                ]),
            AliasQualifiedNameSyntax aliasQualified => new DocConcat(
                [
                    new DocText(
                        $"{aliasQualified.Alias.Identifier.Text}::"),
                    Build(
                        aliasQualified
                            .Name),
                ]),
            NullableTypeSyntax nullable => new DocConcat(
                [
                    Build(
                        nullable
                            .ElementType),
                    new DocText(
                        "?"),
                ]),
            ArrayTypeSyntax array => new DocConcat(
                [
                    Build(
                        array
                            .ElementType),
                    new DocText(
                        RankText(
                            array)),
                ]),
            TupleTypeSyntax tuple
                when TupleTypeDoc
                    .CanChop(
                        tuple)
                => TupleTypeDoc
                    .Build(
                        tuple),
            PointerTypeSyntax pointer => new DocConcat(
                [
                    Build(
                        pointer
                            .ElementType),
                    new DocText(
                        "*"),
                ]),
            _ => new DocText(
                Render(
                    type)),
        };

    /// <summary>
    /// True when <paramref name="type"/> holds a list that can chop: a generic argument list
    /// of two or more (<see cref="TypeArgumentListDoc.CanChop"/>) or a tuple type
    /// (<see cref="TupleTypeDoc.CanChop"/>), at any depth.
    /// </summary>
    public static bool HoldsAList(
        TypeSyntax type)
        => type
            .DescendantNodesAndSelf()
            .Any(
                node => node is TypeArgumentListSyntax typeArguments
                    && TypeArgumentListDoc
                        .CanChop(
                            typeArguments)
                    || node is TupleTypeSyntax tuple
                        && TupleTypeDoc
                            .CanChop(
                                tuple));

    public static string Render(
        TypeSyntax type)
        => type switch
        {
            // NormalizeWhitespace writes `int[, ]`; spec § 9 wants no space inside `[]`.
            ArrayTypeSyntax array => RenderArray(
                array),
            _ => NormalizedText
                .FlatText(
                    type),
        };

    private static string RenderArray(
        ArrayTypeSyntax array)
        => Render(array.ElementType) + RankText(array);

    private static string RankText(
        ArrayTypeSyntax array)
    {
        System.Text.StringBuilder stringBuilder
            = new();

        foreach (var rankSpecifier in array
            .RankSpecifiers)
        {
            stringBuilder
                .Append(
                    '[')
                .Append(
                    ',',
                    rankSpecifier.Sizes.Count - 1)
                .Append(
                    ']');
        }

        return stringBuilder
            .ToString();
    }
}
