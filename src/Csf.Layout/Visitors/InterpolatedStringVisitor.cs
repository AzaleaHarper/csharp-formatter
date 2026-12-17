using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for an interpolated string: the text runs keep the author's exact
/// characters, and each <c>{expr}</c> hole is laid out as code on one line (spec § 3).
/// </summary>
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
            _ => throw new NotSupportedException(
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
                        interpolation
                            .OpenBraceToken,
                        HoleExpression(
                            interpolation)),
                Clause(
                    interpolation
                        .AlignmentClause),
                Clause(
                    interpolation
                        .FormatClause),
                new DocText(
                    new string(
                        '}',
                        braceCount)),
            ]);

    private static Doc HoleExpression(
        InterpolationSyntax interpolation)
    {
        // A hole the author wrote across lines (C# 11) is laid out as code. Every other
        // hole stays on one line (spec § 3): csf never breaks inside a string, and a
        // break inside a hole splits the string all the same.
        if (SemanticContext.NewlinesInInterpolationsAllowed
            && interpolation
                .ToString()
                .Contains(
                    '\n'))
        {
            return ExpressionVisitor
                .Build(
                    interpolation
                        .Expression);
        }

        // The flat-hole scope makes the build-time breakers (chain chop, argument lists)
        // emit their inline form; Flatten then collapses any width-driven break left.
        using var flatHoleScope
            = SemanticContext.EnterFlatInterpolationHole();

        return Flatten(
            ExpressionVisitor
                .Build(
                    interpolation
                        .Expression));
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
                docGroup
                    .Inner),
            DocIfBreak docIfBreak => Flatten(
                docIfBreak
                    .WhenFlat),
            DocIndent docIndent => Flatten(
                docIndent
                    .Inner),
            DocLine docLine => docLine
                .Mode switch
            {
                // SoftLine is zero-width when flat; Soft and Hard collapse to a single
                // space so adjacent tokens stay separated on the one-line result.
                LineMode.SoftLine => DocEmpty.Instance,
                LineMode.Hard
                    or LineMode.Soft => DocText.Space,
                _ => throw new NotSupportedException(
                    $"Unknown line mode: {docLine.Mode}"),
            },
            DocOutdent docOutdent => Flatten(
                docOutdent
                    .Inner),
            _ => doc,
        };

    private static Doc Clause(
        SyntaxNode? clause)
        => clause is null
            ? DocEmpty.Instance
            : new DocText(
                clause
                    .ToString());

    /// <summary>
    /// Returns the hole delimiter width: one brace per leading <c>$</c> in the start
    /// token (<c>$$"""</c> holes are <c>{{ }}</c>). The emitted run must match the
    /// author's count to round-trip.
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
