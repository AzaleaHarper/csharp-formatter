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
/// Spec § 4.3 mandates braces around every case body, but adding braces to a bare
/// <c>case 1: A(); break;</c> is a SYNTAX rewrite — round-trip equivalence rejects
/// it. Plan 2 throws on bare-case bodies; the Plan 3 rewriter will wrap them in
/// <c>{ … }</c> upstream of layout. Same precedent as
/// <see cref="IfStatementVisitor"/>'s bare-body handling.
/// </para>
/// <para>
/// A "braced" case body is a <see cref="SwitchSectionSyntax"/> whose
/// <see cref="SwitchSectionSyntax.Statements"/> list contains EXACTLY one
/// <see cref="BlockSyntax"/>. Bare-case lists (one or more non-block statements,
/// e.g. <c>A(); break;</c>) trigger the throw.
/// </para>
/// </remarks>
internal static class SwitchStatementVisitor
{
    public static Doc Build(SwitchStatementSyntax @switch)
        => new DocConcat(
            [
                new DocText($"switch ({HeaderExpressionText(@switch.Expression)})"),
                BuildBody(@switch.Sections),
            ]);

    private static DocConcat BuildBody(SyntaxList<SwitchSectionSyntax> sections)
    {
        if (sections.Count == 0)
        {
            return BuildEmptyBody();
        }
        return BuildPopulatedBody(sections);
    }

    private static DocConcat BuildEmptyBody()
        // `\n{\n}` — Allman empty switch body.
        => new DocConcat(
            [
                new DocLine(LineMode.Hard),
                new DocText("{"),
                new DocLine(LineMode.Hard),
                new DocText("}"),
            ]);

    private static DocConcat BuildPopulatedBody(SyntaxList<SwitchSectionSyntax> sections)
        => new DocConcat(
            [
                new DocLine(LineMode.Hard),
                new DocText("{"),
                new DocIndent(1, BuildSectionList(sections)),
                new DocLine(LineMode.Hard),
                new DocText("}"),
            ]);

    private static DocConcat BuildSection(SwitchSectionSyntax section)
    {
        // Each label on its own line, then the (single, required) braced body.
        var docList = new List<Doc>(section.Labels.Count + 1);
        foreach (var label in section.Labels)
        {
            docList.Add(new DocLine(LineMode.Hard));
            docList.Add(new DocText(LabelText(label)));
        }
        docList.Add(BuildSectionBody(section));
        return new DocConcat(docList);
    }

    private static Doc BuildSectionBody(SwitchSectionSyntax section)
    {
        // Spec § 4.3 requires braces around the case body. The only round-trip-safe
        // input shape is `case X: { stmt; break; }` — a single BlockSyntax statement.
        // Bare-case lists (e.g. `case X: A(); break;`) are Plan 3 rewriter scope.
        if (IsBracedBody(section))
        {
            return BlockVisitor.Build((BlockSyntax)section.Statements[0]);
        }
        throw new NotImplementedException(
            "case body braces (per spec § 4.3) require a syntax rewrite to wrap the "
            + "case statements in `{ … }`; the rewriter is Plan 3 rewriter scope");
    }

    private static DocConcat BuildSectionList(SyntaxList<SwitchSectionSyntax> sections)
    {
        var docList = new List<Doc>(sections.Count);
        foreach (var section in sections)
        {
            docList.Add(BuildSection(section));
        }
        return new DocConcat(docList);
    }

    private static string HeaderExpressionText(ExpressionSyntax expression)
        => expression.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim();

    private static bool IsBracedBody(SwitchSectionSyntax section)
        => section.Statements.Count == 1 && section.Statements[0] is BlockSyntax;

    private static string LabelText(SwitchLabelSyntax label)
        // `case 1:`, `default:`, `case int n when …:` — NormalizeWhitespace
        // canonicalizes spacing inside the label and includes the trailing `:`.
        => label.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim();
}
