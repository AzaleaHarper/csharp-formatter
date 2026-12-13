using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for the statement-form <see cref="SwitchStatementSyntax"/>. Spec § 4.3
/// (case body always braces — even when single statement; <c>case</c> indented +1 from
/// <c>switch</c>, body +1 from <c>case</c>).
/// </summary>
/// <remarks>
/// The switch-EXPRESSION form (<c>x switch { 1 => "one", _ => "other" }</c>) is a
/// different syntax kind handled by the Phase D expression layout (Task 17), not this
/// visitor.
/// <para>
/// Spec § 4.3 mandates braces around every case body. Adding braces to a bare
/// <c>case 1: A(); break;</c> is a SYNTAX rewrite handled upstream by
/// <see cref="Rewriters.CaseBodyBraceRewriter"/>, which wraps the section's
/// statements in <c>{ … }</c>.
/// </para>
/// <para>
/// DOCUMENTED EXCEPTION: when a switch's sections share locals across the section
/// boundary (C# switch sections share one declaration space), brace-wrapping each
/// section would make those locals section-private and break compilation
/// (CS0103). For that rare shape <see cref="Rewriters.CaseBodyBraceRewriter"/>
/// deliberately leaves the whole switch bare, and this visitor renders the bare
/// case body directly — the section's statements indented +1 under the label,
/// with no synthetic braces.
/// </para>
/// <para>
/// A "braced" case body is a <see cref="SwitchSectionSyntax"/> whose
/// <see cref="SwitchSectionSyntax.Statements"/> list contains EXACTLY one
/// <see cref="BlockSyntax"/>; any other shape is rendered as a bare body.
/// </para>
/// </remarks>
internal static class SwitchStatementVisitor
{
    public static Doc Build(
        SwitchStatementSyntax @switch)
        => new DocConcat(
            [
                new DocText(
                    $"switch ({HeaderExpressionText(
                        @switch.Expression)}"),
                CommentVisitor
                    .OwnedTrailingComment(
                        @switch.Expression),
                new DocText(
                    ")"),
                BuildBody(
                    @switch.Sections),
            ]);

    private static string HeaderExpressionText(
        ExpressionSyntax expression)
        => NormalizedText
            .SafeNormalizedText(
                expression)
            .Trim();

    private static DocConcat BuildBody(
        SyntaxList<SwitchSectionSyntax> sections)
    {
        if (sections.Count == 0)
        {
            return BuildEmptyBody();
        }

        return BuildPopulatedBody(
            sections);
    }

    private static DocConcat BuildEmptyBody()
        // `\n{\n}` — Allman empty switch body.
        => new DocConcat(
            [
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "{"),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "}"),
            ]);

    private static DocConcat BuildPopulatedBody(
        SyntaxList<SwitchSectionSyntax> sections)
        => new DocConcat(
            [
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "{"),
                new DocIndent(
                    1,
                    BuildSectionList(
                        sections)),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "}"),
            ]);

    private static DocConcat BuildSectionList(
        SyntaxList<SwitchSectionSyntax> sections)
    {
        List<Doc> docList
            = new(
                sections.Count);

        foreach (var section in sections)
        {
            docList
                .Add(
                    BuildSection(
                        section));
        }

        return new DocConcat(
            docList);
    }

    private static DocConcat BuildSection(
        SwitchSectionSyntax section)
    {
        // Each label on its own line, then the (single, required) braced body.
        List<Doc> docList
            = new(
                section.Labels.Count + 1);

        foreach (var label in section
                .Labels)
        {
            docList
                .Add(
                    new DocLine(
                        LineMode.Hard));

            docList
                .Add(
                    CommentVisitor
                        .BuildLeading(
                            label)); // preserve a leading // comment on the case/default label (#256)

            docList
                .Add(
                    LabelDoc(
                        label));
        }

        docList
            .Add(
                BuildSectionBody(
                    section));

        return new DocConcat(
            docList);
    }

    /// <summary>
    /// A label: a <c>case pattern when condition:</c> label stays on one line while the line
    /// fits, and otherwise its when clause is laid out as a switch arm's is
    /// (<see cref="WhenClauseLayout"/>, her ruling 2026-12-13): on the next line one level in
    /// while that line fits, else on the pattern's line with its condition broken there; a
    /// compound condition stays on the pattern's line while its first operand fits there.
    /// </summary>
    private static Doc LabelDoc(
        SwitchLabelSyntax label)
        => label is CasePatternSwitchLabelSyntax
        {
            WhenClause: { } whenClause
        } casePattern
            ? FlatWhileItFits
                .Build(
                    label,
                    new DocText(
                        LabelText(
                            label)),
                    () =>
                        new DocConcat(
                            [
                                new DocText(
                                    $"case {NormalizedText.SafeNormalizedText(casePattern.Pattern).Trim()}"),
                                WhenClauseLayout
                                    .Build(
                                        new DocText(
                                            ":"),
                                        () => new DocText(":"),
                                        whenClause),
                            ]))
            : new DocText(
                LabelText(
                    label));

    private static string LabelText(
        SwitchLabelSyntax label)
        // `case 1:`, `default:`, `case int n when …:` — NormalizeWhitespace
        // canonicalizes spacing inside the label and includes the trailing `:`.
        // SafeNormalizedText keeps a verbatim escaped-quote interpolated `case`
        // constant / `when` filter intact (issue #241).
        => NormalizedText
            .SafeNormalizedText(
                label)
            .Trim();

    private static Doc BuildSectionBody(
        SwitchSectionSyntax section)
    {
        // Spec § 4.3 requires braces around the case body, and CaseBodyBraceRewriter
        // wraps bare bodies into a single BlockSyntax upstream.
        if (IsBracedBody(section))
        {
            return BlockVisitor
                .Build(
                    (BlockSyntax)section
                        .Statements[0]);
        }

        // DOCUMENTED EXCEPTION to § 4.3: a switch whose sections share locals across
        // the section boundary cannot be brace-wrapped without breaking name
        // resolution (CS0103), so CaseBodyBraceRewriter deliberately leaves it bare.
        // Render the bare statement list directly, indented +1 under the label.
        return BlockVisitor
            .BuildBareStatementList(
                section.Statements);
    }

    private static bool IsBracedBody(
        SwitchSectionSyntax section)
        => section.Statements.Count == 1
            && section.Statements[0] is BlockSyntax;
}
