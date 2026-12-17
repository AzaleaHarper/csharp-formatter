using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Rewrites a "long" regular string literal — one whose own source text exceeds the
/// 80-column budget — into the equivalent single-line raw string literal
/// <c>"""…"""</c> (spec § 12). A raw literal carries no backslash escapes, so an
/// escape-heavy value reads as its literal characters. Only a literal with such escapes
/// converts (her ruling 2026-12-13): a plain one would gain four quotes and nothing else.
/// </summary>
/// <remarks>
/// <para>
/// This rewriter needs no <see cref="SemanticModel"/> — it is a pure literal
/// transform. It lives in the semantic sub-pipeline only for cohesion with the
/// other string rewrites (the semantic mega-pass).
/// </para>
/// <para>
/// IDEMPOTENCY GUARD: the "long" test is the literal's <em>own</em> source-text
/// length, NOT its start column on the input line. The semantic pipeline runs on the
/// unformatted parse tree, so a literal's input column bears no relation to its
/// column in canonical output — the layout engine reflows every line afterwards. A
/// column-based test therefore decides differently on raw input than on
/// already-formatted input, so <c>format</c> would not be a fixed point: a short
/// literal that happened to sit far right on a minified input line would convert,
/// then a second <c>format</c> pass — seeing it on a short canonical line — would not
/// have. The literal's own length is invariant under reformatting, so the conversion
/// decision is stable and <c>format(format(x)) == format(x)</c> holds. This also
/// matches the spec's wording — a <em>long regular string</em> — better than a
/// position heuristic that would convert a one-character <c>"a"</c>.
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
///     The literal's own source text is longer than <see cref="ColumnBudget"/>
///     columns — a string that cannot fit the budget even at column zero.
///   </item>
///   <item>
///     It holds an escape the raw form drops (<c>\"</c>, <c>\\</c>, <c>\'</c>) and no
///     other escape (see <see cref="HoldsOnlyEscapesTheRawFormDrops"/>).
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
    /// <summary>
    /// The line-length budget; a literal whose own source text is wider than this is
    /// a candidate. Measured against the literal alone — never its column position —
    /// so the decision is stable under reformatting (see the idempotency note above).
    /// </summary>
    private const int ColumnBudget
        = 80;

    /// <summary>The shortest legal raw-string fence.</summary>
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
                    node.Token));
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

        if (!HoldsOnlyEscapesTheRawFormDrops(
            syntaxToken))
        {
            return false;
        }

        return ValueIsRawRepresentable(
            syntaxToken.ValueText);
    }

    private static bool IsVerbatim(
        SyntaxToken token)
        => token
            .Text
            .StartsWith(
                '@');

    /// <summary>
    /// True when the literal's <em>own</em> source text is longer than the budget — a
    /// string that cannot fit an 80-column line even at column zero. The token's
    /// column on the input line is deliberately NOT consulted: it is meaningless on
    /// the unformatted tree the semantic pipeline sees and would make the conversion
    /// non-idempotent (see the type remarks).
    /// </summary>
    private static bool ExceedsColumnBudget(
        SyntaxToken token)
        => token.Text.Length > ColumnBudget;

    /// <summary>
    /// True when the literal holds an escape the raw form spells as the plain character
    /// (<c>\"</c>, <c>\\</c>, <c>\'</c>) and no other (her ruling 2026-12-13: a long string
    /// turns raw only to drop its escapes). A <c>\u</c>, <c>\U</c> or <c>\x</c> escape keeps
    /// the string as written: the raw form would write the character itself, which may be
    /// invisible (a no-break or zero-width space) or one its author chose not to type. A
    /// control character's escape cannot be written raw at all
    /// (<see cref="ValueIsRawRepresentable"/>).
    /// </summary>
    private static bool HoldsOnlyEscapesTheRawFormDrops(
        SyntaxToken token)
    {
        var text
            = token
                .Text;

        var dropsAny
            = false;

        // The text is the literal with its quotes. An escape is a backslash and the
        // character after it, which the loop then steps over.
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
            token.LeadingTrivia,
            SyntaxKind.SingleLineRawStringLiteralToken,
            rawText,
            value,
            token.TrailingTrivia);
    }

    /// <summary>
    /// The fence is one <c>"</c> longer than the longest <c>"</c> run in the value,
    /// and never shorter than the three-quote minimum.
    /// </summary>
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
