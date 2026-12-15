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

        var items
            = new Doc[contents.Count + 2];

        items[0]
            = new DocText(
                startTokenText);

        for (
            var contentIndex = 0;
            contentIndex < contents.Count;
            contentIndex++)
        {
            items[contentIndex + 1]
                = Content(
                    InterpolationBraceCount(
                        startTokenText),
                    contents[contentIndex]);
        }

        items[^1]
            = new DocText(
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
            _ =>
                throw new NotSupportedException(
                    $"Unknown interpolated content kind: {content.Kind()}"),
        };

    private static DocConcat Hole(
        int braceCount,
        InterpolationSyntax interpolation)
        => new(
            [
                // `{/* why */ value}` keeps its comment; a hole on one line cannot hold a `//`.
                CommentVisitor
                    .TokenThen(
                        new string(
                            '{',
                            braceCount),
                        interpolation.OpenBraceToken,
                        HoleExpression(
                            interpolation)),
                Clause(
                    interpolation.AlignmentClause),
                Clause(
                    interpolation.FormatClause),
                new DocText(
                    new string(
                        '}',
                        braceCount)),
            ]);

    private static Doc HoleExpression(
        InterpolationSyntax interpolation)
    {
        // A hole the author wrote across lines (a C# 11 feature, CS8967 below it) is laid
        // out as code. Every other hole stays on one line, as the string it sits in does:
        // csf never breaks a line inside a string, and a break inside a hole splits the
        // string all the same (`$"rate {row` ⏎ `.Rate:P1}"`, 125 times in three larger
        // codebases, 2026-12-12). A long hole is then a long string, which has no break
        // point (spec § 4.2 wrap to 80 leaves it).
        if (SemanticContext.NewlinesInInterpolationsAllowed
            && interpolation
                .ToString()
                .Contains(
                    '\n'))
        {
            return ExpressionVisitor
                .Build(
                    interpolation.Expression);
        }

        // The flat-hole scope makes build-time breakers (the chain chopper, argument
        // lists) emit their inline form, then Flatten collapses any width-driven group
        // break that is left. The source hole was on one line, so the result is valid at
        // any language version.
        using var flatHoleScope
            = SemanticContext.EnterFlatInterpolationHole();

        return Flatten(
            ExpressionVisitor
                .Build(
                    interpolation.Expression));
    }

    /// <summary>
    /// Rewrites <paramref name="doc"/> to an equivalent that the renderer can never break:
    /// every <see cref="DocLine"/> takes its flat form, groups and indentation collapse,
    /// and <see cref="DocIfBreak"/> takes its when-flat branch. Statements stay
    /// <c>;</c>-terminated, so the single-line result is valid C#.
    /// </summary>
    private static Doc Flatten(
        Doc doc)
        => doc switch
        {
            DocBlankLine => DocEmpty.Instance,
            DocConcat docConcat => new DocConcat(
                docConcat
                    .Items
                    .Select(
                        Flatten)
                    .ToArray()),
            DocGroup docGroup => Flatten(
                docGroup.Inner),
            DocIfBreak docIfBreak => Flatten(
                docIfBreak.WhenFlat),
            DocIndent docIndent => Flatten(
                docIndent.Inner),
            DocLine docLine =>
                docLine
                    .Mode switch
                {
                    // SoftLine is zero-width when flat; Soft and Hard collapse to a single
                    // space so adjacent tokens stay separated on the one-line result.
                    LineMode.SoftLine => DocEmpty.Instance,
                    LineMode.Hard
                        or LineMode.Soft => new DocText(
                            " "),
                    _ =>
                        throw new NotSupportedException(
                            $"Unknown line mode: {docLine.Mode}"),
                },
            DocOutdent docOutdent => Flatten(
                docOutdent.Inner),
            _ => doc,
        };

    private static Doc Clause(
        SyntaxNode? clause)
        => clause is null
            ? DocEmpty.Instance
            : new DocText(
                clause.ToString());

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
        var dollarCount
            = 0;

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
