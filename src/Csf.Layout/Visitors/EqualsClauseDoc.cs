using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Shared layout for the <c>= value</c> clause of an assignment or an initialized
/// declaration. Spec § 4.9 — single space around <c>=</c>. Plan 4 / Task 24c adds the
/// wrapping form: the operator moves onto its own continuation line, indented one level
/// past the assignment target.
/// </summary>
/// <remarks>
/// The wrapped shape is:
/// <code>
/// target
///     = value;
/// </code>
/// — <c>target</c> stays on its line; <c>= value</c> (and the caller's trailing
/// <c>;</c>) sit one indent level deeper.
/// <para>
/// <see cref="BuildInline"/> is the flat <c>target = value</c> form; <see cref="BuildWrapped"/>
/// is the broken form. The caller — <see cref="FieldVisitor"/>, <see cref="LocalDeclarationVisitor"/>,
/// or the assignment-statement arm of <see cref="BlockVisitor"/> — owns the decision:
/// a declaration with an initializer always wraps; an assignment statement wraps only
/// when its right-hand side is multi-line (<see cref="DocShape.IsMultiLine"/>); a
/// <c>Member = value</c> entry inside <c>{ }</c> initializer braces never wraps and so
/// never reaches this helper's wrapped form. The <paramref name="operatorText"/> is
/// <c>=</c> for a declaration and the compound token (<c>+=</c>, <c>??=</c>, …) for an
/// assignment.
/// </remarks>
internal static class EqualsClauseDoc
{
    /// <summary>Flat form: <c>target = value</c> on a single line.</summary>
    public static Doc BuildInline(Doc target, string operatorText, Doc value)
        => new DocConcat(
            [
                target,
                new DocText($" {operatorText} "),
                value,
            ]);

    /// <summary>
    /// Broken form: <c>target</c> on its line, <c>= value</c> one indent level deeper.
    /// </summary>
    public static Doc BuildWrapped(Doc target, string operatorText, Doc value)
        => new DocConcat(
            [
                target,
                new DocIndent(1, new DocConcat(
                    [
                        new DocLine(LineMode.Hard),
                        new DocText($"{operatorText} "),
                        value,
                    ])),
            ]);

    /// <summary>
    /// Broken form for an initialized declaration. Plan 4 Task 24f gap 1: a binary
    /// right-hand side keeps its first operand on the <c>= </c> line and wraps only the
    /// later operators below; every other expression renders below <c>= </c> as before.
    /// </summary>
    public static Doc BuildWrapped(Doc target, string operatorText, ExpressionSyntax value)
        => BuildWrapped(
            target,
            operatorText,
            ExpressionVisitor.BuildBodyLevelInline(value, operatorText.Length + 1));

    /// <summary>
    /// Builds the <c>= value</c> clause for an initialized declaration, choosing the
    /// shape from the right-hand side. Plan 4 Task 24f gap 5: a lambda initializer
    /// stays inline (<c>name = params =&gt; …</c> on one line, the lambda's own layout
    /// wrapping any chain body); every other initializer wraps the <c>=</c> onto its
    /// own continuation line.
    /// </summary>
    public static Doc BuildClause(Doc target, string operatorText, ExpressionSyntax value)
    {
        if (value is LambdaExpressionSyntax)
        {
            return BuildInline(target, operatorText, ExpressionVisitor.Build(value));
        }
        return BuildWrapped(target, operatorText, value);
    }
}
