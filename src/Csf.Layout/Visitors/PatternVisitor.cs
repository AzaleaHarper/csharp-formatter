using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for every <see cref="PatternSyntax"/> kind: a property pattern with
/// sub-patterns and a non-empty list pattern chop one item per line; every other form
/// renders inline.
/// </summary>
internal static class PatternVisitor
{
    public static Doc Build(
        PatternSyntax pattern)
        => Build(
            pattern,
            startLineIndent: 0);

    /// <param name="startLineIndent">
    /// The indent, in levels relative to the pattern's base, of the line the pattern starts
    /// on: 0 at its base; -1 inside an <c>if</c>/<c>while</c> condition, whose parentheses
    /// indent everything after the keyword's line; 1 when what is tested ends on a chopped
    /// line. An <c>and</c>/<c>or</c> continuation goes one level deeper than that line.
    /// </param>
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
        // The combinator line sits one level deeper than the line the pattern starts on, as
        // a `&&`/`||` chain does; at the line's own indent it reads like a peer statement. A
        // left operand that is itself a combinator is the same chain and shares the level; a
        // combinator on the right binds tighter (`a or b and c`), so it is indented again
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
                        binary
                            .Right),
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
                        binary
                            .Left,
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
        if (list.Patterns.Count == 0)
        {
            return BuildInline(
                list);
        }

        var designationText
            = list
                .Designation is null
                ? ""
                : $" {NormalizedText
                    .FlatText(
                        list
                            .Designation)}";

        return new DocConcat(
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
                    DocLine.Hard);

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
        ParenthesizedPatternSyntax parenthesized,
        int startLineIndent)
        => new DocConcat(
            [
                new DocText(
                    "("),
                Build(
                    parenthesized
                        .Pattern,
                    startLineIndent),
                new DocText(
                    ")"),
            ]);

    private static Doc BuildRecursive(
        RecursivePatternSyntax recursive)
    {
        var headerText
            = BuildRecursiveHeaderText(
                recursive);

        var propertyPatternClauseSyntax
            = recursive
                .PropertyPatternClause;

        if (propertyPatternClauseSyntax is null
            || propertyPatternClauseSyntax.Subpatterns.Count == 0)
        {
            var inline
                = BuildInline(
                    recursive);

            return propertyPatternClauseSyntax is null
                && recursive
                    .PositionalPatternClause is
                {
                    Subpatterns.Count: >= 2
                } positional
                && CanRebuild
                    .FromParts(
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
            recursive
                .Designation,
            headerText,
            propertyPatternClauseSyntax);
    }

    private static string BuildRecursiveHeaderText(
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

        var positionalText
            = recursive
                .PositionalPatternClause is { } positionalPatternClause
                ? NormalizedText
                    .SafeFlatText(
                        positionalPatternClause)
                : "";

        return $"{typeText}{positionalText}";
    }

    private static DocText BuildInline(
        SyntaxNode pattern)
        => new DocText(
            NormalizedText
                .SafeFlatText(
                    pattern));

    /// <summary>
    /// A positional pattern too long for its line chops as a tuple does: one subpattern per
    /// line one level in, <c>)</c> and any designation on the last.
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
                    DocLine.Hard);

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
                        $" {NormalizedText.SafeFlatText(designation)}"));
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
        // The trailing comma follows the author: TrailingCommaRewriter does not add one to a
        // property pattern, and adding a separator here would change the parsed tree and fail
        // the round-trip check.
        var subpatternDocs
            = ArgumentListVisitor
                .RenderArguments(
                    propertyClause
                        .Subpatterns,
                    propertyClause
                        .OpenBraceToken,
                    BuildSubpattern);

        var separatorComments
            = ArgumentListVisitor
                .SeparatorComments(
                    propertyClause
                        .Subpatterns);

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
                    ArgumentListVisitor
                        .OpenParenTrailing(
                            propertyClause
                                .OpenBraceToken),
                    new DocIndent(
                        1,
                        BuildSubpatternList(
                            hasTrailingComma,
                            separatorComments,
                            subpatternDocs)),
                    DocLine.Hard,
                    ArgumentListVisitor
                        .CloseLeading(
                            propertyClause
                                .CloseBraceToken),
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
        var labelText
            = SubpatternLabelText(
                subpattern);

        var doc
            = Build(
                subpattern
                    .Pattern);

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
        if (subpattern
                .ExpressionColon is { } expressionColon)
        {
            var expressionText
                = NormalizedText
                    .FlatText(
                        expressionColon
                            .Expression);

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
                    DocLine.Hard);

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
        => new DocConcat(
            [
                new DocText(
                    $"{unary
                        .OperatorToken
                        .Text} "),
                Build(
                    unary
                        .Pattern,
                    startLineIndent),
            ]);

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
                Subpatterns.Count: > 0
            } propertyClause,
        }
            && propertyClause
                .DescendantTrivia()
                .Any(
                    trivia => trivia
                        .IsKind(
                            SyntaxKind.SingleLineCommentTrivia));
}
