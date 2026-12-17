using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Renders a node as canonical one-line text: the <c>WithoutTrivia().NormalizeSpacing()</c>
/// idiom, made safe for a verbatim interpolated string.
/// </summary>
/// <remarks>
/// Roslyn's <c>NormalizeWhitespace</c> mis-renders a verbatim interpolated string holding an
/// escaped quote: <c>@$"""{x}"</c> becomes <c>@$" ""{x}"</c>, a space inside the string,
/// which fails the round-trip check. <see cref="SafeNormalizedText"/> swaps each such string
/// for a placeholder identifier before normalizing and restores its exact source text
/// afterwards; for every other node it is the plain idiom.
/// </remarks>
internal static class NormalizedText
{
    /// <summary>
    /// <paramref name="node"/>'s text on one line, trimmed: trivia dropped, spacing
    /// normalized. The plain idiom, for a node that cannot hold a verbatim interpolated
    /// string (a type, a name, a designation); otherwise use <see cref="SafeFlatText"/>.
    /// </summary>
    public static string FlatText(
        SyntaxNode node)
        => PlainNormalizedText(
            node)
            .Trim();

    /// <summary>
    /// The shape <c>NormalizeWhitespace</c> corrupts: a verbatim interpolated string whose text
    /// holds an escaped quote (<c>""</c>). A normal <c>$"..."</c> string, or a verbatim one
    /// without an escaped quote, normalizes correctly.
    /// </summary>
    public static bool IsCorruptingVerbatimInterpolatedString(
        InterpolatedStringExpressionSyntax interpolatedString)
        => interpolatedString
            .StringStartToken
            .IsKind(
                SyntaxKind.InterpolatedVerbatimStringStartToken)
            && interpolatedString
                .Contents
                .OfType<InterpolatedStringTextSyntax>()
                .Any(
                    HasEscapedQuote);

    private static bool HasEscapedQuote(
        InterpolatedStringTextSyntax text)
        => text
            .TextToken
            .Text
            .Contains(
                "\"\"");

    /// <summary>
    /// <see cref="SafeNormalizedText"/>, trimmed: the one-line text of an expression or
    /// statement that may hold a verbatim interpolated string.
    /// </summary>
    public static string SafeFlatText(
        SyntaxNode node)
        => SafeNormalizedText(
            node)
            .Trim();

    /// <summary>
    /// <see cref="SafeNormalizedText"/> as a <see cref="Doc"/>, one <see cref="DocText"/> per
    /// line joined by hard lines so the renderer indents every line: a line comment inside the
    /// node leaves a line break in its text, and spliced into one <see cref="DocText"/> the
    /// next line would start at column zero. A node holding a multi-line token (a verbatim or
    /// raw string) or a multi-line block comment keeps the one-text form, since re-indenting
    /// would change it.
    /// </summary>
    public static Doc SafeNormalizedDoc(
        SyntaxNode node)
    {
        var text
            = SafeNormalizedText(
                node)
                .Trim();

        if (!text
                .Contains(
                    '\n')
            || HasMultiLineTokenOrBlockComment(node))
        {
            return new DocText(
                text);
        }

        var lines
            = text
                .Split(
                    '\n');

        List<Doc> docList
            = new(
                lines.Length * 2);

        for (
            var index = 0;
            index < lines.Length;
            index++)
        {
            if (index > 0)
            {
                docList
                    .Add(
                        DocLine.Hard);
            }

            docList
                .Add(
                    new DocText(
                        lines[index].Trim()));
        }

        return new DocConcat(
            docList);
    }

    private static bool HasMultiLineTokenOrBlockComment(
        SyntaxNode node)
        => node
            .DescendantTokens()
            .Any(
                static token =>
                    token
                        .Text
                        .Contains(
                            '\n'))
            || node
                .DescendantTrivia(
                    descendIntoTrivia: true)
                .Any(
                    static trivia =>
                        trivia
                            .Kind() is not (SyntaxKind.SingleLineCommentTrivia
                                or SyntaxKind.EndOfLineTrivia
                                or SyntaxKind.WhitespaceTrivia)
                        && trivia
                            .ToFullString()
                            .Contains(
                                '\n'));

    /// <summary>
    /// <paramref name="node"/>'s normalized text, each corrupting verbatim interpolated string
    /// restored to its source text.
    /// </summary>
    public static string SafeNormalizedText(
        SyntaxNode node)
    {
        var corrupting
            = node
                .DescendantNodesAndSelf()
                .OfType<InterpolatedStringExpressionSyntax>()
                .Where(
                    IsCorruptingVerbatimInterpolatedString)
                .ToList();

        if (corrupting.Count == 0)
        {
            return PlainNormalizedText(
                node);
        }

        return RestoredNormalizedText(
            corrupting,
            node);
    }

    private static string RestoredNormalizedText(
        List<InterpolatedStringExpressionSyntax> corrupting,
        SyntaxNode node)
    {
        var placeholderBase
            = PlaceholderBase(
                node);

        Dictionary<string, string> substitutions
            = new(
                corrupting.Count);

        var counter
            = 0;

        var syntaxNode
            = node
                .ReplaceNodes(
                    corrupting,
                    (original, _) =>
                        Placeholder(
                            ref counter,
                            original,
                            placeholderBase,
                            substitutions));

        var text
            = PlainNormalizedText(
                syntaxNode);

        // Longest key first: the placeholders share a base, so `{base}1` is a prefix of
        // `{base}10` and replacing it first would corrupt the eleventh string.
        foreach (var substitution in substitutions
                .OrderByDescending(
                    s =>
                        s
                            .Key
                            .Length))
        {
            text
                = text
                    .Replace(
                        substitution.Key,
                        substitution.Value);
        }

        return text;
    }

    /// <summary>
    /// A placeholder root absent from the node's source, so restoring it cannot touch
    /// unrelated text.
    /// </summary>
    private static string PlaceholderBase(
        SyntaxNode node)
    {
        var sourceText
            = node
                .ToFullString();

        var placeholderBase
            = "__CsfInterpolationPlaceholder__";

        while (sourceText.Contains(placeholderBase))
        {
            placeholderBase
                += "9";
        }

        return placeholderBase;
    }

    private static IdentifierNameSyntax Placeholder(
        ref int counter,
        InterpolatedStringExpressionSyntax original,
        string placeholderBase,
        Dictionary<string, string> substitutions)
    {
        var placeholder
            = $"{placeholderBase}{counter++}";

        substitutions[placeholder]
            = original
                .WithoutTrivia()
                .ToFullString();

        return SyntaxFactory
            .IdentifierName(
                placeholder)
            .WithTriviaFrom(
                original);
    }

    private static string PlainNormalizedText(
        SyntaxNode node)
        => node
            .WithoutTrivia()
            .NormalizeSpacing()
            .ToFullString();
}
