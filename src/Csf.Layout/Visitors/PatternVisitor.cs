using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for any <see cref="PatternSyntax"/> kind. Spec § 4.3 — recursive
/// patterns with ≥ 1 property sub-pattern chop_always; everything else (constants,
/// types, relational ops, <c>and</c>/<c>or</c>/<c>not</c>, list patterns, var
/// patterns, declaration patterns, the discard <c>_</c>) renders inline.
/// </summary>
/// <remarks>
/// Plan 2 / Task 18. C# has 11 concrete <c>PatternSyntax</c> kinds; this visitor
/// dispatches on the runtime type. The chop_always trigger for the recursive
/// pattern (<c>{ X: 1, Y: 2 }</c>, <c>Type { X: 1 } v</c>, <c>(a, b)</c>) is the
/// PROPERTY pattern clause — the brace-delimited one. A bare positional clause
/// (<c>(a, b)</c>) without a property clause stays inline today; the spec calls
/// out property sub-patterns specifically.
/// <para>
/// Sub-patterns of the recursive pattern recurse through <see cref="Build"/>, so
/// a nested <c>{ X: { Y: 1 } }</c> chops at every level. Inline forms (constant,
/// type, relational, var-without-deconstruction, declaration, discard) render
/// via <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/> for canonical
/// spacing — those forms have no internal layout to preserve.
/// </para>
/// </remarks>
internal static class PatternVisitor
{
    public static Doc Build(PatternSyntax pattern) => pattern switch
    {
        BinaryPatternSyntax binary => BuildBinary(binary),
        ConstantPatternSyntax constant => BuildInline(constant),
        DeclarationPatternSyntax declaration => BuildInline(declaration),
        DiscardPatternSyntax discard => BuildInline(discard),
        ListPatternSyntax list => BuildInline(list),
        ParenthesizedPatternSyntax parenthesized => BuildParenthesized(parenthesized),
        RecursivePatternSyntax recursive => BuildRecursive(recursive),
        RelationalPatternSyntax relational => BuildInline(relational),
        TypePatternSyntax type => BuildInline(type),
        UnaryPatternSyntax unary => BuildUnary(unary),
        VarPatternSyntax @var => BuildInline(@var),
        _ => BuildInline(pattern),
    };

    private static DocConcat BuildBinary(BinaryPatternSyntax binary)
        // `Left or Right` / `Left and Right` — single space around the operator,
        // recurse into each side so nested combinators chop independently.
        => new DocConcat(
            [
                Build(binary.Left),
                new DocText($" {binary.OperatorToken.Text} "),
                Build(binary.Right),
            ]);

    private static DocText BuildInline(SyntaxNode pattern)
        => new DocText(pattern.NormalizeWhitespace().ToFullString().Trim());

    private static DocConcat BuildParenthesized(ParenthesizedPatternSyntax parenthesized)
        // `(inner-pattern)` — preserve the explicit grouping, but recurse so a
        // recursive pattern inside still chops.
        => new DocConcat(
            [
                new DocText("("),
                Build(parenthesized.Pattern),
                new DocText(")"),
            ]);

    private static Doc BuildRecursive(RecursivePatternSyntax recursive)
    {
        // Header is `[Type][PositionalPatternClause]` joined inline — these
        // appear before the property `{ … }` block when present (e.g. `Foo(1, 2) { X: 3 }`,
        // though that combination is rare).
        var headerText = BuildRecursiveHeaderText(recursive);
        var propertyClause = recursive.PropertyPatternClause;
        if (propertyClause is null || propertyClause.Subpatterns.Count == 0)
        {
            // No property clause, or empty `{ }` — render fully inline via
            // NormalizeWhitespace (which preserves `Type { } v` etc.).
            return BuildInline(recursive);
        }
        return BuildRecursiveWithProperties(headerText, propertyClause, recursive.Designation);
    }

    private static string BuildRecursiveHeaderText(RecursivePatternSyntax recursive)
    {
        // `Type` and/or `(positional)` rendered as plain text — both are inline
        // forms even when the recursive pattern has properties that chop. A
        // standalone `{ … }` (no Type, no positional) yields an empty header.
        var typeText = recursive.Type?.NormalizeWhitespace().ToFullString().Trim() ?? "";
        var positionalText = recursive.PositionalPatternClause?.NormalizeWhitespace().ToFullString().Trim() ?? "";
        return $"{typeText}{positionalText}";
    }

