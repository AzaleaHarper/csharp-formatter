using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a <see cref="DeclarationExpressionSyntax"/> — the
/// <c>var (a, b)</c> / <c>(int x, string y)</c> form that appears as the LHS of a
/// tuple deconstruction assignment, or the <c>out var x</c> argument form.
/// Spec § 4.3 — when the designation is a parenthesized list of ≥ 2 items the
/// declaration chops_always, mirroring tuple literals.
/// </summary>
/// <remarks>
/// Plan 2 / Task 18. Two designations are common here:
/// <list type="bullet">
///   <item><see cref="ParenthesizedVariableDesignationSyntax"/> —
///     <c>var (a, b) = …</c>; chop when ≥ 2 designators.</item>
///   <item><see cref="SingleVariableDesignationSyntax"/> —
///     <c>out var x</c>; always inline.</item>
/// </list>
/// The discard form <c>out var _</c> is <see cref="DiscardDesignationSyntax"/>;
/// it also renders inline.
/// </remarks>
internal static class DeclarationExpressionVisitor
{
    public static Doc Build(
        DeclarationExpressionSyntax declaration)
    {
        if (IsChoppedParenthesizedDesignation(declaration))
        {
            return BuildChoppedDesignation(
                declaration);
        }

        return BuildInline(
            declaration);
    }

    private static bool IsChoppedParenthesizedDesignation(
        DeclarationExpressionSyntax declaration)
        => declaration
            .Designation is ParenthesizedVariableDesignationSyntax parenthesized
            && parenthesized.Variables.Count >= 2;

    private static DocConcat BuildChoppedDesignation(
        DeclarationExpressionSyntax declaration)
    {
        // `<type> (\n    a,\n    b)` — type token (typically `var`) followed by
        // a space, then the chopped paren block. Designators are simple
        // identifiers (or nested parenthesized designations); we render each
        // via NormalizeWhitespace which produces the trimmed name.
        var typeText
            = declaration
                .Type
                .WithoutTrivia()
                .NormalizeWhitespace()
                .ToFullString()
                .Trim();

        var parenthesizedVariableDesignationSyntax
            = (ParenthesizedVariableDesignationSyntax)declaration
                .Designation;

        var designatorDocs
            = parenthesizedVariableDesignationSyntax
                .Variables
                .Select(
                    BuildDesignator)
                .ToList();

        return new DocConcat(
            [
                new DocText(
                    $"{typeText} ("),
                new DocIndent(
                    1,
                    BuildChoppedItems(
                        designatorDocs)),
            ]);
    }

    private static DocConcat BuildChoppedItems(
        List<Doc> designatorDocs)
    {
        List<Doc> docList
            = new(
                designatorDocs.Count * 3 + 1);

        for (
            var index
                = 0;
            index < designatorDocs.Count;
            index++)
        {
            var isLast
                = index
                    == designatorDocs.Count - 1;

            docList
                .Add(
                    new DocLine(
                        LineMode.Hard));

            docList
                .Add(
                    designatorDocs[index]);

            docList
                .Add(
                    new DocText(
                        isLast
                            ? ")"
                            : ","));
        }

        return new DocConcat(
            docList);
    }

    private static DocText BuildInline(
        DeclarationExpressionSyntax declaration)
        => new DocText(
            declaration
                .WithoutTrivia()
                .NormalizeWhitespace()
                .ToFullString()
                .Trim());

    private static Doc BuildDesignator(
        VariableDesignationSyntax designator)
        => new DocText(
            designator
                .WithoutTrivia()
                .NormalizeWhitespace()
                .ToFullString()
                .Trim());
}
