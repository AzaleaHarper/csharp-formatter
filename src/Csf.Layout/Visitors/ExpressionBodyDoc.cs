using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the <c>=&gt; expr;</c> tail of an expression-bodied property, indexer or
/// accessor: <c>=&gt;</c> starts a new line one level in even when the whole would fit
/// (spec § 6).
/// </summary>
internal static class ExpressionBodyDoc
{
    private const string ArrowText
        = "=> ";

    public static DocIndent IndentedArrowLine(
        ArrowExpressionClauseSyntax expressionBody)
        // A comment between the header's `)` and the arrow sits either in the `)`
        // token's trailing trivia or in the arrow's leading trivia; BuildGapBefore folds
        // both so neither is lost.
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
        if (expression is SwitchExpressionSyntax)
        {
            return ExpressionVisitor
                .BuildBodyLevel(
                    expression);
        }

        // An object creation does not count as wrapping, yet its argument list still
        // chops, so it takes the body-level path too.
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
                                .SafeFlatText(
                                    expression)),
                        CommentVisitor
                            .OwnedTrailingComment(
                                expression),
                    ]),
                () => ExpressionVisitor.BuildBodyLevelInline(expression));
    }
}
