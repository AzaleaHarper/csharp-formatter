using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Rewrites a regular string literal longer than 80 columns into a single-line raw string
/// literal when that drops escapes (spec § 12).
/// </summary>
/// <remarks>
/// <para>
/// "Long" is the literal's own source-text length, never its column on the input line: the
/// semantic pipeline runs on the unformatted tree and the layout engine reflows every line
/// afterwards, so a column-based test would decide differently on raw and on formatted input
/// and <c>format(format(x)) == format(x)</c> would fail.
/// </para>
/// <para>
/// Only a literal with an escape the raw form spells as the plain character (<c>\"</c>,
/// <c>\\</c>, <c>\'</c>) and no other converts: a plain one would gain four quotes and
/// nothing else, and a <c>\u</c>, <c>\U</c> or <c>\x</c> escape written raw may be invisible or
/// a character its author chose not to type. A value with a control character cannot be a
/// single-line raw literal (a newline would need the multi-line form), nor can one that starts
/// or ends with <c>"</c>, where the quote would merge with the fence. The rewriter needs no
/// <see cref="SemanticModel"/>; it lives in the semantic pipeline beside the other string
/// rewrites.
/// </para>
/// </remarks>
public sealed class LongStringToRawRewriter
    : CSharpSyntaxRewriter
{
    private const int ColumnBudget
        = 80;

    private const int MinimumFenceLength
        = 3;

    public override SyntaxNode? VisitLiteralExpression(
        LiteralExpressionSyntax node)
    {
        if (!IsConvertibleStringLiteral(
            node))
        {
            return base
                .VisitLiteralExpression(
                    node);
        }

        return node
            .WithToken(
                BuildRawStringToken(
                    node
                        .Token));
    }

    private static bool IsConvertibleStringLiteral(
        LiteralExpressionSyntax literal)
    {
        if (!literal
            .IsKind(
                SyntaxKind.StringLiteralExpression))
        {
            return false;
        }

        var syntaxToken
            = literal
                .Token;

        // A raw literal is also a StringLiteralExpression; only the token kind tells them apart.
        if (!syntaxToken
            .IsKind(
                SyntaxKind.StringLiteralToken))
        {
            return false;
        }

        if (IsVerbatim(
            syntaxToken))
        {
            return false;
        }

        if (!ExceedsColumnBudget(
            syntaxToken))
        {
            return false;
        }

        if (!HoldsOnlyEscapesTheRawFormDrops(
            syntaxToken))
        {
            return false;
        }

        return ValueIsRawRepresentable(
            syntaxToken
                .ValueText);
    }

    private static bool IsVerbatim(
        SyntaxToken token)
        => token
            .Text
            .StartsWith(
                '@');

    private static bool ExceedsColumnBudget(
        SyntaxToken token)
        => token.Text.Length > ColumnBudget;

    private static bool HoldsOnlyEscapesTheRawFormDrops(
        SyntaxToken token)
    {
        var text
            = token
                .Text;

        var dropsAny
            = false;

        // The text includes the quotes; the loop steps over each escaped character.
        for (
            var index = 1;
            index
                < text.Length - 1;
            index++)
        {
            if (text[index] != '\\')
            {
                continue;
            }

            index++;

            if (text[index] is not ('"'
                or '\\'
                or '\''))
            {
                return false;
            }

            dropsAny
                = true;
        }

        return dropsAny;
    }

    private static bool ValueIsRawRepresentable(
        string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        if (value[0] == '"'
            || value[^1] == '"')
        {
            return false;
        }

        return !value
            .Any(
                char.IsControl);
    }

    private static SyntaxToken BuildRawStringToken(
        SyntaxToken token)
    {
        var value
            = token
                .ValueText;

        string fence
            = new(
                '"',
                FenceLengthFor(
                    value));

        var rawText
            = $"{fence}{value}{fence}";

        return Token(
            token
                .LeadingTrivia,
            SyntaxKind.SingleLineRawStringLiteralToken,
            rawText,
            value,
            token
                .TrailingTrivia);
    }

    // One quote longer than the longest run inside the value, so the content can never close
    // the literal early.
    private static int FenceLengthFor(
        string value)
        => Math
            .Max(
                MinimumFenceLength,
                LongestQuoteRun(value) + 1);

    private static int LongestQuoteRun(
        string value)
    {
        var longest
            = 0;

        var current
            = 0;

        foreach (char character in value)
        {
            current
                = character == '"'
                    ? current + 1
                    : 0;

            longest
                = Math
                    .Max(
                        longest,
                        current);
        }

        return longest;
    }
}
