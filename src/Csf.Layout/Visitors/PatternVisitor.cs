using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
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
        => Build(pattern, startLineIndent: 0);

    /// <summary>
    /// <paramref name="startLineIndent"/>: the indent, in levels relative to the
    /// pattern's base, of the line the pattern starts on — 0 when it starts on a line at
    /// its base; -1 inside an <c>if</c>/<c>while</c> condition, whose parentheses indent
    /// everything after the keyword's line; one level in when what is tested ends on a
    /// chopped line (<c>node</c> / <c>    .Kind is A</c>). An <c>and</c>/<c>or</c>
    /// continuation goes one level deeper than that line.
    /// </summary>
    public static Doc Build(
        PatternSyntax pattern,
        int startLineIndent)
        => pattern switch
        {
            BinaryPatternSyntax binary => BuildBinary(
                binary,
                startLineIndent),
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
                parenthesized,
                startLineIndent),
            RecursivePatternSyntax recursive => BuildRecursive(
                recursive),
            RelationalPatternSyntax relational => BuildInline(
                relational),
            TypePatternSyntax type => BuildInline(
                type),
            UnaryPatternSyntax unary => BuildUnary(
                startLineIndent,
                unary),
            VarPatternSyntax @var => BuildInline(
                @var),
            _ => BuildInline(
                pattern),
        };

    private static DocConcat BuildBinary(
        BinaryPatternSyntax binary,
        int startLineIndent)
    {
        // Plan 4 Task 24f gap 7: a pattern combinator (`and` / `or`) wraps like a
        // binary operator — the left pattern stays on the line, the combinator leads
        // a continuation line. That line sits one level deeper than the line the
        // pattern starts on (ruling 2026-12-12: at the line's own indent it read like
        // a new statement or a peer of the line), as csf indents `&&`/`||` chains. A
        // left operand that is itself a combinator belongs to the same chain and
        // shares its level; a combinator on the right binds tighter (`a or b and c`)
        // and starts on the continuation line, so it is indented again from there and
        // precedence shows.
        DocConcat continuation
            = new(
                [
                    new DocLine(
                        LineMode.Hard),
                    new DocText(
                        $"{binary
                            .OperatorToken
                            .Text} "),
                    Build(
                        binary.Right),
                ]);

        var continuationIndent
            = startLineIndent + 1;

        return new DocConcat(
            [
                binary
                    .Left is BinaryPatternSyntax leftChain
                    ? BuildBinary(
                        leftChain,
                        startLineIndent)
                    : Build(
                        binary.Left,
                        startLineIndent),
                continuationIndent switch
                {
                    > 0 => new DocIndent(
                        continuationIndent,
                        continuation),
                    < 0 => new DocOutdent(
                        -continuationIndent,
                        continuation),
                    _ => continuation,
                },
            ]);
    }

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
                    .NormalizeSpacing()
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
            var index = 0;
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
                        slice.Pattern)
                ]);

    private static DocConcat BuildParenthesized(
        ParenthesizedPatternSyntax parenthesized,
        int startLineIndent)
        // `(inner-pattern)` — preserve the explicit grouping, but recurse so a
        // recursive pattern inside still chops. The inner pattern starts on this
        // pattern's line.
        => new DocConcat(
            [
                new DocText(
                    "("),
                Build(
                    parenthesized.Pattern,
                    startLineIndent),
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
            var inline
                = BuildInline(
                    recursive);

            return propertyPatternClauseSyntax is null
                && recursive
                    .PositionalPatternClause is
                {
                    Subpatterns.Count: >= 2
                } positional
                && !SemanticContext.InFlatInterpolationHole
                && CommentVisitor
                    .HasNothingButWhitespaceInside(
                        recursive)
                ? new DocGroup(
                    new DocIfBreak(
                        WhenBroken: BuildChoppedPositional(
                            positional,
                            recursive),
                        WhenFlat: inline),
                    Id: new DocGroupId())
                : inline;
        }

        return BuildRecursiveWithProperties(
            recursive.Designation,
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
                .NormalizeSpacing()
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

    private static DocText BuildInline(
        SyntaxNode pattern)
        => new DocText(
            NormalizedText
                .SafeNormalizedText(
                    pattern)
                .Trim());

    /// <summary>
    /// A positional pattern too long for its line (<c>(Kind.A, Reason.B, false)</c>, a
    /// switch arm's tuple) chops as a tuple expression or an argument list does: the
    /// type and <c>(</c>, then one subpattern per line one level in, <c>)</c> and any
    /// designation on the last. Spec 4.2: wrap to the width.
    /// </summary>
    private static DocConcat BuildChoppedPositional(
        PositionalPatternClauseSyntax positional,
        RecursivePatternSyntax recursive)
    {
        var typeText
            = recursive
                .Type
                ?.WithoutTrivia()
                .NormalizeSpacing()
                .ToFullString()
                .Trim()
                ?? "";

        var subpatterns
            = positional
                .Subpatterns;

        List<Doc> items
            = new(
                subpatterns.Count * 3);

        for (
            var index = 0;
            index < subpatterns.Count;
            index++)
        {
            items
                .Add(
                    new DocLine(
                        LineMode.Hard));

            items
                .Add(
                    BuildSubpattern(
                        subpatterns[index]));

            items
                .Add(
                    new DocText(
                        index
                            == subpatterns.Count - 1
                            ? ")"
                            : ","));
        }

        if (recursive
                .Designation is { } designation)
        {
            items
                .Add(
                    new DocText(
                        $" {NormalizedText
                            .SafeNormalizedText(
                                designation)
                            .Trim()}"));
        }

        return new DocConcat(
            [
                new DocText(
                    $"{typeText}("),
                new DocIndent(
                    1,
                    new DocConcat(
                        items)),
            ]);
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
        // The subpatterns with their comments, as an argument list carries its arguments':
        // a comment above a subpattern, an inline `/* label */` before it (also one that
        // trails the previous comma), and a `// note` after a comma or after the last
        // subpattern. Left out, the round-trip check refused the file (audit L5,
        // 2026-12-13).
        var subpatternDocs
            = ArgumentListVisitor
                .RenderArguments(
                    propertyClause.Subpatterns,
                    propertyClause.OpenBraceToken,
                    BuildSubpattern);

        var separatorComments
            = ArgumentListVisitor
                .SeparatorComments(
                    propertyClause.Subpatterns);

        var hasTrailingComma
            = propertyClause
                .Subpatterns
                .HasTrailingComma();

        var designationText
            = designation is null
                ? ""
                : $" {designation
                    .WithoutTrivia()
                    .NormalizeSpacing()
                    .ToFullString()
                    .Trim()}";

        DocConcat docConcat
            = new(
                [
                    new DocLine(
                        LineMode.Hard),
                    new DocText(
                        "{"),
                    ArgumentListVisitor
                        .OpenParenTrailing(
                            propertyClause.OpenBraceToken),
                    new DocIndent(
                        1,
                        BuildSubpatternList(
                            hasTrailingComma,
                            separatorComments,
                            subpatternDocs)),
                    new DocLine(
                        LineMode.Hard),
                    ArgumentListVisitor
                        .CloseLeading(
                            propertyClause.CloseBraceToken),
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
                subpattern.Pattern);

        var leading
            = CommentVisitor
                .BuildArgumentLeading(
                    subpattern);

        if (labelText.Length == 0)
        {
            return leading is DocEmpty
                ? doc
                : new DocConcat(
                    [
                        leading,
                        doc,
                    ]);
        }

        return new DocConcat(
            [
                leading,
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
                    .NormalizeSpacing()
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
                .IdentifierText()}: ";
        }

        return "";
    }

    private static DocConcat BuildSubpatternList(
        bool hasTrailingComma,
        Doc[] separatorComments,
        List<Doc> subpatternDocs)
    {
        List<Doc> docList
            = new(
                subpatternDocs.Count * 3);

        for (
            var index = 0;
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

            docList
                .Add(
                    separatorComments[index]);
        }

        return new DocConcat(
            docList);
    }

    private static DocConcat BuildUnary(
        int startLineIndent,
        UnaryPatternSyntax unary)
        // `not Y` — single space between operator and operand, recurse so a
        // `not { X: 1 }` chops the inner recursive pattern. The operand starts on this
        // pattern's line.
        => new DocConcat(
            [
                new DocText(
                    $"{unary
                        .OperatorToken
                        .Text} "),
                Build(
                    unary.Pattern,
                    startLineIndent),
            ]);

    /// <summary>
    /// True when a property pattern of <paramref name="pattern"/> holds a <c>//</c> comment
    /// between its braces: no flat rendering can keep the comment, so the pattern chops
    /// (<see cref="BuildRecursiveWithProperties"/>) however short it is. A flat text of it
    /// put the next subpattern on a nine-space continuation (audit L5, 2026-12-13).
    /// </summary>
    internal static bool HoldsALineComment(
        PatternSyntax pattern)
        => pattern is RecursivePatternSyntax
        {
            PropertyPatternClause:
            {
                Subpatterns.Count: > 0
            } propertyClause,
        }
            && propertyClause
                .DescendantTrivia()
                .Any(
                    trivia =>
                        trivia
                            .IsKind(
                                SyntaxKind.SingleLineCommentTrivia));
}
