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
    public static Doc Build(LambdaExpressionSyntax lambda)
    {
        var headerText = HeaderText(lambda);
        return BuildForBody(headerText, lambda.Body);
    }

    private static DocConcat BuildForBody(string headerText, CSharpSyntaxNode body)
    {
        if (body is BlockSyntax block)
        {
            return BuildBlockBodied(headerText, block);
        }
        if (body is ExpressionSyntax expression)
        {
            return BuildExpressionBodied(headerText, expression);
        }
        throw new NotImplementedException(
            $"lambda body kind {body.GetType().Name} is not supported");
    }

    private static DocConcat BuildBlockBodied(string headerText, BlockSyntax block)
        // `header =>` then BlockVisitor.Build emits `\n{\n…\n}` at the current
        // indent — Allman brace pair sharing the lambda's indent column.
        => new DocConcat(
            [
                new DocText($"{headerText} =>"),
                BlockVisitor.Build(block),
            ]);

    private static DocConcat BuildExpressionBodied(string headerText, ExpressionSyntax expression)
        // `header =>\n    body` — hard line after `=>`, body indented +1 from
        // the lambda's start column. Spec § 4.10.
        => new DocConcat(
            [
                new DocText($"{headerText} =>"),
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            new DocLine(LineMode.Hard),
                            ExpressionVisitor.Build(expression),
                        ])),
            ]);

    private static string HeaderText(LambdaExpressionSyntax lambda)
    {
        // NormalizeWhitespace the whole lambda then slice at the FIRST `=>`
        // — that's always our lambda's arrow (any nested lambda's arrows are
        // farther right inside the body). Same kitchen-sink trick the
        // using/loop visitors use for their headers, and it sidesteps having
        // one ad-hoc builder per lambda kind (simple / parenthesized) and
        // every optional component (modifiers / return type / param list).
        var fullText = lambda.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim();
        var arrowIndex = fullText.IndexOf("=>", StringComparison.Ordinal);
        return fullText[..arrowIndex].TrimEnd();
    }
}
