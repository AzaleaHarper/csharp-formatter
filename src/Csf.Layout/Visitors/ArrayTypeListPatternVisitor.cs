using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a typed list pattern that Roslyn parses as an
/// <see cref="ArrayTypeSyntax"/> — the <c>int[] [1, 2, ..]</c> shape of
/// <c>value is int[] [1, 2, ..]</c>. Roslyn tolerates the construct by treating the
/// element list as a second array-rank specifier carrying real size expressions
/// rather than the omitted sizes of a plain <c>int[]</c>.
/// </summary>
/// <remarks>
/// Plan 4 Task 24g gap 3. The list portion chops one element per line, Allman-bracketed
/// — identical to the standalone <see cref="ListPatternSyntax"/> chop in
/// <see cref="PatternVisitor"/>. The element-type rank specifiers (the plain <c>[]</c>
/// of <c>int[]</c>) stay inline on the header line; only the element-bearing rank
/// specifier chops.
/// </remarks>
internal static class ArrayTypeListPatternVisitor
{
    public static Doc Build(
        ArrayTypeSyntax array)
    {
        // The leading rank specifiers are the plain `[]` of the element type and stay
        // inline; the final rank specifier carries the list-pattern elements and chops.
        var headerText
            = TypeReferenceVisitor
                .Render(
                    array.ElementType);

        var inlineRankCount
            = array.RankSpecifiers.Count - 1;

        for (
            var index = 0;
            index < inlineRankCount;
            index++)
        {
            headerText
                += "[]";
        }

        var arrayRankSpecifierSyntax
            = array
                .RankSpecifiers[^1];

        return new DocConcat(
            [
                new DocText(
                    headerText),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "["),
                new DocIndent(
                    1,
                    BuildElements(
                        arrayRankSpecifierSyntax)),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "]"),
            ]);
    }

    private static DocConcat BuildElements(
        ArrayRankSpecifierSyntax listRank)
    {
        List<Doc> docList
            = new(
                listRank.Sizes.Count * 3);

        for (
            var index = 0;
            index < listRank.Sizes.Count;
            index++)
        {
            var isLast
                = index
                    == listRank.Sizes.Count - 1;

            docList
                .Add(
                    new DocLine(
                        LineMode.Hard));

            docList
                .Add(
                    ExpressionVisitor
                        .Build(
                            listRank
                                .Sizes[index]));

            if (!isLast)
            {
                docList
                    .Add(
                        new DocText(
                            ","));
            }
        }

        return new DocConcat(
            docList);
    }

    /// <summary>
    /// True when <paramref name="type"/> is an array type whose final rank specifier
    /// carries real element expressions (a list pattern) rather than omitted sizes.
    /// </summary>
    public static bool IsArrayTypeListPattern(
        TypeSyntax type)
        => type is ArrayTypeSyntax array
            && HasElementBearingRank(
                array);

    private static bool HasElementBearingRank(
        ArrayTypeSyntax array)
        => array.RankSpecifiers.Count > 0
            && HasRealSize(
                array
                    .RankSpecifiers[^1]);

    private static bool HasRealSize(
        ArrayRankSpecifierSyntax rankSpecifier)
        => rankSpecifier
            .Sizes
            .Any(size => size is not OmittedArraySizeExpressionSyntax);
}
