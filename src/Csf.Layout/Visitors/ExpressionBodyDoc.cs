using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Shared builder for the "=> expr;" tail used by expression-bodied properties,
/// accessors, and (later) indexers / local functions. Spec § 4.6: <c>=&gt;</c> always at
/// line START — newline before <c>=&gt;</c>, indented +1 from the declaration header.
/// </summary>
internal static class ExpressionBodyDoc
{
    public static DocIndent IndentedArrowLine(ArrowExpressionClauseSyntax expressionBody)
        => new DocIndent(1, new DocConcat(
            [
                new DocLine(LineMode.Hard),
                new DocText(ArrowText(expressionBody.Expression)),
                BuildExpression(expressionBody.Expression),
                new DocText(";"),
            ]));

    private static string ArrowText(ExpressionSyntax expression)
        // Plan 4 Task 24b rule 1: a binary body wraps below `=>` — the binary's
        // wrapping form supplies its own leading line break, so `=>` has no trailing
        // space.
        => expression is BinaryExpressionSyntax ? "=>" : "=> ";

    private static Doc BuildExpression(ExpressionSyntax expression)
    {
        // A switch expression carries its own multi-line, comment-preserving layout
        // (every arm on its own line). Routing it through ExpressionVisitor keeps
        // those arms — and any comment trivia on them — instead of flattening to a
        // trivia-stripped single line. A binary expression wraps per rule 1. Other
        // expression kinds keep the flat NormalizeWhitespace rendering to avoid
        // churning existing goldens.
        if (expression is SwitchExpressionSyntax or BinaryExpressionSyntax)
        {
            return ExpressionVisitor.BuildBodyLevel(expression);
        }
        return new DocText(expression.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim());
    }
}
