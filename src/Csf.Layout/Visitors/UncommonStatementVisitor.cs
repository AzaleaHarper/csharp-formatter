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
/// The empty statement (a bare <c>;</c>) is dead code; the spec says single-statement
/// bodies always get braces and a stray <c>;</c> carries no meaning, so it renders as
/// <see cref="DocEmpty"/> — nothing. The round-trip check tolerates this because
/// <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/> collapses empty statements
/// the same way. A <see cref="LabeledStatementSyntax"/> whose labeled statement is
/// itself empty (<c>Label:;</c>) keeps the label — only the trailing <c>;</c> drops.
/// </remarks>
internal static class UncommonStatementVisitor
{
    /// <summary>
    /// True for the four statement kinds this visitor handles. Used by
    /// <see cref="BlockVisitor"/>'s dispatch.
    /// </summary>
    public static bool IsUncommon(StatementSyntax statement)
        => statement is CheckedStatementSyntax
            or EmptyStatementSyntax
            or GotoStatementSyntax
            or LabeledStatementSyntax;

    public static Doc Build(StatementSyntax statement) => statement switch
    {
        CheckedStatementSyntax @checked => BuildChecked(@checked),
        EmptyStatementSyntax => DocEmpty.Instance,
        GotoStatementSyntax @goto => BuildGoto(@goto),
        LabeledStatementSyntax labeled => BuildLabeled(labeled),
        _ => throw new ArgumentException(
            $"UncommonStatementVisitor does not handle {statement.GetType().Name}",
            nameof(statement)),
    };

    private static DocConcat BuildChecked(CheckedStatementSyntax @checked)
        // Keyword is `checked` or `unchecked`; the body is always a BlockSyntax for
        // the statement form. Allman-braced body, same shape as `unsafe { ... }`.
        => new DocConcat(
            [
                new DocText(@checked.Keyword.ValueText),
                BlockVisitor.Build(@checked.Block),
            ]);

    private static DocText BuildGoto(GotoStatementSyntax @goto)
        // Covers `goto label;`, `goto case X;`, and `goto default;` — a single line.
        => new DocText(@goto.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim());

    private static DocConcat BuildLabeled(LabeledStatementSyntax labeled)
        // `Label:` on its own line, then the labeled statement at the same indent.
        => new DocConcat(
            [
                new DocText($"{labeled.Identifier.ValueText}:"),
                new DocLine(LineMode.Hard),
                BlockVisitor.BuildTopLevelStatement(labeled.Statement),
            ]);
}
