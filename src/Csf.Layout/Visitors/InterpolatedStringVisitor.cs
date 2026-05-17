using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for an interpolated string: <c>$"text {expr} more {expr:F2} text"</c>.
/// Spec § 4.9 — the literal text segments preserve the author's exact characters
/// (including escapes); the <c>{expr}</c> holes recurse through
/// <see cref="ExpressionVisitor"/> so embedded whitespace tightens to canonical form.
/// </summary>
/// <remarks>
/// Plan 2 / Task 19. Roslyn shape: <see cref="InterpolatedStringExpressionSyntax"/> has
/// a <c>StringStartToken</c> (one of <c>$"</c>, <c>$@"</c>, <c>@$"</c>, <c>$"""</c>,
/// <c>$$"""</c>, ...), an ordered list of <c>Contents</c> entries, and a
/// <c>StringEndToken</c> (<c>"</c> or <c>"""</c>). Each content entry is either:
/// <list type="bullet">
///   <item><see cref="InterpolatedStringTextSyntax"/> — a raw text run; render its
///   <c>TextToken.Text</c> verbatim, since escape sequences live there in source form.</item>
///   <item><see cref="InterpolationSyntax"/> — an <c>{expr}</c> hole with an optional
///   <c>AlignmentClause</c> (<c>,N</c>) and optional <c>FormatClause</c> (<c>:format</c>).
///   The expression goes through <see cref="ExpressionVisitor"/>; alignment and format
///   render via their <c>.ToString()</c> for now (preserving the author's syntax).</item>
/// </list>
/// </remarks>
internal static class InterpolatedStringVisitor
{
    public static Doc Build(
        InterpolatedStringExpressionSyntax interpolatedString)
    {
        var contents
            = interpolatedString
                .Contents;

        var startTokenText
            = interpolatedString
                .StringStartToken
                .Text;

        var items = new Doc[contents.Count + 2];

        items[0] = new DocText(
            startTokenText);

        for (
            var contentIndex = 0;
            contentIndex < contents.Count;
            contentIndex++)
        {
            items[contentIndex + 1] = Content(
                InterpolationBraceCount(
                    startTokenText),
                contents[contentIndex]);
        }

        items[^1] = new DocText(
            interpolatedString
                .StringEndToken
                .Text);

        return new DocConcat(
            items);
    }

    private static Doc Content(
        int braceCount,
        InterpolatedStringContentSyntax content)
        => content switch
        {
            InterpolatedStringTextSyntax text => new DocText(
                text
                    .TextToken
                    .Text),
            InterpolationSyntax interpolation => Hole(
                braceCount,
                interpolation),
            _ => throw new NotSupportedException($"Unknown interpolated content kind: {content.Kind()}"),
        };

    private static DocConcat Hole(
        int braceCount,
        InterpolationSyntax interpolation)
        => new(
            [
                new DocText(
                    new string(
                        '{',
                        braceCount)),
                ExpressionVisitor.Build(
                    interpolation
                        .Expression),
                Clause(
                    interpolation
                        .AlignmentClause),
                Clause(
                    interpolation
                        .FormatClause),
                new DocText(
                    new string(
                        '}',
                        braceCount)),]);

    private static Doc Clause(
        SyntaxNode? clause)
        => clause is null
            ? DocEmpty.Instance
            : new DocText(
                clause
                    .ToString());

    /// <summary>
    /// The interpolation hole delimiter is one brace per leading <c>$</c> in the start
    /// token: a normal <c>$"..."</c> uses <c>{ }</c>, while an interpolated raw string
    /// <c>$$"""..."""</c> uses <c>{{ }}</c> (and <c>$$$</c> uses <c>{{{ }}}</c>). Roslyn
    /// stores the raw <c>{{expr}}</c> source on the interpolation node, so the emitted
    /// brace run must match the author's <c>$</c> count to round-trip exactly.
    /// </summary>
    private static int InterpolationBraceCount(
        string startTokenText)
    {
        var dollarCount = 0;

        while (dollarCount < startTokenText.Length
            && startTokenText[dollarCount] == '$')
        {
            dollarCount++;
        }

        return dollarCount == 0
            ? 1
            : dollarCount;
    }
}
