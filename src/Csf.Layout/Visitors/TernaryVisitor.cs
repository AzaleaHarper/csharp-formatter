using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a ternary (conditional) expression: <c>condition ? whenTrue : whenFalse</c>.
/// Spec § 4.3 — ternaries chop ALWAYS to three lines, even when they would fit inline:
/// the condition on its own line, then <c>?</c> and <c>:</c> at line start indented +1.
/// </summary>
/// <remarks>
/// Plan 2 / Task 16. Recurses into all three sub-expressions via <see cref="ExpressionVisitor"/>.
/// The shape is fixed (no <see cref="DocGroup"/>); the renderer always emits three lines.
/// </remarks>
internal static class TernaryVisitor
{
    public static Doc Build(
        ConditionalExpressionSyntax ternary)
        => new DocConcat(
            [
                // A multi-clause condition chops like any other body-level
                // binary (#305 ruling, 2026-08-28): the arms already sat on
                // their own lines while a 120-col `a && b` condition stayed
                // inline — chop-always parity now reaches it. First operand
                // stays on the current line; continuations at +1.
                ExpressionVisitor.BuildBodyLevelInline(
                    ternary
                        .Condition),
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            new DocLine(
                                LineMode.Hard),
                            new DocText(
                                "? "),
                            ExpressionVisitor.Build(
                                ternary
                                    .WhenTrue),
                            new DocLine(
                                LineMode.Hard),
                            new DocText(
                                ": "),
                            ExpressionVisitor.Build(
                                ternary
                                    .WhenFalse),
                        ])),
            ]);
}
