using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for every <see cref="PatternSyntax"/> kind: a property pattern with
/// sub-patterns, a non-empty list pattern and a positional pattern of two or more items
/// chop one item per line; an <c>and</c>/<c>or</c> chain breaks as a binary chain does
/// unless it is a pair; every other form renders inline.
/// </summary>
internal static class PatternVisitor
{
    public static Doc Build(
        PatternSyntax pattern)
        => Build(
            pattern,
            continuationIndent: 1);

    /// <param name="continuationIndent">
    /// The indent of the pattern's <c>and</c>/<c>or</c> lines, in levels from the pattern's
    /// base: 1 where the pattern starts a line of its own, 0 where that line is already a
    /// continuation line whose level the combinators share (spec § 3).
    /// </param>
    public static Doc Build(
        PatternSyntax pattern,
        int continuationIndent)
        => pattern switch
        {
            BinaryPatternSyntax binary => BuildBinary(
                binary,
                continuationIndent),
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
                continuationIndent,
                parenthesized),
            RecursivePatternSyntax recursive => BuildRecursive(
                recursive),
            RelationalPatternSyntax relational => BuildInline(
                relational),
            TypePatternSyntax type => BuildInline(
                type),
            UnaryPatternSyntax unary => BuildUnary(
                continuationIndent,
                unary),
            VarPatternSyntax @var => BuildInline(
                @var),
            _ => BuildInline(
                pattern),
        };

    // Two atom patterns joined by one combinator are a pair and stay whole (spec § 3).
    private static DocConcat BuildBinary(
        BinaryPatternSyntax binary,
        int continuationIndent)
        => Pairs.IsPair(
            binary)
        ? new DocConcat(
            [
                Build(
                    binary.Left),
                new DocText(
                    $" {binary
                        .OperatorToken
                        .Text} "),
                Build(
                    binary.Right),
            ])
        : BuildBrokenBinary(
            binary,
            continuationIndent);

    private static DocConcat BuildBrokenBinary(
        BinaryPatternSyntax binary,
        int continuationIndent)
    {
        // The combinator line sits at the continuation indent, as a `&&`/`||` chain's
        // operator lines do. A left operand of the same combinator is the same chain and
        // shares the level (a run of three never has a pair inside it); one of another
        // combinator is a first operand, whole when a pair, flattened to the level when not;
        // a combinator on the right binds tighter (`a or b and c`), so it is indented again
        // from the continuation line and precedence shows.
        DocConcat continuation
            = new(
                [
                    DocLine.Hard,
                    new DocText(
                        $"{binary
                            .OperatorToken
                            .Text} "),
                    Build(
                        binary.Right),
                ]);

        return new DocConcat(
            [
                binary.Left is BinaryPatternSyntax leftChain
                    && leftChain
                        .IsKind(
                            binary.Kind())
                    ? BuildBrokenBinary(
                        leftChain,
                        continuationIndent)
                    : Build(
                        binary.Left,
                        continuationIndent),
                DocIndentation.Indented(
                    continuationIndent,
                    continuation),
            ]);
    }

    private static Doc BuildList(
        ListPatternSyntax list)
    {
        if (list
            .Patterns
            .Count
            == 0)
        {
            return BuildInline(
                list);
        }

        var designationText
            = list.Designation is null
            ? ""
            : $" {NormalizedText.FlatText(
                list.Designation)}";

        DocConcat brackets
            = new(
                [
                    new DocText(
                        "["),
                    new DocIndent(
                        1,
                        BuildListElements(
                            list)),
                    DocLine.Hard,
                    new DocText(
                        $"]{designationText}"),
                ]);

        // After `is` the list opens `[` on the line below, as a collection expression does
        // after `=` (spec § 3); where the pattern starts its own line (an arm, an element,
        // a `case` label's items) `[` stays on that line.
        return list.Parent is IsPatternExpressionSyntax
            ? new DocConcat(
                [
                    DocLine.Hard,
                    brackets,
                ])
            : brackets;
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
                list
                    .Patterns
                    .Count
                    * 3);

        for (var index = 0;
             index
                 < list
                     .Patterns
                     .Count;
             index++)
        {
            var isLast
                = index
                == list
                    .Patterns
                    .Count
                    - 1;

            docList
                .Add(
                    DocLine.Hard);

            docList
                .Add(
                    Build(
                        list.Patterns[index]));

            if (!isLast || hasTrailingComma)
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
        => slice.Pattern is null
        ? new DocText(
            "..")
        : new DocConcat(
            [
                new DocText(
                    ".."),
                Build(
                    slice.Pattern),
            ]);

    private static DocConcat BuildParenthesized(
        int continuationIndent,
        ParenthesizedPatternSyntax parenthesized)
        => new DocConcat(
            [
                new DocText(
                    "("),
                Build(
                    parenthesized.Pattern,
                    continuationIndent),
                new DocText(
                    ")"),
            ]);

    private static Doc BuildRecursive(
        RecursivePatternSyntax recursive)
    {
        var propertyPatternClauseSyntax
            = recursive.PropertyPatternClause;

        var hasProperties
            = propertyPatternClauseSyntax is
            {
                Subpatterns.Count: > 0,
            };

        // A comment inside the positional list has no place in the chopped form (spec § 3,
        // exception 7), so the list stays the text it was.
        if (recursive.PositionalPatternClause is
            {
                Subpatterns.Count: >= 2,
            } positional
            && CanRebuild.FromParts(
                recursive))
        {
            return hasProperties
                ? BuildRecursiveWithProperties(
                    recursive.Designation,
                    BuildHuggedPositional(
                        positional,
                        recursive,
                        after: DocEmpty.Instance),
                    propertyPatternClauseSyntax!)
                : BuildPositionalThenTail(
                    after: DocEmpty.Instance,
                    positional: positional,
                    recursive: recursive);
        }

        var headerText
            = BuildRecursiveHeaderText(
                recursive);

        // Roslyn's normalizer spaces `Point (1)`; the parts glue as written unless a comment
        // between them needs the text kept.
        if (!hasProperties)
        {
            return CanRebuild.FromParts(
                recursive)
                ? new DocText(
                    RecursiveTailText(
                        headerText,
                        recursive))
                : BuildInline(
                    recursive);
        }

        return BuildRecursiveWithProperties(
            recursive.Designation,
            headerText.Length == 0
                ? DocEmpty.Instance
                : new DocText(
                    headerText),
            propertyPatternClauseSyntax!);
    }

    private static DocConcat BuildRecursiveWithProperties(
        VariableDesignationSyntax? designation,
        Doc header,
        PropertyPatternClauseSyntax propertyClause)
    {
        // The comma after the last subpattern is the tree's: adding a separator here would
        // change the parsed tree and fail the round-trip check.
        var subpatternDocs
            = ArgumentListVisitor.RenderArguments(
                propertyClause.Subpatterns,
                propertyClause.OpenBraceToken,
                BuildSubpattern);

        var separatorComments
            = ArgumentListVisitor.SeparatorComments(
                propertyClause.Subpatterns);

        var hasTrailingComma
            = propertyClause
                .Subpatterns
                .HasTrailingComma();

        var designationText
            = designation is null
            ? ""
            : $" {NormalizedText.FlatText(designation)}";

        DocConcat docConcat
            = new(
                [
                    DocLine.Hard,
                    new DocText(
                        "{"),
                    ArgumentListVisitor.OpenParenTrailing(
                        propertyClause.OpenBraceToken),
                    new DocIndent(
                        1,
                        BuildSubpatternList(
                            hasTrailingComma,
                            separatorComments,
                            subpatternDocs)),
                    DocLine.Hard,
                    ArgumentListVisitor.CloseLeading(
                        propertyClause.CloseBraceToken),
                    new DocText(
                        $"}}{designationText}"),
                ]);

        return new DocConcat(
            [
                header,
                docConcat,
            ]);
    }

    private static DocConcat BuildSubpatternList(
        bool hasTrailingComma,
        Doc[] separatorComments,
        List<Doc> subpatternDocs)
    {
        List<Doc> docList
            = new(
                subpatternDocs.Count * 3);

        for (var index = 0;
             index < subpatternDocs.Count;
             index++)
        {
            var isLast
                = index
                == subpatternDocs.Count - 1;

            docList
                .Add(
                    DocLine.Hard);

            docList
                .Add(
                    subpatternDocs[index]);

            if (!isLast || hasTrailingComma)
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

    private static string BuildRecursiveHeaderText(
        RecursivePatternSyntax recursive)
    {
        var positionalText
            = recursive.PositionalPatternClause is { } positionalPatternClause
            ? NormalizedText.SafeFlatText(
                positionalPatternClause)
            : "";

        return $"{TypeText(recursive)}{positionalText}";
    }

    private static DocText BuildInline(
        SyntaxNode pattern)
        => new DocText(
            NormalizedText.SafeFlatText(
                pattern));

    private static DocConcat BuildUnary(
        int continuationIndent,
        UnaryPatternSyntax unary)
        => new DocConcat(
            [
                new DocText(
                    $"{unary
                        .OperatorToken
                        .Text} "),
                Build(
                    unary.Pattern,
                    continuationIndent),
            ]);

    /// <summary>
    /// <paramref name="pattern"/> when it is a positional pattern of two or more items with no
    /// property pattern, <paramref name="after"/> (an arm's <c>=&gt; result</c>) written in
    /// its frame, so a result that breaks continues one level in from the pattern's last line,
    /// hugged or not (spec § 3); otherwise null.
    /// </summary>
    public static Doc? BuildPositionalThen(
        PatternSyntax pattern,
        Doc after)
        => pattern is RecursivePatternSyntax
        {
            PositionalPatternClause:
            {
                Subpatterns.Count: >= 2,
            } positional,
            PropertyPatternClause: null
                or
                {
                    Subpatterns.Count: 0,
                },
        } recursive
        && CanRebuild.FromParts(
            recursive)
        ? BuildPositionalThenTail(
            after,
            positional,
            recursive)
        : null;

    // The designation and any empty `{ }` follow `)` on the pattern's last line.
    private static DocFirstFit BuildPositionalThenTail(
        Doc after,
        PositionalPatternClauseSyntax positional,
        RecursivePatternSyntax recursive)
    {
        var tail
            = RecursiveTailText(
                "",
                recursive);

        return BuildHuggedPositional(
            positional,
            recursive,
            tail.Length == 0
                ? after
                : new DocConcat(
                    [
                        new DocText(
                            $" {tail}"),
                        after,
                    ]));
    }

    // The pattern's text after <paramref name="header"/> when its property clause is empty
    // or absent: the `{ }` and the designation, space-separated, nothing leading when the
    // header is empty (`{ } x`, not ` { } x`).
    private static string RecursiveTailText(
        string header,
        RecursivePatternSyntax recursive)
    {
        var text
            = header;

        if (recursive.PropertyPatternClause is not null)
        {
            text
                = Append(
                    text,
                    "{ }");
        }

        if (recursive.Designation is { } designation)
        {
            text
                = Append(
                    text,
                    NormalizedText.SafeFlatText(
                        designation));
        }

        return text;
    }

    private static string Append(
        string text,
        string part)
        => text.Length == 0
        ? part
        : $"{text} {part}";

    /// <summary>
    /// A positional pattern of two or more items hugs its parentheses as a tuple does: the
    /// first subpattern beside <c>Type(</c>, each later one lined up with it, <c>)</c>
    /// hugging the last; where that passes 80 columns and the old form fits, <c>Type(</c>
    /// ends the line and the subpatterns go one level in (spec § 3).
    /// </summary>
    private static DocFirstFit BuildHuggedPositional(
        PositionalPatternClauseSyntax positional,
        RecursivePatternSyntax recursive,
        Doc after)
        => new(
            Preferred: new DocConcat(
                [
                    new DocText(
                        $"{TypeText(recursive)}("),
                    new DocAlign(
                        new DocConcat(
                            [
                                PositionalItems(
                                    firstOnOpenLine: true,
                                    positional: positional),
                                after,
                            ])),
                ]),
            Fallback: new DocConcat(
                [
                    new DocText(
                        $"{TypeText(recursive)}("),
                    new DocIndent(
                        1,
                        new DocConcat(
                            [
                                PositionalItems(
                                    firstOnOpenLine: false,
                                    positional: positional),
                                after,
                            ])),
                ]));

    private static string TypeText(
        RecursivePatternSyntax recursive)
        => recursive.Type
            ?.WithoutTrivia()
            .NormalizeSpacing()
            .ToFullString()
            .Trim()
        ?? "";

    private static DocConcat PositionalItems(
        bool firstOnOpenLine,
        PositionalPatternClauseSyntax positional)
    {
        var subpatterns
            = positional.Subpatterns;

        List<Doc> items
            = new(
                subpatterns.Count * 3);

        for (var index = 0;
             index < subpatterns.Count;
             index++)
        {
            if (index > 0
                || !firstOnOpenLine)
            {
                items
                    .Add(
                        DocLine.Hard);
            }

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

        return new DocConcat(
            items);
    }

    private static Doc BuildSubpattern(
        SubpatternSyntax subpattern)
    {
        var labelText
            = SubpatternLabelText(
                subpattern);

        var doc
            = Build(
                subpattern.Pattern);

        var leading
            = CommentVisitor.BuildArgumentLeading(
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
                doc,
            ]);
    }

    private static string SubpatternLabelText(
        SubpatternSyntax subpattern)
    {
        if (subpattern.ExpressionColon is { } expressionColon)
        {
            var expressionText
                = NormalizedText.FlatText(
                    expressionColon.Expression);

            return $"{expressionText}: ";
        }

        if (subpattern.NameColon is { } nameColon)
        {
            return $"{nameColon
                .Name
                .Identifier
                .IdentifierText()}: ";
        }

        return "";
    }

    /// <summary>
    /// True when <paramref name="pattern"/> opens a property pattern's brace block: a
    /// recursive pattern with subpatterns, seen through <c>not</c>, parentheses and the
    /// first operand of an <c>and</c>/<c>or</c> chain. In a <c>case</c> label the block is
    /// indented one level so its braces stand apart from the section's (spec § 3).
    /// </summary>
    internal static bool HasAPropertyBlock(
        PatternSyntax pattern)
        => pattern switch
        {
            RecursivePatternSyntax
            {
                PropertyPatternClause.Subpatterns.Count: > 0,
            } => true,
            UnaryPatternSyntax unary => HasAPropertyBlock(
                unary.Pattern),
            ParenthesizedPatternSyntax parenthesized => HasAPropertyBlock(
                parenthesized.Pattern),
            BinaryPatternSyntax binary => HasAPropertyBlock(
                binary.Left),
            _ => false,
        };

    /// <summary>
    /// True when a property pattern of <paramref name="pattern"/> holds a <c>//</c> comment
    /// between its braces: no flat rendering can keep the comment, so the pattern chops
    /// however short it is.
    /// </summary>
    internal static bool HoldsALineComment(
        PatternSyntax pattern)
        => pattern is RecursivePatternSyntax
        {
            PropertyPatternClause:
            {
                Subpatterns.Count: > 0,
            } propertyClause,
        }
        && propertyClause
            .DescendantTrivia()
            .Any(
                trivia => trivia
                    .IsKind(
                        SyntaxKind.SingleLineCommentTrivia));
}