    private static DocConcat BuildRecursiveWithProperties(
        string headerText,
        PropertyPatternClauseSyntax propertyClause,
        VariableDesignationSyntax? designation)
    {
        // Shape: `<header>\n    {\n        sub1,\n        sub2\n    }<designation>`.
        // The brace block sits at +1 indent from the surrounding context and the
        // sub-patterns at +2. The designation (`v` in `Type { X: 1 } v`) is
        // glued to the close brace line — it's a simple identifier, not a
        // layout-bearing form.
        //
        // Trailing comma after the last sub-pattern follows the author's
        // choice (same precedent as InitializerVisitor / § 4.6 line 231): the
        // spec's "trailing comma after every sub-pattern" rule is a Plan 3
        // rewriter responsibility — adding a separator here would change the
        // parsed tree and fail the round-trip check.
        var subpatternDocs = propertyClause.Subpatterns.Select(BuildSubpattern).ToList();
        var hasTrailingComma = HasAuthoredTrailingComma(propertyClause);
        var designationText = designation is null
            ? ""
            : $" {designation.NormalizeWhitespace().ToFullString().Trim()}";
        var bracedBlock = new DocConcat(
            [
                new DocLine(LineMode.Hard),
                new DocText("{"),
                new DocIndent(1, BuildSubpatternList(subpatternDocs, hasTrailingComma)),
                new DocLine(LineMode.Hard),
                new DocText($"}}{designationText}"),
            ]);
        var prefix = headerText.Length == 0
            ? (Doc)DocEmpty.Instance
            : new DocText(headerText);
        return new DocConcat(
            [
                prefix,
                new DocIndent(1, bracedBlock),
            ]);
    }

    private static Doc BuildSubpattern(SubpatternSyntax subpattern)
    {
        // `name: pattern` (most common) or just `pattern` (rare positional sub-form).
        // The expression-colon form `Body.IsValid: true` uses ExpressionColon, the
        // identifier form `X: true` uses NameColon. Both render the same: text
        // before `:` from NormalizeWhitespace, then space, then recursive pattern.
        var labelText = SubpatternLabelText(subpattern);
        var patternDoc = Build(subpattern.Pattern);
        if (labelText.Length == 0)
        {
            return patternDoc;
        }
        return new DocConcat([new DocText(labelText), patternDoc]);
    }

    private static DocConcat BuildSubpatternList(List<Doc> subpatternDocs, bool hasTrailingComma)
    {
        var docList = new List<Doc>(subpatternDocs.Count * 3);
        for (var index = 0; index < subpatternDocs.Count; index++)
        {
            var isLast = index == subpatternDocs.Count - 1;
            docList.Add(new DocLine(LineMode.Hard));
            docList.Add(subpatternDocs[index]);
            if (!isLast || hasTrailingComma)
            {
                docList.Add(new DocText(","));
            }
        }
        return new DocConcat(docList);
    }

    private static bool HasAuthoredTrailingComma(PropertyPatternClauseSyntax propertyClause)
        // Roslyn's SeparatedSyntaxList exposes one fewer separator than items
        // when there's no trailing comma; equal counts mean the author wrote a
        // trailing `,`. Same shape as InitializerVisitor / SwitchExpressionVisitor.
        => propertyClause.Subpatterns.GetSeparators().Count() == propertyClause.Subpatterns.Count;

    private static DocConcat BuildUnary(UnaryPatternSyntax unary)
        // `not Y` — single space between operator and operand, recurse so a
        // `not { X: 1 }` chops the inner recursive pattern.
        => new DocConcat(
            [
                new DocText($"{unary.OperatorToken.Text} "),
                Build(unary.Pattern),
            ]);

    private static string SubpatternLabelText(SubpatternSyntax subpattern)
    {
        // `name:` for the identifier label form; `expr:` for the dotted-expression
        // form (C# 10+ extended property pattern: `Body.IsValid: true`). When the
        // sub-pattern has no label (positional pattern element), return empty.
        if (subpattern.ExpressionColon is { } expressionColon)
        {
            var expressionText = expressionColon.Expression.NormalizeWhitespace().ToFullString().Trim();
            return $"{expressionText}: ";
        }
        if (subpattern.NameColon is { } nameColon)
        {
            return $"{nameColon.Name.Identifier.ValueText}: ";
        }
        return "";
    }
}
