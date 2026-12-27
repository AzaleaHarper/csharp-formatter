using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the <c>=&gt; expr;</c> tail of an expression-bodied member or accessor:
/// <c>=&gt;</c> starts a new line one level in even when the whole would fit
/// (spec § 6), and the body lays out as a <c>return</c> value does (spec § 3).
/// </summary>
internal static class ExpressionBodyDoc
{
    private const string ArrowText
        = "=> ";

    /// <summary>
    /// The arrow line behind the block or accessor list the declaration also has: both at once
    /// do not compile (CS8057), but they parse, and an <c>#if</c> branch can leave them.
    /// </summary>
    public static Doc Behind(
        Doc block,
        ArrowExpressionClauseSyntax expressionBody)
        => block is DocEmpty
        ? IndentedArrowLine(expressionBody)
        : new DocConcat(
            [
                block,
                IndentedArrowLine(expressionBody),
            ]);

    public static DocIndent IndentedArrowLine(
        ArrowExpressionClauseSyntax expressionBody)
        // A comment between the header's `)` and the arrow sits either in the `)`
        // token's trailing trivia or in the arrow's leading trivia; BuildGapBefore folds
        // both so neither is lost.
        => new DocIndent(
            1,
            new DocConcat(
                [
                    DocLine.Hard,
                    CommentVisitor.BuildGapBefore(expressionBody.ArrowToken),
                    CommentVisitor.OperatorThen(
                        ArrowText.TrimEnd(),
                        expressionBody.ArrowToken,
                        expressionBody.Expression,
                        ExpressionVisitor.BuildValueAfter(
                            expressionBody.ArrowToken,
                            expressionBody.Expression)),
                    new DocText(";"),
                ]));
}
