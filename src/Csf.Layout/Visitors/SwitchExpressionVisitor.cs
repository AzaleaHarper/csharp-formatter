using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for the C# 8+ <see cref="SwitchExpressionSyntax"/>:
/// <c>state switch { … }</c>. Spec § 4.3 — every arm on its own line; the
/// result expression ALWAYS wraps to a new line at +1 indent after <c>=&gt;</c>;
/// trailing comma after every arm including the last.
/// </summary>
/// <remarks>
/// Plan 2 / Task 18. The switch-EXPRESSION is distinct from the
/// switch-STATEMENT (<see cref="SwitchStatementSyntax"/>); the two share the
/// keyword but have different layout rules and live in different visitors.
/// <para>
/// Each arm renders as <c>pattern[ when filter] =&gt;\n    result,</c> — pattern
/// via <see cref="PatternVisitor"/>, result via <see cref="ExpressionVisitor"/>
/// at +1 indent from the arm. The whole arm-block is a brace-delimited list
/// at +1 indent under the surrounding context, mirroring the object-initializer
/// shape but with switch-arm-specific arm rendering.
/// </para>
/// </remarks>
internal static class SwitchExpressionVisitor
{
    public static Doc Build(SwitchExpressionSyntax @switch)
        => new DocConcat(
            [
                ExpressionVisitor.Build(@switch.GoverningExpression),
                new DocText(" switch"),
                BuildArmsBlock(@switch.Arms),
            ]);

    private static DocConcat BuildArm(SwitchExpressionArmSyntax arm)
        // `pattern[ when filter] =>\n    result` — pattern + optional when-clause
        // on the arm line, `=>` at line end, result on the next line at +1 indent.
        // The trailing comma after every arm is added by BuildArmList, not here,
        // so the comma sits on the same line as the (wrapped) result.
        => new DocConcat(
            [
                PatternVisitor.Build(arm.Pattern),
                BuildWhenClause(arm.WhenClause),
                new DocText(" =>"),
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            new DocLine(LineMode.Hard),
                            ExpressionVisitor.Build(arm.Expression),
                        ])),
            ]);

    private static DocConcat BuildArmList(SeparatedSyntaxList<SwitchExpressionArmSyntax> arms)
    {
        // Spec § 4.3 calls for a trailing comma after EVERY arm including the
        // last — but adding one when the author omitted it is a SYNTAX REWRITE
        // (the parsed tree gains a separator) and would fail the round-trip
        // safety check. Same precedent as InitializerVisitor (and § 4.6 line 231):
        // Plan 2 preserves the author's trailing-comma choice; Plan 3's "Add
        // trailing comma" rewriter normalizes the input shape so this code
        // becomes correct without modification once that lands.
        var hasTrailingComma = HasAuthoredTrailingComma(arms);
        var docList = new List<Doc>(arms.Count * 3);
        for (var index = 0; index < arms.Count; index++)
        {
            var isLast = index == arms.Count - 1;
            docList.Add(new DocLine(LineMode.Hard));
            docList.Add(BuildArm(arms[index]));
            if (!isLast || hasTrailingComma)
            {
                docList.Add(new DocText(","));
            }
        }
        return new DocConcat(docList);
    }

    private static DocConcat BuildArmsBlock(SeparatedSyntaxList<SwitchExpressionArmSyntax> arms)
    {
        if (arms.Count == 0)
        {
            return BuildEmptyArmsBlock();
        }
        return BuildPopulatedArmsBlock(arms);
    }

    private static DocConcat BuildEmptyArmsBlock()
        // `\n{\n}` — Allman empty body. Rare but legal (e.g. exhaustive switch
        // over an empty enum).
        => new DocConcat(
            [
                new DocLine(LineMode.Hard),
                new DocText("{"),
                new DocLine(LineMode.Hard),
                new DocText("}"),
            ]);

    private static DocConcat BuildPopulatedArmsBlock(SeparatedSyntaxList<SwitchExpressionArmSyntax> arms)
        => new DocConcat(
            [
                new DocLine(LineMode.Hard),
                new DocText("{"),
                new DocIndent(1, BuildArmList(arms)),
                new DocLine(LineMode.Hard),
                new DocText("}"),
            ]);

    private static bool HasAuthoredTrailingComma(SeparatedSyntaxList<SwitchExpressionArmSyntax> arms)
        // Roslyn's SeparatedSyntaxList exposes one fewer separator than items
        // when there's no trailing comma; equal counts mean the author wrote a
        // trailing `,`. Same shape as InitializerVisitor.
        => arms.GetSeparators().Count() == arms.Count;

    private static Doc BuildWhenClause(WhenClauseSyntax? whenClause)
    {
        if (whenClause is null)
        {
            return DocEmpty.Instance;
        }
        // ` when <condition>` — single space before `when`, condition rendered
        // canonically via NormalizeWhitespace. The `when` filter is on the same
        // line as the pattern; only the result expression wraps after `=>`.
        var conditionText = whenClause.Condition.NormalizeWhitespace().ToFullString().Trim();
        return new DocText($" when {conditionText}");
    }
}
