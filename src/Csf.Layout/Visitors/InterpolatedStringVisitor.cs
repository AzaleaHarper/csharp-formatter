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
    public static Doc Build(InterpolatedStringExpressionSyntax interpolatedString)
    {
        var contents = interpolatedString.Contents;
        var items = new Doc[contents.Count + 2];
        items[0] = new DocText(interpolatedString.StringStartToken.Text);
        for (var contentIndex = 0; contentIndex < contents.Count; contentIndex++)
        {
            items[contentIndex + 1] = Content(contents[contentIndex]);
        }

        items[^1] = new DocText(interpolatedString.StringEndToken.Text);
        return new DocConcat(items);
    }

    private static Doc Clause(SyntaxNode? clause)
        => clause is null ? DocEmpty.Instance : new DocText(clause.ToString());

    private static Doc Content(InterpolatedStringContentSyntax content)
        => content switch
        {
            InterpolatedStringTextSyntax text => new DocText(text.TextToken.Text),
            InterpolationSyntax interpolation => Hole(interpolation),
            _ => throw new NotSupportedException($"Unknown interpolated content kind: {content.Kind()}"),
        };

    private static DocConcat Hole(InterpolationSyntax interpolation)
        => new(
            [
                new DocText("{"),
                ExpressionVisitor.Build(interpolation.Expression),
                Clause(interpolation.AlignmentClause),
                Clause(interpolation.FormatClause),
                new DocText("}"),
            ]);
}
