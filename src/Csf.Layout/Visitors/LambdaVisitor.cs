using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a lambda expression: <c>x =&gt; body</c>,
/// <c>(x, y) =&gt; body</c>, <c>(int x) =&gt; body</c>, plus the block-bodied
/// forms. Spec § 4.10 — the <c>=&gt;</c> token always sits at the END of the
/// parameter line; the body wraps to the next line and indents +1 (or, for
/// block-bodied lambdas, opens an Allman brace pair on the next line).
/// </summary>
/// <remarks>
/// Plan 2 / Task 17. The parameter portion (single bare-name parameter or a
/// parenthesized list with optional types and modifiers) renders via
/// <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/> — its layout is
/// covered by the parameter list once Task 20 lands generic-aware types; for
/// now NormalizeWhitespace gives the canonical inline form. The body recurses
/// via <see cref="ExpressionVisitor"/> (expression body) or
/// <see cref="BlockVisitor"/> (block body).
/// </remarks>
internal static class LambdaVisitor
{
    public static Doc Build(
        LambdaExpressionSyntax lambda)
    {
        var headerText
            = HeaderText(
                lambda);

        return BuildForBody(
            headerText,
            lambda);
    }

    private static string HeaderText(
        LambdaExpressionSyntax lambda)
    {
        // NormalizeWhitespace the whole lambda then slice at the FIRST `=>`
        // — that's always our lambda's arrow (any nested lambda's arrows are
        // farther right inside the body). Same kitchen-sink trick the
        // using/loop visitors use for their headers, and it sidesteps having
        // one ad-hoc builder per lambda kind (simple / parenthesized) and
        // every optional component (modifiers / return type / param list).
        var fullText
            = lambda
                .WithoutTrivia()
                .NormalizeWhitespace()
                .ToFullString()
                .Trim();

        var arrowIndex
            = fullText
                .IndexOf(
                    "=>",
                    StringComparison.Ordinal);

        return fullText[..arrowIndex]
            .TrimEnd();
    }

    private static Doc BuildForBody(
        string headerText,
        LambdaExpressionSyntax lambda)
    {
        var cSharpSyntaxNode
            = lambda
                .Body;

        if (cSharpSyntaxNode is BlockSyntax block)
        {
            return BuildBlockBodied(
                block,
                headerText);
        }

        if (cSharpSyntaxNode is not ExpressionSyntax expression)
        {
            throw new NotImplementedException(
                $"lambda body kind {cSharpSyntaxNode
                    .GetType()
                    .Name} is not supported");
        }

        // A lambda renders fully inline unless its body wraps as a lambda body —
        // `x => x + 1`, `x => x.Value`, `item => item.ToString()`, `x => y => x + y` all
        // stay inline. Only a 2+-link chain body, a 2+-operator binary body, a conditional /
        // switch-expression body, or a block body makes the lambda wrap.
        if (ExpressionWrapping.WrapsAsLambdaBody(expression))
        {
            return BuildExpressionBodied(
                expression,
                headerText);
        }

        return BuildInline(
            lambda);
    }

    private static DocConcat BuildBlockBodied(
        BlockSyntax block,
        string headerText)
        // `header =>` then BlockVisitor.Build emits `\n{\n…\n}`. The block's Allman
        // brace pair aligns under the `header =>` line — one indent level (+4) past
        // the lambda's start column — with the block body a further +4 inside. So a
        // lambda nested in a chopped argument list opens its `{` under its own `=>`,
        // never hanging to the left of it.
        => new DocConcat(
            [
                new DocText(
                    $"{headerText} =>"),
                new DocIndent(
                    1,
                    BlockVisitor
                        .Build(
                            block)),
            ]);

