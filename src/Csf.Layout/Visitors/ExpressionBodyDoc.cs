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
    // The `=> ` keyword always renders inline before the expression body.
    private const string ArrowText = "=> ";

    public static DocIndent IndentedArrowLine(ArrowExpressionClauseSyntax expressionBody)
        => new DocIndent(1, new DocConcat(
            [
                new DocLine(LineMode.Hard),
                new DocText(ArrowText),
                BuildExpression(expressionBody.Expression),
                new DocText(";"),
            ]));

    private static Doc BuildExpression(ExpressionSyntax expression)
    {
        // A switch expression carries its own multi-line, comment-preserving layout
        // (every arm on its own line). Routing it through ExpressionVisitor keeps
        // those arms — and any comment trivia on them — instead of flattening to a
        // trivia-stripped single line. A binary expression keeps its first operand on
        // the `=>` line and wraps only the later operators below (Plan 4 Task 24f
        // gap 1). An object creation (`=> new X(args)`) chops its argument list and a
        // ternary (`=> cond ? a : b`) chops to three lines — both route through the
        // dispatcher (Plan 4 Task 24g gaps 1 + 2). Other expression kinds keep the
        // flat NormalizeWhitespace rendering.
        if (expression is SwitchExpressionSyntax)
        {
            return ExpressionVisitor.BuildBodyLevel(expression);
        }
        if (expression is BinaryExpressionSyntax)
        {
            return ExpressionVisitor.BuildBodyLevelInline(expression, ArrowText.Length);
        }
        if (expression is BaseObjectCreationExpressionSyntax or ConditionalExpressionSyntax)
        {
            return ExpressionVisitor.Build(expression);
        }
        return new DocText(expression.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim());
    }
}
