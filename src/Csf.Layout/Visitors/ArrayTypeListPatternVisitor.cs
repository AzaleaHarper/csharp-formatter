using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a typed list pattern, <c>value is int[] [1, 2, ..]</c>, chopping
/// the elements as <see cref="PatternVisitor"/> chops a list pattern.
/// </summary>
/// <remarks>
/// Roslyn parses the construct as an <see cref="ArrayTypeSyntax"/> whose last rank
/// specifier carries real size expressions in place of the omitted sizes of a plain
/// <c>int[]</c>; the earlier rank specifiers belong to the element type.
/// </remarks>
internal static class ArrayTypeListPatternVisitor
{
    public static Doc Build(
        ArrayTypeSyntax array)
    {
        var headerText
            = TypeReferenceVisitor.Render(
                array.ElementType);

        var inlineRankCount
            = array
                .RankSpecifiers
                .Count
            - 1;

        for (
            var index = 0;
            index < inlineRankCount;
            index++)
        {
            headerText
                += "[]";
        }

        var arrayRankSpecifierSyntax
            = array.RankSpecifiers[^1];

        return new DocConcat(
            [
                new DocText(
                    headerText),
                DocLine.Hard,
                new DocText(
                    "["),
                new DocIndent(
                    1,
                    BuildElements(
                        arrayRankSpecifierSyntax)),
                DocLine.Hard,
                new DocText(
                    "]"),
            ]);
    }

    private static DocConcat BuildElements(
        ArrayRankSpecifierSyntax listRank)
    {
        List<Doc> docList
            = new(
                listRank
                    .Sizes
                    .Count
                    * 3);

        for (
            var index = 0;
            index
                < listRank
                    .Sizes
                    .Count;
            index++)
        {
            var isLast
                = index
                == listRank
                    .Sizes
                    .Count
                    - 1;

            docList
                .Add(
                    DocLine.Hard);

            docList
                .Add(
                    ExpressionVisitor.Build(
                        listRank.Sizes[index]));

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
    /// True when <paramref name="type"/> is an array type whose last rank specifier carries
    /// real element expressions rather than omitted sizes.
    /// </summary>
    public static bool IsArrayTypeListPattern(
        TypeSyntax type)
        => type is ArrayTypeSyntax array
        && HasElementBearingRank(
            array);

    private static bool HasElementBearingRank(
        ArrayTypeSyntax array)
        => array
            .RankSpecifiers
            .Count
        > 0
        && HasRealSize(
            array.RankSpecifiers[^1]);

    private static bool HasRealSize(
        ArrayRankSpecifierSyntax rankSpecifier)
        => rankSpecifier
            .Sizes
            .Any(
                size => size is not OmittedArraySizeExpressionSyntax);
}
