using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for the uncommon statement kinds the common-path visitors do not
/// cover: <c>checked</c>/<c>unchecked</c> blocks, <c>goto</c> (including
/// <c>goto case</c>/<c>goto default</c>), labeled statements, and the empty
/// statement. Spec § 4.5 (Allman braces). Surfaced by the Plan 3 self-corpus run.
/// </summary>
/// <remarks>
/// The empty statement (a bare <c>;</c>) carries no behaviour, but it is still a node
/// in the syntax tree: <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/> does NOT
/// collapse an <see cref="EmptyStatementSyntax"/>. Dropping it would make the formatted
/// output structurally differ from the input and fail the round-trip safety check, so
/// it renders as a literal <c>;</c>. A <see cref="LabeledStatementSyntax"/> whose
/// labeled statement is itself empty (<c>Label:;</c>) keeps both the label and the
/// trailing <c>;</c>.
/// </remarks>
internal static class UncommonStatementVisitor
{
    public static Doc Build(
        StatementSyntax statement)
        => statement switch
        {
            CheckedStatementSyntax @checked => BuildChecked(
                @checked),
            EmptyStatementSyntax => new DocText(
                ";"),
            GotoStatementSyntax @goto => BuildGoto(
                @goto),
            LabeledStatementSyntax labeled => BuildLabeled(
                labeled),
            _ =>
                throw new ArgumentException(
                    $"UncommonStatementVisitor does not handle {statement.GetType().Name}",
                    nameof(statement)),
        };

    private static DocConcat BuildChecked(
        CheckedStatementSyntax @checked)
        // Keyword is `checked` or `unchecked`; the body is always a BlockSyntax for
        // the statement form. Allman-braced body, same shape as `unsafe { ... }`.
        => new DocConcat(
            [
                new DocText(
                    @checked
                        .Keyword
                        .ValueText),
                BlockVisitor
                    .Build(
                        @checked.Block),
            ]);

    private static DocText BuildGoto(
        GotoStatementSyntax @goto)
        // Covers `goto label;`, `goto case X;`, and `goto default;` — a single line.
        // `goto case` takes a constant expression that may be a verbatim escaped-quote
        // interpolated string, which SafeNormalizedText keeps intact (issue #241).
        => new DocText(
            NormalizedText
                .SafeNormalizedText(
                    @goto)
                .Trim());

    private static DocConcat BuildLabeled(
        LabeledStatementSyntax labeled)
        // `Label:` on its own line, then a blank line, then the labeled statement
        // (Plan 4 Task 24f gap 2). The label de-indents one level out from the
        // surrounding statements (Plan 4 Task 24e rule 6) — the outdent of the label's
        // leading line break is applied by BlockVisitor.AppendStatementSeparator; the
        // hard line here returns the inner statement to the block indent.
        => new DocConcat(
            [
                new DocText(
                    $"{labeled
                        .Identifier
                        .ValueText}:"),
                LayoutConstants.BlankLine(),
                new DocLine(
                    LineMode.Hard),
                BlockVisitor
                    .BuildTopLevelStatement(
                        labeled.Statement),
            ]);

    /// <summary>
    /// True for the four statement kinds this visitor handles. Used by
    /// <see cref="BlockVisitor"/>'s dispatch.
    /// </summary>
    public static bool IsUncommon(
        StatementSyntax statement)
        => statement is CheckedStatementSyntax
            or EmptyStatementSyntax
            or GotoStatementSyntax
            or LabeledStatementSyntax;
}
