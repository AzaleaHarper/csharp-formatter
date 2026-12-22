using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a declaration expression (<c>var (a, b)</c> as a
/// deconstruction target, or <c>out var x</c>). A parenthesized designation with two
/// or more items chops one per line hugged to its parentheses like a tuple, the first
/// beside <c>(</c> and each later one lined up with it, or with <c>(</c> ending the line
/// where lining up would pass the width (spec § 3); every other designation renders inline.
/// </summary>
internal static class DeclarationExpressionVisitor
{
    public static Doc Build(
        DeclarationExpressionSyntax declaration)
    {
        if (IsChoppedParenthesizedDesignation(
            declaration))
        {
            return BuildChoppedDesignation(
                declaration);
        }

        return BuildInline(
            declaration);
    }

    private static bool IsChoppedParenthesizedDesignation(
        DeclarationExpressionSyntax declaration)
        => declaration.Designation is ParenthesizedVariableDesignationSyntax parenthesized
        && parenthesized
            .Variables
            .Count
            >= 2;

    private static DocConcat BuildChoppedDesignation(
        DeclarationExpressionSyntax declaration)
    {
        var typeText
            = NormalizedText.FlatText(
                declaration.Type);

        var parenthesizedVariableDesignationSyntax
            = (ParenthesizedVariableDesignationSyntax)declaration.Designation;

        var designatorDocs
            = parenthesizedVariableDesignationSyntax
                .Variables
                .Select(
                    BuildDesignator)
                .ToList();

        // Hugged like a tuple, or `(` ending the line where lining up would pass the width.
        return new DocConcat(
            [
                new DocText(
                    $"{typeText} ("),
                new DocFirstFit(
                    Preferred: new DocAlign(
                        BuildChoppedItems(
                            designatorDocs,
                            firstOnOpenLine: true)),
                    Fallback: new DocIndent(
                        1,
                        BuildChoppedItems(
                            designatorDocs,
                            firstOnOpenLine: false))),
            ]);
    }

    private static Doc BuildDesignator(
        VariableDesignationSyntax designator)
        => new DocText(
            NormalizedText.FlatText(
                designator));

    private static DocConcat BuildChoppedItems(
        List<Doc> designatorDocs,
        bool firstOnOpenLine)
    {
        List<Doc> docList
            = new(
                designatorDocs.Count * 3
                    + 1);

        for (
            var index = 0;
            index < designatorDocs.Count;
            index++)
        {
            var isLast
                = index
                == designatorDocs.Count - 1;

            if (index > 0
                || !firstOnOpenLine)
            {
                docList
                    .Add(
                        DocLine.Hard);
            }

            docList
                .Add(
                    designatorDocs[index]);

            docList
                .Add(
                    new DocText(
                        isLast
                            ? ")"
                            : ","));
        }

        return new DocConcat(
            docList);
    }

    private static DocText BuildInline(
        DeclarationExpressionSyntax declaration)
        => new DocText(
            NormalizedText.FlatText(
                declaration));
}
