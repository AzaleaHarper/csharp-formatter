using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Shared builder for the "=> expr;" tail used by expression-bodied properties,
/// accessors, and (later) indexers / local functions. Spec § 4.6: <c>=&gt;</c> always at
/// line START — newline before <c>=&gt;</c>, indented +1 from the declaration header.
/// </summary>
internal static class ExpressionBodyDoc
{
    // The `=> ` keyword always renders inline before the expression body.
    private const string ArrowText
        = "=> ";

    public static DocIndent IndentedArrowLine(
        ArrowExpressionClauseSyntax expressionBody)
        // A `//` / `/* */` comment between the member header's `)` and the `=>`
        // arrow may sit on the `)`'s trailing trivia (`Build(...) // note`) or on
        // the arrow's own leading trivia (a comment on its own line) — BuildGapBefore
        // folds both. Emit them on their own line(s) at the arrow's +1 indent so
        // they survive the round-trip.
        => new DocIndent(
            1,
            new DocConcat(
                [
                    new DocLine(
                        LineMode.Hard),
                    CommentVisitor
                        .BuildGapBefore(
                            expressionBody.ArrowToken),
                    CommentVisitor
                        .OperatorThen(
                            ArrowText.TrimEnd(),
                            expressionBody.ArrowToken,
                            expressionBody.Expression,
                            BuildExpression(
                                expressionBody.Expression)),
                    new DocText(
                        ";"),
                ]));

    private static Doc BuildExpression(
        ExpressionSyntax expression)
    {
        // A switch expression carries its own multi-line, comment-preserving layout
        // (every arm on its own line). A binary expression with 2+ operators keeps its
        // first operand on the `=>` line and wraps only the later operators below; a
        // single-operator binary renders fully inline (Plan 4 Task 24h). An invocation /
        // member-access chain of 2+ links chops; a single link stays inline. An object
        // creation (`=> new X(args)`) chops its argument list and a conditional chops to
        // three lines. Anything that does not wrap under the unified rule keeps the flat
        // NormalizeWhitespace rendering while its line fits (FlatWhileItFits).
        if (expression is SwitchExpressionSyntax)
        {
            return ExpressionVisitor
                .BuildBodyLevel(
                    expression);
        }

        if (ExpressionWrapping
                .Wraps(
                    expression)
            || expression is BaseObjectCreationExpressionSyntax)
        {
            return ExpressionVisitor
                .BuildBodyLevelInline(
                    expression);
        }

        return FlatWhileItFits
            .Build(
                expression,
                new DocConcat(
                    [
                        new DocText(
                            NormalizedText
                                .SafeNormalizedText(
                                    expression)
                                .Trim()),
                        CommentVisitor
                            .OwnedTrailingComment(
                                expression),
                    ]),
                () => ExpressionVisitor.BuildBodyLevelInline(expression));
    }
}
