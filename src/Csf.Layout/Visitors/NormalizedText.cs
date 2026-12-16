using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Interpolation-safe replacement for the
/// <c>WithoutTrivia().NormalizeWhitespace().ToFullString()</c> idiom that most leaf
/// visitor sites use to render a node as canonical inline text.
/// </summary>
/// <remarks>
/// Roslyn's <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/> mis-renders a VERBATIM
/// interpolated string whose text contains an escaped quote — <c>@$"""{x}"</c> becomes
/// <c>@$" ""{x}"</c>, injecting a space INSIDE the string and changing its content
/// (issue #238 / #241). The injected space fails the round-trip safety check, so any site
/// that normalizes a node containing that construct errors and keeps the file original.
/// <para>
/// <see cref="SafeNormalizedText"/> is byte-identical to the plain idiom for every node
/// that does NOT contain the corrupting construct — the overwhelming majority. When the
/// node DOES contain one, each corrupting interpolated string is swapped for a synthetic
/// placeholder identifier (which normalizes cleanly), the surrounding node is normalized,
/// then the placeholder is restored to the interpolated string's exact verbatim source.
/// The result preserves the author's exact string content, so it round-trips. This mirrors
/// <see cref="BinaryExpressionVisitor"/>'s structural diversion, but yields a string for
/// the many sites that splice text into a <c>DocText</c> rather than a <c>Doc</c> (those
/// sites have no <c>DocRenderer</c> reference; <see cref="Csf.Layout"/> only produces the
/// Doc IR). Holes inside the restored string keep the author's spelling rather than being
/// re-normalized, which both round-trips and matches the common simple-hole case exactly.
/// </para>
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
    /// The corrupting shape (issue #238 / #241): a VERBATIM interpolated string
    /// (<c>@$"</c> / <c>$@"</c> — its <c>StringStartToken</c> is an
    /// <see cref="SyntaxKind.InterpolatedVerbatimStringStartToken"/>) whose text contains
    /// an escaped quote (<c>""</c>). A normal <c>$"..."</c> string, or a verbatim string
    /// with no escaped quote, normalizes correctly and is not diverted.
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
    /// <see cref="SafeNormalizedText"/> as a <see cref="Doc"/> that keeps a line comment
    /// inside the node from pulling the next line out of place. A node with a
    /// <c>// comment</c> between its tokens (<c>[Obsolete] // note</c>, then <c>int x</c>)
    /// normalizes to text with a line break after the comment; spliced into one
    /// <see cref="DocText"/>, the next line would start at column zero instead of the
    /// node's indent. Here each line becomes its own <see cref="DocText"/>, joined by hard
    /// lines, so the renderer indents every line. Only when every line break is layout: a
    /// node holding a multi-line token (a verbatim or raw string) or a multi-line block
    /// comment keeps the one-text form, since re-indenting would change it.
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
                        new DocLine(
                            LineMode.Hard));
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
                        !trivia
                            .IsKind(
                                SyntaxKind.SingleLineCommentTrivia)
                        && !trivia
                            .IsKind(
                                SyntaxKind.EndOfLineTrivia)
                        && !trivia
                            .IsKind(
                                SyntaxKind.WhitespaceTrivia)
                        && trivia
                            .ToFullString()
                            .Contains(
                                '\n'));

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

        // Restore LONGEST KEY FIRST. Placeholders share a common base (`{base}0 … {base}10`),
        // so a shorter key (`{base}1`) is a prefix of a longer one (`{base}10`). Replacing in
        // insertion order would substitute `{base}1` while `{base}10` is still present, matching
        // inside it and corrupting the 11th-plus string. Descending key length replaces the
        // longer placeholder first, eliminating the prefix collision (#241 review).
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
    /// A placeholder identifier root guaranteed not to collide with any identifier already
    /// in the rendered node — so restoring it cannot corrupt unrelated text. The fixed root
    /// is extended with extra digits until it is absent from the node's source.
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
