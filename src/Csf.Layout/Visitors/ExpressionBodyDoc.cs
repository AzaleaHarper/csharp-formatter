using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the <c>=&gt; expr;</c> tail of an expression-bodied property, indexer or
/// accessor: <c>=&gt;</c> starts a new line one level in even when the whole would fit
/// (spec § 6), and the body lays out as a <c>return</c> value does (spec § 3).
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
                            expressionBody
                                .ArrowToken),
                    CommentVisitor
                        .OperatorThen(
                            ArrowText
                                .TrimEnd(),
                            expressionBody
                                .ArrowToken,
                            expressionBody
                                .Expression,
                            ExpressionVisitor
                                .Build(
                                    expressionBody
                                        .Expression)),
                    new DocText(
                        ";"),
                ]));
}