    private static DocConcat BuildExpressionBodied(
        ExpressionSyntax expression,
        string headerText)
    {
        // A 2+-operator binary body — the very chain whose wrapping made the lambda
        // take this path (WrapsAsLambdaBody) — must not then render flat below the
        // `=>` (#297). BinaryExpressionVisitor.Build chops per operand and brings its
        // own +1 indent AND leading hard line, so it glues directly onto the header:
        // `x =>` ⏎ `    a` ⏎ `    && b`. Adding this method's usual hard line as well
        // would render a stray blank line between `=>` and the first operand.
        //
        // An own-line comment INSIDE the chain (leading trivia of an operand or of an
        // operator token) would be dropped by the per-operand splice, which only
        // carries same-line trailing comments — a round-trip refusal (#296 tracks the
        // splice gap). Such a chain keeps the flat body path below: Roslyn's
        // NormalizeWhitespace preserves interior comments.
        if (expression is BinaryExpressionSyntax binary
            && ExpressionWrapping
                .Wraps(
                    binary)
            && !AnyTokenCarriesLeadingComment(binary))
        {
            return new DocConcat(
                [
                    new DocText(
                        $"{headerText} =>"),
                    BinaryExpressionVisitor
                        .Build(
                            binary),
                ]);
        }

        // `header =>\n    body` — hard line after `=>`, body indented +1 from
        // the lambda's start column. Spec § 4.10.
        return new DocConcat(
            [
                new DocText(
                    $"{headerText} =>"),
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            new DocLine(
                                LineMode.Hard),
                            ExpressionVisitor
                                .Build(
                                    expression),
                        ])),
            ]);
    }

    private static bool AnyTokenCarriesLeadingComment(
        BinaryExpressionSyntax binary)
        => binary
            .DescendantTokens()
            .Any(
                static token =>
                    token
                        .LeadingTrivia
                        .Any(
                            static trivia =>
                                trivia
                                    .IsKind(
                                        SyntaxKind.SingleLineCommentTrivia)
                                || trivia
                                    .IsKind(
                                        SyntaxKind.MultiLineCommentTrivia)));

    private static DocText BuildInline(
        LambdaExpressionSyntax lambda)
        // The whole lambda on a single line. NormalizeWhitespace gives the canonical
        // inline form (`x => x + 1`), suppressing rule 1's binary wrapping per rule 3.
        // SafeNormalizedText keeps a verbatim escaped-quote interpolated body intact
        // (issue #241).
        => new DocText(
            NormalizedText
                .SafeNormalizedText(
                    lambda)
                .Trim());

    /// <summary>
    /// Builds the wrapped form — <c>header =&gt;</c> then the body on the next line at
    /// +1 — regardless of the inline rule. Issue #297: an inline-eligible lambda in
    /// argument position still needs a multi-line fallback for when the flat form
    /// overflows the width budget; the caller puts this behind a
    /// <see cref="DocIfBreak"/> so it renders only when the enclosing group breaks.
    /// </summary>
    public static Doc BuildWrapped(
        LambdaExpressionSyntax lambda)
        => BuildForBodyWrapped(
            HeaderText(
                lambda),
            lambda);

    private static DocConcat BuildForBodyWrapped(
        string headerText,
        LambdaExpressionSyntax lambda)
        => lambda
            .Body switch
        {
            BlockSyntax block => BuildBlockBodied(
                block,
                headerText),
            ExpressionSyntax expression => BuildExpressionBodied(
                expression,
                headerText),
            _ => throw new NotImplementedException($"lambda body kind {lambda.Body.GetType().Name} is not supported"),
        };

    /// <summary>
    /// True when <paramref name="lambda"/> renders fully on a single line — its body does
    /// not wrap under the unified rule (<see cref="ExpressionWrapping.Wraps"/>) and is not
    /// a block. Plan 4 Task 24f gap 6: an argument list whose only argument is such a
    /// lambda stays inline rather than chopping.
    /// </summary>
    public static bool IsInlineLambda(
        LambdaExpressionSyntax lambda)
        => !ExpressionWrapping
            .Wraps(
                lambda);
}
