using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a binary expression: <c>left op right</c> for any of the binary
/// operators (<c>+</c>, <c>-</c>, <c>*</c>, <c>/</c>, <c>%</c>, <c>==</c>, <c>!=</c>,
/// <c>&lt;</c>, <c>&gt;</c>, <c>&lt;=</c>, <c>&gt;=</c>, <c>&amp;&amp;</c>, <c>||</c>,
/// <c>&amp;</c>, <c>|</c>, <c>^</c>, <c>&lt;&lt;</c>, <c>&gt;&gt;</c>, <c>??</c>). Spec
/// § 4.9 — single space around the operator; when the expression overflows, wrap with
/// the operator at line start and the continuation indented +1 (i.e. fits-or-chop).
/// </summary>
/// <remarks>
/// Plan 2 / Task 16. Sequences of the SAME operator (<c>a + b + c</c>) flatten to a
/// single operand list so the chopped form aligns every operator at the +1 indent.
/// Mixed operators (<c>a + b - c</c>) are NOT flattened across the operator boundary
/// because the spec leaves precedence-spaced layout to Plan 3; conservatively we only
/// merge identical-kind same-precedence chains. Recursion into operands uses
/// <see cref="ExpressionVisitor"/>.
/// </remarks>
internal static class BinaryExpressionVisitor
{
    // Each operand after the first contributes 4 Doc nodes to the flattened list
    // (DocIndent wrapping a DocConcat of: DocLine soft + DocText " op " + operand Doc).
    // The first operand contributes 1. Used as the List<Doc> capacity hint.
    private const int DocsPerOperand = 4;

    public static Doc Build(BinaryExpressionSyntax binary)
    {
        var operands = FlattenSameOperator(binary);
        return new DocGroup(BuildFlattened(operands));
    }

    private static DocConcat BuildFlattened(List<Operand> operands)
    {
        // First operand has no leading separator; subsequent operands are preceded by
        // a soft line + "<op> " sequence at +1 indent, so flat renders as " op b" and
        // broken renders as "\n    op b". A block comment in an operand's trailing
        // trivia (`a /* x */ + b`) is spliced inline immediately after that operand.
        var docList = new List<Doc>(operands.Count * DocsPerOperand)
        {
            operands[0].Doc,
            operands[0].TrailingComment,
        };
        for (var index = 1; index < operands.Count; index++)
        {
            docList.Add(BuildOperatorBreak(operands[index]));
        }
        return new DocConcat(docList);
    }

    private static DocIndent BuildOperatorBreak(Operand operand)
        => new(
            Levels: 1,
            Inner: new DocConcat(
                [
                    new DocLine(LineMode.Soft),
                    new DocText($"{operand.OperatorText} "),
                    operand.Doc,
                    operand.TrailingComment,
                ]));

    /// <summary>
    /// Walks the left-spine of <paramref name="binary"/> collecting operands joined by
    /// the SAME operator kind. <c>a + b + c</c> (parsed as <c>(a + b) + c</c>) flattens
    /// to <c>[a, +b, +c]</c>; <c>a + b - c</c> stops at the differing operator and
    /// returns <c>[(a + b), -c]</c>.
    /// </summary>
    private static List<Operand> FlattenSameOperator(BinaryExpressionSyntax binary)
    {
        var syntaxKind = binary.Kind();
        var operatorText = binary.OperatorToken.Text;
        var operands = new List<Operand>
        {
            BuildOperand(binary.Right, operatorText),
        };

        var current = binary.Left;
        while (current is BinaryExpressionSyntax inner && inner.IsKind(syntaxKind))
        {
            operands.Add(BuildOperand(inner.Right, operatorText));
            current = inner.Left;
        }

        operands.Add(BuildOperand(current, operatorText: ""));
        operands.Reverse();
        return operands;
    }

    private static Operand BuildOperand(ExpressionSyntax expression, string operatorText)
        // A block comment in the operand's trailing trivia (`a /* x */ + b`) is spliced
        // inline after the operand so it survives a round-trip; CommentVisitor.BuildInline
        // returns DocEmpty when there is none.
        => new(
            Doc: ExpressionVisitor.Build(expression),
            OperatorText: operatorText,
            TrailingComment: CommentVisitor.BuildInline(expression.GetLastToken()));

    private readonly record struct Operand(Doc Doc, string OperatorText, Doc TrailingComment);
}
