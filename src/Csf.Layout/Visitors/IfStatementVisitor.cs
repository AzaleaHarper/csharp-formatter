using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for an <see cref="IfStatementSyntax"/>. Spec § 4.3 (compound
/// <c>&amp;&amp;</c>/<c>||</c> conditions chop_always with operator at line start),
/// § 4.5 (Allman braces around if/else bodies), § 4.8 (blank line before block
/// statements — implemented in <see cref="BlockVisitor"/>'s boundary predicate, not
/// here, since the separator is emitted at the block level).
/// </summary>
/// <remarks>
/// A bare-body if (<c>if (x) DoIt();</c>) is a SYNTAX rewrite — adding braces
/// changes the syntax tree and breaks the spec § 8 round-trip equivalence check.
/// Per the Plan 2 / Plan 3 split (mirrored by <see cref="MethodBodyDoc"/>'s rejection
/// of expression bodies), Plan 2 throws on bare-body ifs and the Plan 3 rewriter
/// will convert them to <c>{ stmt; }</c> upstream of layout. Roslyn's
/// <see cref="ElseClauseSyntax"/> models <c>else if</c> as <c>else</c> whose
/// <c>Statement</c> is itself an <see cref="IfStatementSyntax"/>; that case is
/// detected and rendered as a flowing <c>else if (cond)</c> chain rather than
/// nested-and-braced.
/// <para>
/// Compound conditions are detected by walking the left-associative tree of
/// <c>&amp;&amp;</c>/<c>||</c> binary expressions; with two or more operands the
/// rule says chop_always — the first operand sits on the <c>if (</c> line, each
/// subsequent operand starts a new line with the operator at line start, indented
/// +1 from the <c>if</c>.
/// </para>
/// </remarks>
internal static class IfStatementVisitor
{
    public static Doc Build(IfStatementSyntax @if)
    {
        var docList = new List<Doc>(4)
        {
            BuildHeader(@if),
            BuildBody(@if.Statement),
        };
        AppendElseClause(docList, @if.Else);
        return new DocConcat(docList);
    }

    private static void AppendElseClause(List<Doc> docList, ElseClauseSyntax? @else)
    {
        if (@else is null)
        {
            return;
        }
        docList.Add(BuildElseClause(@else));
    }

    private static Doc BuildBody(StatementSyntax body)
    {
        // Allman: hard line, then `{ ... }` with body at +1 indent. BlockVisitor.Build
        // already emits the leading hard line. Bare-body ifs are deferred to Plan 3
        // (see class remarks) — the syntax rewrite would break the round-trip check.
        if (body is not BlockSyntax block)
        {
            throw new NotImplementedException(
                "bare-body if/else (no braces) requires a syntax rewrite to add braces "
                + "per spec § 4.5; the rewriter is Plan 3 scope");
        }
        return BlockVisitor.Build(block);
    }

    private static DocIndent BuildChoppedCondition(ExpressionSyntax condition)
    {
        // Compound &&/|| condition: first operand on the `if (` line, each subsequent
        // operand starts a new hard line indented +1, with the operator at line start
        // (e.g. `&& b`, `|| c`). Spec § 4.3 chop_always — never flat, even for two
        // operands.
        var operands = FlattenCompound(condition);
        var docList = new List<Doc>(operands.Count * 3) { new DocText(OperandText(operands[0].Operand)) };
        for (var index = 1; index < operands.Count; index++)
        {
            docList.Add(new DocLine(LineMode.Hard));
            docList.Add(new DocText($"{operands[index].Operator} {OperandText(operands[index].Operand)}"));
        }
        return new DocIndent(1, new DocConcat(docList));
    }

    private static DocConcat BuildElseClause(ElseClauseSyntax @else)
    {
        // `else if (...)` — the inner IfStatementSyntax is emitted directly after the
        // `else ` keyword, which keeps the chain visually flat (no extra braces).
        if (@else.Statement is IfStatementSyntax nestedIf)
        {
            return new DocConcat(
                [
                    new DocLine(LineMode.Hard),
                    new DocText("else "),
                    Build(nestedIf),
                ]);
        }
        // Plain `else { ... }` — Allman: `else` on its own line above the body.
        return new DocConcat(
            [
                new DocLine(LineMode.Hard),
                new DocText("else"),
                BuildBody(@else.Statement),
            ]);
    }

    private static Doc BuildHeader(IfStatementSyntax @if)
    {
        // `if (cond)` — the `(` clings to `if`; for compound conditions the first
        // operand sits on this same line and the chops happen inside the parens.
        if (IsCompoundLogical(@if.Condition))
        {
            return new DocConcat(
                [
                    new DocText("if ("),
                    BuildChoppedCondition(@if.Condition),
                    new DocText(")"),
                ]);
        }
        return new DocText($"if ({OperandText(@if.Condition)})");
    }

    private static List<(string Operator, ExpressionSyntax Operand)> FlattenCompound(ExpressionSyntax condition)
    {
        // Roslyn parses `a && b && c` left-associatively as `((a && b) && c)`, so we
        // walk the left spine collecting (operator, right-operand) pairs, then push
        // the deepest left-operand on top. We only descend through operators of the
        // SAME kind as the top — so `a && b || c` (which Roslyn parses as
        // `(a && b) || c`) chops at the OUTER `||` only, preserving the precedence
        // grouping visually. The first entry has a sentinel empty operator string —
        // the caller renders it without a leading operator.
        var topKind = ((BinaryExpressionSyntax)condition).Kind();
        var stack = new Stack<(string Operator, ExpressionSyntax Operand)>();
        var current = condition;
        while (current is BinaryExpressionSyntax binary && binary.IsKind(topKind))
        {
            stack.Push((binary.OperatorToken.ValueText, binary.Right));
            current = binary.Left;
        }
        var operands = new List<(string Operator, ExpressionSyntax Operand)>(stack.Count + 1)
        {
            (string.Empty, current),
        };
        operands.AddRange(stack);
        return operands;
    }

    private static bool IsCompoundLogical(ExpressionSyntax expression)
        => expression is BinaryExpressionSyntax binary && IsLogicalOperator(binary);

    private static bool IsLogicalOperator(BinaryExpressionSyntax binary)
        => binary.IsKind(SyntaxKind.LogicalAndExpression)
            || binary.IsKind(SyntaxKind.LogicalOrExpression);

    private static string OperandText(ExpressionSyntax operand)
        => operand.NormalizeWhitespace().ToFullString().Trim();
}
