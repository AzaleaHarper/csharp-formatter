using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a switch expression: one arm per line, each ending in a trailing comma,
/// and a result that does not fit after <c>=&gt;</c> on the next line one level in (spec § 3).
/// </summary>
internal static class SwitchExpressionVisitor
{
    public static Doc Build(
        SwitchExpressionSyntax @switch)
        => new DocConcat(
            [
                ExpressionVisitor
                    .Build(
                        @switch.GoverningExpression),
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
                        @switch.OpenBraceToken),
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
                        @switch.OpenBraceToken),
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            BuildArmList(
                                @switch.Arms),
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
                    arm.Pattern);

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
                        arm.Pattern),
                patternDoc,
                placedTail,
            ]);
    }

    /// <summary>
    /// The when clause (placed by <see cref="WhenClauseLayout"/>) and the result. After a
    /// condition on one line or chopped by its shape, the result places itself as after a
    /// pattern; after one that broke because it did not fit even on its own line, it stays
    /// after <c>=&gt;</c> only when all of it fits there, since a result breaking by its shape
    /// from that line would put its own lines at the condition's indent.
    /// </summary>
    private static Doc BuildWhenClauseAndResult(
        SwitchExpressionArmSyntax arm)
    {
        var resultDoc
            = HasCommentAroundArrow(
                arm)
                ? BuildArmResultWithComments(
                    arm)
                : BuildArmResult(
                    arm.Expression);

        if (arm.WhenClause is not { } whenClause
            || SemanticContext.InFlatInterpolationHole)
        {
            return new DocConcat(
                [
                    BuildWhenClause(
                        arm.WhenClause),
                    resultDoc
                ]);
        }

        return WhenClauseLayout
            .Build(
                resultDoc,
                () =>
                    HasCommentAroundArrow(
                        arm)
                        ? resultDoc
                        : BuildArmResultAfterBrokenWhen(
                            arm.Expression),
                whenClause);
    }

    private static bool HasCommentAroundArrow(
        SwitchExpressionArmSyntax arm)
        => CommentVisitor
            .HasLeadingCommentOrDirective(
                arm.EqualsGreaterThanToken)
            || CommentVisitor
                .HasTrailingComment(
                    arm.EqualsGreaterThanToken)
            || CommentVisitor
                .HasLeadingCommentOrDirective(
                    arm.Expression);

    // The result always wraps here: inline after an own-line comment it would join the
    // comment's line.
    private static DocConcat BuildArmResultWithComments(
        SwitchExpressionArmSyntax arm)
    {
        var expression
            = arm
                .Expression;

        DocConcat comments
            = new(
                [
                    CommentVisitor
                        .BuildLeadingAsPreceding(
                            arm.EqualsGreaterThanToken),
                    CommentVisitor
                        .BuildLeadingAsPreceding(
                            expression.GetFirstToken()),
                ]);

        DocConcat arrow
            = new(
                [
                    new DocText(
                        " =>"),
                    CommentVisitor
                        .BuildTrailing(
                            arm.EqualsGreaterThanToken),
                ]);

        // A wrapping binary result brings its own leading hard line and +1 indent
        // (see BuildArmResult), so it follows the last comment directly.
        if (expression is BinaryExpressionSyntax binary
            && ExpressionWrapping
                .Wraps(
                    binary))
        {
            return new DocConcat(
                [
                    arrow,
                    new DocIndent(
                        1,
                        comments),
                    BinaryExpressionVisitor
                        .Build(
                            binary),
                ]);
        }

        return new DocConcat(
            [
                arrow,
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            comments,
                            DocLine.Hard,
                            ExpressionVisitor
                                .BuildBodyLevel(
                                    expression),
                        ])),
            ]);
    }

    private static Doc BuildWhenClause(
        WhenClauseSyntax? whenClause)
    {
        if (whenClause is null)
        {
            return DocEmpty.Instance;
        }

        if (ExpressionWrapping.Wraps(whenClause.Condition))
        {
            return new DocConcat(
                [
                    new DocText(
                        " when "),
                    ExpressionVisitor
                        .BuildBodyLevelInline(
                            whenClause.Condition),
                ]);
        }

        var conditionText
            = NormalizedText
                .SafeFlatText(
                    whenClause.Condition);

        return new DocConcat(
            [
                new DocText(
                    $" when {conditionText}"),
                CommentVisitor
                    .OwnedTrailingCommentOfText(
                        whenClause.Condition),
            ]);
    }

    /// <summary>
    /// After a when clause that broke, the result stays after <c>=&gt;</c> on the clause's
    /// last line only when all of it fits there.
    /// </summary>
    private static Doc BuildArmResultAfterBrokenWhen(
        ExpressionSyntax expression)
    {
        if (ExpressionWrapping.Wraps(expression))
        {
            return BuildArmResult(
                expression);
        }

        var resultDoc
            = ExpressionVisitor
                .Build(
                    expression);

        return new DocGroup(
            new DocIfBreak(
                WhenBroken: new DocConcat(
                    [
                        new DocText(
                            " =>"),
                        new DocIndent(
                            1,
                            new DocConcat(
                                [
                                    DocLine.Hard,
                                    resultDoc
                                ]))
                    ]),
                WhenFlat: new DocConcat(
                    [
                        new DocText(
                            " => "),
                        resultDoc
                    ])));
    }

    private static Doc BuildArmResult(
        ExpressionSyntax expression)
    {
        // A wrapping binary result brings its own leading hard line and +1 indent
        // (BinaryExpressionVisitor.Build), so it glues onto ` =>`; adding the usual hard line
        // and indent as well would leave a blank line after `=>` and indent the chain twice.
        if (expression is BinaryExpressionSyntax binary
            && ExpressionWrapping
                .Wraps(
                    binary))
        {
            return new DocConcat(
                [
                    new DocText(
                        " =>"),
                    BinaryExpressionVisitor
                        .Build(
                            binary),
                ]);
        }

        if (!ExpressionWrapping
            .Wraps(
                expression))
        {
            return BuildFittingArmResult(
                expression);
        }

        return new DocConcat(
            [
                new DocText(
                    " =>"),
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            DocLine.Hard,
                            ExpressionVisitor
                                .BuildBodyLevel(
                                    expression),
                        ])),
            ]);
    }

    /// <summary>
    /// A result that does not wrap by its shape stays on the arm's line while the line fits,
    /// and otherwise goes on the next line one level in (spec § 3); a result that renders on
    /// more than one line is judged by its first line (<see cref="DocFirstLineChoice"/>).
    /// </summary>
    private static Doc BuildFittingArmResult(
        ExpressionSyntax expression)
    {
        var resultDoc
            = ExpressionVisitor
                .Build(
                    expression);

        DocConcat sameLine
            = new(
                [
                    new DocText(
                        " => "),
                    resultDoc,
                ]);

        if (SemanticContext.InFlatInterpolationHole)
        {
            return sameLine;
        }

        // The same-line option is a group of its own, so a one-line result stays flat when
        // the arm's line fits and a result that breaks renders as it would on the arm's line.
        return new DocFirstLineChoice(
            Otherwise: new DocConcat(
                [
                    new DocText(
                        " =>"),
                    new DocIndent(
                        1,
                        new DocConcat(
                            [
                                DocLine.Hard,
                                resultDoc,
                            ])),
                ]),
            WhenFirstLineFits: new DocGroup(
                sameLine));
    }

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
                @switch.CloseBraceToken);
}
