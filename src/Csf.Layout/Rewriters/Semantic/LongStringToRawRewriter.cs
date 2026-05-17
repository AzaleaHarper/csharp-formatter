using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Rewrites a "long" regular string literal — one whose rendered line would exceed
/// the 80-column budget — into the equivalent single-line raw string literal
/// <c>"""…"""</c> (spec § 4.12). A raw literal carries no backslash escapes, so an
/// escape-heavy value reads as its literal characters.
/// </summary>
/// <remarks>
/// <para>
/// This rewriter needs no <see cref="SemanticModel"/> — it is a pure literal
/// transform. It lives in the semantic sub-pipeline only for cohesion with the
/// other string rewrites (spec § 6 mega-pass 1).
/// </para>
/// <para>
/// CORRECTNESS GUARD: the conversion must preserve the <em>exact</em> string value.
/// A literal is converted only when ALL of the following hold:
/// </para>
/// <list type="number">
///   <item>
///     It is a plain string literal — not verbatim (<c>@"…"</c>), not interpolated
///     (<c>$"…"</c>) and not already a raw literal. Roslyn surfaces these as
///     distinct token kinds; only <see cref="SyntaxKind.StringLiteralToken"/> on a
///     <see cref="SyntaxKind.StringLiteralExpression"/> qualifies.
///   </item>
///   <item>
///     The rendered literal would exceed <see cref="ColumnBudget"/> columns — the
///     source-text length of the token plus the column where it starts.
///   </item>
///   <item>
///     The value contains no line-ending or other control character. A value with a
///     newline could only become a <em>multi-line</em> raw literal, whose content is
///     governed by closing-fence indentation rules; a single-line raw literal cannot
///     hold a newline. Other control characters (<c>\0</c>, <c>\a</c>, …) have no
///     literal spelling. Such strings are KEPT as-is.
///   </item>
///   <item>
///     The value does not begin or end with a <c>"</c> — a single-line raw literal
///     forbids that, since the quote would merge with the fence.
///   </item>
/// </list>
/// <para>
/// The fence is a run of <c>"</c> one longer than the longest <c>"</c> run inside
/// the value, so the content can never close the literal early. When any guard
/// fails, the literal is KEPT verbatim.
/// </para>
/// </remarks>
public sealed class LongStringToRawRewriter
    : CSharpSyntaxRewriter
{
    /// <summary>The line-length budget; a literal wider than this is a candidate.</summary>
    private const int ColumnBudget = 80;

    /// <summary>The shortest legal raw-string fence.</summary>
    private const int MinimumFenceLength = 3;

    private static SyntaxToken BuildRawStringToken(
        SyntaxToken token)
    {
        var value
            = token
                .ValueText;

        string fence = new(
            '"',
            FenceLengthFor(
                value));

        var rawText = $"{fence}{value}{fence}";

        return Token(
            token
                .LeadingTrivia,
            SyntaxKind.SingleLineRawStringLiteralToken,
            rawText,
            value,
            token
                .TrailingTrivia);
    }

    /// <summary>
    /// The fence is one <c>"</c> longer than the longest <c>"</c> run in the value,
    /// and never shorter than the three-quote minimum.
    /// </summary>
    private static int FenceLengthFor(
        string value)
        => Math.Max(MinimumFenceLength, LongestQuoteRun(value) + 1);

    private static int LongestQuoteRun(
        string value)
    {
        var longest = 0;

        var current = 0;

        foreach (char character in value)
        {
            current
                = character == '"'
                    ? current + 1
                    : 0;

            longest = Math.Max(
                longest,
                current);
        }

        return longest;
    }

    private static bool ExceedsColumnBudget(
        SyntaxToken token)
    {
        var startColumn
            = token
                .GetLocation()
                .GetLineSpan()
                .StartLinePosition
                .Character;

        return startColumn + token.Text.Length
            > ColumnBudget;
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

        // A raw literal is also a StringLiteralExpression — exclude it by token kind.
        if (!syntaxToken
            .IsKind(
                SyntaxKind.StringLiteralToken))
        {
            return false;
        }

        if (IsVerbatim(syntaxToken))
        {
            return false;
        }

        if (!ExceedsColumnBudget(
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

    /// <summary>
    /// A value is representable as a single-line raw literal only when it contains no
    /// control character (a newline would need a multi-line raw literal; other
    /// control characters have no literal spelling) and does not start or end with a
    /// quote (which a single-line raw literal forbids).
    /// </summary>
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
}
