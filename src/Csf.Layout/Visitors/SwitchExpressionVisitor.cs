using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a switch expression: one arm per line, each ending in a trailing comma;
/// the result follows <c>=&gt;</c> on the arm's line and lays out as a <c>return</c> value
/// does (spec § 3).
/// </summary>
internal static class SwitchExpressionVisitor
{
    public static Doc Build(
        SwitchExpressionSyntax @switch)
        => new DocConcat(
            [
                ExpressionVisitor
                    .Build(
                        @switch
                            .GoverningExpression),
                new DocText(
                    " switch"),
                BuildArmsBlock(
                    @switch),
            ]);

    private static DocConcat BuildArmsBlock(
        SwitchExpressionSyntax @switch)
    {
        if (@switch.Arms.Count == 0)
        {
            return BuildEmptyArmsBlock(
                @switch);
        }

        return BuildPopulatedArmsBlock(
            @switch);
    }

    private static DocConcat BuildEmptyArmsBlock(
        SwitchExpressionSyntax @switch)
        => new DocConcat(
            [
                DocLine.Hard,
                new DocText(
                    "{"),
                CommentVisitor
                    .SameLineTrailingComments(
                        @switch
                            .OpenBraceToken),
                DocLine.Hard,
                new DocText(
                    "}"),
            ]);

    private static DocConcat BuildPopulatedArmsBlock(
        SwitchExpressionSyntax @switch)
        => new DocConcat(
            [
                DocLine.Hard,
                new DocText(
                    "{"),
                CommentVisitor
                    .SameLineTrailingComments(
                        @switch
                            .OpenBraceToken),
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            BuildArmList(
                                @switch
                                    .Arms),
                            BuildCloseBraceComment(
                                @switch)
                        ])),
                DocLine.Hard,
                new DocText(
                    "}"),
            ]);

    private static DocConcat BuildArmList(
        SeparatedSyntaxList<SwitchExpressionArmSyntax> arms)
    {
        // Only the comma the tree holds is emitted: TrailingCommaRewriter adds the trailing
        // comma (spec § 3) before layout, and adding a separator here would change the parsed
        // tree and fail the round-trip check.
        var hasTrailingComma
            = arms
                .HasTrailingComma();

        List<Doc> docList
            = new(
                arms.Count * 4);

        for (
            var index = 0;
            index < arms.Count;
            index++)
        {
            var isLast
                = index
                    == arms.Count - 1;

            docList
                .Add(
                    DocLine.Hard);

            docList
                .Add(
                    BuildArm(
                        arms[index]));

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
                    BuildArmTrailingComment(
                        arms,
                        index));
        }

        return new DocConcat(
            docList);
    }

    private static DocConcat BuildArm(
        SwitchExpressionArmSyntax arm)
    {
        // An own-line comment above an arm sits in the leading trivia of the pattern's first
        // token. A pattern that chops onto a deeper line (`A` / `    or B`) leaves the when
        // clause and the result on that line, so whatever of them wraps is indented from it,
        // not from the arm's first line.
        var patternDoc
            = PatternVisitor
                .Build(
                    arm
                        .Pattern);

        var tail
            = BuildWhenClauseAndResult(
                arm);

        var patternEndIndent
            = DocShape
                .LastLineIndent(
                    patternDoc)
                ?? 0;

        var placedTail
            = patternEndIndent > 0
                ? new DocIndent(
                    patternEndIndent,
                    tail)
                : tail;

        // A pattern that chops only when too long (a positional pattern: `(` / `    A,` /
        // `    B) =>`) ends one level in when it does, so the tail is indented one more
        // level just then: a result that wraps goes below the pattern's last line, not
        // level with its subpatterns.
        if (patternDoc is DocGroup
            {
                Id: { } patternGroup
            })
        {
            placedTail
                = new DocIfBreak(
                    GroupId: patternGroup,
                    WhenBroken: new DocIndent(
                        1,
                        placedTail),
                    WhenFlat: placedTail);
        }

        return new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        arm
                            .Pattern),
                patternDoc,
                placedTail,
            ]);
    }

    // The when clause follows the pattern (WhenClauseDoc); the result follows `=>` on the
    // same line, or on the line after a when clause of its own (spec § 3).
    private static Doc BuildWhenClauseAndResult(
        SwitchExpressionArmSyntax arm)
    {
        if (arm
                .WhenClause is not { } whenClause)
        {
            return BuildArmResult(
                arm,
                " =>");
        }

        if (WhenClauseDoc
            .StaysOnThePatternLine(
                whenClause))
        {
            return new DocConcat(
                [
                    WhenClauseDoc
                        .OnThePatternLine(
                            whenClause),
                    BuildArmResult(
                        arm,
                        " =>"),
                ]);
        }

        return WhenClauseDoc
            .OnItsOwnLine(
                whenClause,
                new DocConcat(
                    [
                        DocLine.Hard,
                        BuildArmResult(
                            arm,
                            "=>"),
                    ]));
    }

    // The result lays out as a `return` value does (spec § 3). A comment around the arrow
    // puts the result below the comments: inline after an own-line comment it would join
    // the comment's line.
    private static DocConcat BuildArmResult(
        SwitchExpressionArmSyntax arm,
        string arrow)
    {
        var expression
            = arm
                .Expression;

        var resultDoc
            = ExpressionVisitor
                .Build(
                    expression);

        if (!HasCommentAroundArrow(
            arm))
        {
            return new DocConcat(
                [
                    new DocText(
                        $"{arrow} "),
                    resultDoc,
                ]);
        }

        return new DocConcat(
            [
                new DocText(
                    arrow),
                CommentVisitor
                    .BuildTrailing(
                        arm
                            .EqualsGreaterThanToken),
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            CommentVisitor
                                .BuildLeadingAsPreceding(
                                    arm
                                        .EqualsGreaterThanToken),
                            CommentVisitor
                                .BuildLeadingAsPreceding(
                                    expression
                                        .GetFirstToken()),
                            DocLine.Hard,
                            resultDoc,
                        ])),
            ]);
    }

    private static bool HasCommentAroundArrow(
        SwitchExpressionArmSyntax arm)
        => CommentVisitor
            .HasLeadingCommentOrDirective(
                arm
                    .EqualsGreaterThanToken)
            || CommentVisitor
                .HasTrailingComment(
                    arm
                        .EqualsGreaterThanToken)
            || CommentVisitor
                .HasLeadingCommentOrDirective(
                    arm
                        .Expression);

    private static Doc BuildArmTrailingComment(
        SeparatedSyntaxList<SwitchExpressionArmSyntax> arms,
        int index)
    {
        // Roslyn parks an arm's same-line comment on the separator comma's trailing trivia
        // when a comma follows, otherwise on the arm's last token.
        if (index < arms.SeparatorCount)
        {
            var doc
                = CommentVisitor
                    .BuildTrailing(
                        arms
                            .GetSeparator(
                                index));

            if (doc is not DocEmpty)
            {
                return doc;
            }
        }

        return CommentVisitor
            .BuildTrailing(
                arms[index]
                    .Expression
                    .GetLastToken());
    }

    private static Doc BuildCloseBraceComment(
        SwitchExpressionSyntax @switch)
        // An own-line comment between the last arm and `}` sits in the close brace's leading
        // trivia.
        => CommentVisitor
            .BuildLeadingAsPreceding(
                @switch
                    .CloseBraceToken);
}
