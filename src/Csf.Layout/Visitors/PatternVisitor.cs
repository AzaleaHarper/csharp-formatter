using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for any <see cref="PatternSyntax"/> kind. Spec § 4.3 — recursive
/// patterns with ≥ 1 property sub-pattern chop_always, and non-empty list patterns
/// chop one element per line (Plan 4 Task 24e rule 3); everything else (constants,
/// types, relational ops, <c>and</c>/<c>or</c>/<c>not</c>, var patterns, declaration
/// patterns, the discard <c>_</c>) renders inline.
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
    public static Doc Build(
        PatternSyntax pattern)
        => pattern switch
        {
            BinaryPatternSyntax binary => BuildBinary(
                binary),
            ConstantPatternSyntax constant => BuildInline(
                constant),
            DeclarationPatternSyntax declaration => BuildInline(
                declaration),
            DiscardPatternSyntax discard => BuildInline(
                discard),
            ListPatternSyntax list => BuildList(
                list),
            SlicePatternSyntax slice => BuildSlice(
                slice),
            ParenthesizedPatternSyntax parenthesized => BuildParenthesized(
                parenthesized),
            RecursivePatternSyntax recursive => BuildRecursive(
                recursive),
            RelationalPatternSyntax relational => BuildInline(
                relational),
            TypePatternSyntax type => BuildInline(
                type),
            UnaryPatternSyntax unary => BuildUnary(
                unary),
            VarPatternSyntax @var => BuildInline(
                @var),
            _ => BuildInline(
                pattern),
        };

    private static DocConcat BuildBinary(
        BinaryPatternSyntax binary)
        // Plan 4 Task 24f gap 7: a pattern combinator (`and` / `or`) wraps like a
        // binary operator — the left pattern stays on the line, the combinator leads
        // a continuation line at the surrounding indent. Recurse into each side so
        // nested combinators chop independently.
        => new DocConcat(
            [
                Build(
                    binary
                        .Left),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    $"{binary
                        .OperatorToken
                        .Text} "),
                Build(
                    binary
                        .Right),
            ]);

    private static DocText BuildInline(
        SyntaxNode pattern)
        => new DocText(
            NormalizedText
                .SafeNormalizedText(
                    pattern)
                .Trim());

    private static Doc BuildList(
        ListPatternSyntax list)
    {
        // Plan 4 Task 24e rule 3: a non-empty list pattern chops one element per
        // line, Allman-bracketed — `[` and `]` on their own lines, elements at +1.
        // An empty `[]` stays inline. The optional designation (`[..] rest`) glues
        // to the close-bracket line. Each element recurses so a nested list /
        // recursive pattern chops independently.
        if (list.Patterns.Count == 0)
        {
            return BuildInline(
                list);
        }

        var designationText
            = list
                .Designation is null
                ? ""
                : $" {list
                    .Designation
                    .WithoutTrivia()
                    .NormalizeWhitespace()
                    .ToFullString()
                    .Trim()}";

        return new DocConcat(
            [
                new DocText(
                    "["),
                new DocIndent(
                    1,
                    BuildListElements(
                        list)),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    $"]{designationText}"),
            ]);
    }

    private static DocConcat BuildListElements(
        ListPatternSyntax list)
    {
        var hasTrailingComma
            = list
                .Patterns
                .HasTrailingComma();

        List<Doc> docList
            = new(
                list.Patterns.Count * 3);

        for (
            var index
                = 0;
            index < list.Patterns.Count;
            index++)
        {
            var isLast
                = index
                    == list.Patterns.Count - 1;

            docList
                .Add(
                    new DocLine(
                        LineMode.Hard));

            docList
                .Add(
                    Build(
                        list
                            .Patterns[index]));

            if (!isLast
                || hasTrailingComma)
            {
                docList
                    .Add(
                        new DocText(
                            ","));
            }
        }

        return new DocConcat(
            docList);
    }

    private static Doc BuildSlice(
        SlicePatternSyntax slice)
        // `..` or `..pattern` — the slice marker, optionally followed by a
        // sub-pattern that recurses (e.g. `..var rest`).
        => slice
            .Pattern is null
            ? new DocText(
                "..")
            : new DocConcat(
                [
                    new DocText(
                        ".."),
                    Build(
                        slice
                            .Pattern)
                ]);

    private static DocConcat BuildParenthesized(
        ParenthesizedPatternSyntax parenthesized)
        // `(inner-pattern)` — preserve the explicit grouping, but recurse so a
        // recursive pattern inside still chops.
        => new DocConcat(
            [
                new DocText(
                    "("),
                Build(
                    parenthesized
                        .Pattern),
                new DocText(
                    ")"),
            ]);

    private static Doc BuildRecursive(
        RecursivePatternSyntax recursive)
    {
        // Header is `[Type][PositionalPatternClause]` joined inline — these
        // appear before the property `{ … }` block when present (e.g. `Foo(1, 2) { X: 3 }`,
        // though that combination is rare).
        var headerText
            = BuildRecursiveHeaderText(
                recursive);

        var propertyPatternClauseSyntax
            = recursive
                .PropertyPatternClause;

        if (propertyPatternClauseSyntax is null
            || propertyPatternClauseSyntax.Subpatterns.Count == 0)
        {
            // No property clause, or empty `{ }` — render fully inline via
            // NormalizeWhitespace (which preserves `Type { } v` etc.).
            return BuildInline(
                recursive);
        }

        return BuildRecursiveWithProperties(
            recursive
                .Designation,
            headerText,
            propertyPatternClauseSyntax);
    }

    private static string BuildRecursiveHeaderText(
        RecursivePatternSyntax recursive)
    {
        // `Type` and/or `(positional)` rendered as plain text — both are inline
        // forms even when the recursive pattern has properties that chop. A
        // standalone `{ … }` (no Type, no positional) yields an empty header.
        var typeText
            = recursive
                .Type
                ?.WithoutTrivia()
                .NormalizeWhitespace()
                .ToFullString()
                .Trim()
                ?? "";

        var positionalText
            = recursive
                .PositionalPatternClause is { } positionalPatternClause
                ? NormalizedText
                    .SafeNormalizedText(
                        positionalPatternClause)
                    .Trim()
                : "";

        return $"{typeText}{positionalText}";
    }

    private static DocConcat BuildRecursiveWithProperties(
        VariableDesignationSyntax? designation,
        string headerText,
        PropertyPatternClauseSyntax propertyClause)
    {
        // Shape: `<header>\n{\n    sub1,\n    sub2\n}<designation>`. The brace
        // block aligns with the surrounding context (Allman: `{` and `}` at the
        // pattern's own indent level) and the sub-patterns sit one level deeper.
        // The designation (`v` in `Type { X: 1 } v`) is glued to the close brace
        // line — it's a simple identifier, not a layout-bearing form.
        //
        // Trailing comma after the last sub-pattern follows the author's
        // choice (same precedent as InitializerVisitor / § 4.6 line 231): the
        // spec's "trailing comma after every sub-pattern" rule is a Plan 3
        // rewriter responsibility — adding a separator here would change the
        // parsed tree and fail the round-trip check.
        var subpatternDocs
            = propertyClause
                .Subpatterns
                .Select(
                    BuildSubpattern)
                .ToList();

        var hasTrailingComma
            = propertyClause
                .Subpatterns
                .HasTrailingComma();

        var designationText
            = designation is null
                ? ""
                : $" {designation
                    .WithoutTrivia()
                    .NormalizeWhitespace()
                    .ToFullString()
                    .Trim()}";

        DocConcat docConcat
            = new(
                [
                    new DocLine(
                        LineMode.Hard),
                    new DocText(
                        "{"),
                    new DocIndent(
                        1,
                        BuildSubpatternList(
                            hasTrailingComma,
                            subpatternDocs)),
                    new DocLine(
                        LineMode.Hard),
                    new DocText(
                        $"}}{designationText}"),
                ]);

        var doc
            = headerText.Length == 0
                ? (Doc)DocEmpty.Instance
                : new DocText(
                    headerText);

        return new DocConcat(
            [
                doc,
                docConcat
            ]);
    }

    private static DocConcat BuildSubpatternList(
        bool hasTrailingComma,
        List<Doc> subpatternDocs)
    {
        List<Doc> docList
            = new(
                subpatternDocs.Count * 3);

        for (
            var index
                = 0;
            index < subpatternDocs.Count;
            index++)
        {
            var isLast
                = index
                    == subpatternDocs.Count - 1;

            docList
                .Add(
                    new DocLine(
                        LineMode.Hard));

            docList
                .Add(
                    subpatternDocs[index]);

            if (!isLast
                || hasTrailingComma)
            {
                docList
                    .Add(
                        new DocText(
                            ","));
            }
        }

        return new DocConcat(
            docList);
    }

    private static DocConcat BuildUnary(
        UnaryPatternSyntax unary)
        // `not Y` — single space between operator and operand, recurse so a
        // `not { X: 1 }` chops the inner recursive pattern.
        => new DocConcat(
            [
                new DocText(
                    $"{unary
                        .OperatorToken
                        .Text} "),
                Build(
                    unary
                        .Pattern),
            ]);

    private static Doc BuildSubpattern(
        SubpatternSyntax subpattern)
    {
        // `name: pattern` (most common) or just `pattern` (rare positional sub-form).
        // The expression-colon form `Body.IsValid: true` uses ExpressionColon, the
        // identifier form `X: true` uses NameColon. Both render the same: text
        // before `:` from NormalizeWhitespace, then space, then recursive pattern.
        var labelText
            = SubpatternLabelText(
                subpattern);

        var doc
            = Build(
                subpattern
                    .Pattern);

        if (labelText.Length == 0)
        {
            return doc;
        }

        return new DocConcat(
            [
                new DocText(
                    labelText),
                doc
            ]);
    }

    private static string SubpatternLabelText(
        SubpatternSyntax subpattern)
    {
        // `name:` for the identifier label form; `expr:` for the dotted-expression
        // form (C# 10+ extended property pattern: `Body.IsValid: true`). When the
        // sub-pattern has no label (positional pattern element), return empty.
        if (subpattern
                .ExpressionColon is { } expressionColon)
        {
            var expressionText
                = expressionColon
                    .Expression
                    .WithoutTrivia()
                    .NormalizeWhitespace()
                    .ToFullString()
                    .Trim();

            return $"{expressionText}: ";
        }

        if (subpattern
                .NameColon is { } nameColon)
        {
            return $"{nameColon
                .Name
                .Identifier
                .ValueText}: ";
        }

        return "";
    }
}
