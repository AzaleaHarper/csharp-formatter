using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for <c>checked</c>/<c>unchecked</c> blocks, <c>goto</c>, labeled statements
/// and the empty statement.
/// </summary>
/// <remarks>
/// An empty statement renders as <c>;</c>: dropping it would change the tree and fail the
/// round-trip check (<see cref="Rewriters.RedundantEmptyStatementRewriter"/> removes the ones
/// that can go, spec § 12).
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
            _ => throw new ArgumentException(
                $"UncommonStatementVisitor does not handle {statement.GetType().Name}",
                nameof(statement)),
        };

    private static DocConcat BuildChecked(
        CheckedStatementSyntax @checked)
        => new DocConcat(
            [
                new DocText(
                    @checked
                        .Keyword
                        .ValueText),
                BlockVisitor
                    .Build(
                        @checked
                            .Block),
            ]);

    private static DocText BuildGoto(
        GotoStatementSyntax @goto)
        => new DocText(
            NormalizedText
                .SafeFlatText(
                    @goto));

    private static DocConcat BuildLabeled(
        LabeledStatementSyntax labeled)
        => new DocConcat(
            [
                new DocText(
                    $"{labeled
                        .Identifier
                        .IdentifierText()}:"),
                NamesItsStatement(
                    labeled)
                    ? DocEmpty.Instance
                    : LayoutConstants.BlankLine(),
                DocLine.Hard,
                BlockVisitor
                    .BuildTopLevelStatement(
                        labeled
                            .Statement),
            ]);

    // A label on a loop or switch is the name `break`/`continue` address, so it hugs it.
    private static bool NamesItsStatement(
        LabeledStatementSyntax labeled)
        => labeled
            .Statement switch
        {
            LabeledStatementSyntax innerLabeled => NamesItsStatement(
                innerLabeled),
            CommonForEachStatementSyntax
                or DoStatementSyntax
                or ForStatementSyntax
                or SwitchStatementSyntax
                or WhileStatementSyntax => true,
            _ => false,
        };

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
