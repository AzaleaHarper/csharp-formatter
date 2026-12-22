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
                ExpressionVisitor.Build(
                    @switch.GoverningExpression),
                new DocText(
                    " switch"),
                BuildArmsBlock(
                    @switch),
            ]);

    private static DocConcat BuildArmsBlock(
        SwitchExpressionSyntax @switch)
    {
        if (@switch
            .Arms
            .Count
            == 0)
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
                CommentVisitor.SameLineTrailingComments(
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
                CommentVisitor.SameLineTrailingComments(
                    @switch.OpenBraceToken),
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            BuildArmList(
                                @switch.Arms),
                            BuildCloseBraceComment(
                                @switch),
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
            = arms.HasTrailingComma();

        List<Doc> docList
            = new(
                arms.Count * 4);

        for (var index = 0;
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

            if (!isLast || hasTrailingComma)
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
        // token. A pattern that chops onto a deeper line (`A` / `    or B`) leaves the result
        // on that line, so whatever of it wraps is indented from it, not from the arm's first
        // line; a when clause after such a pattern takes a line of its own one level in from
        // the arm's first line instead, as it does in a case label (spec § 3).
        var patternDoc
            = PatternVisitor.Build(
                arm.Pattern);

        var patternBreaks
            = DocShape.IsMultiLine(
                patternDoc);

        var tail
            = BuildWhenClauseAndResult(
                arm,
                patternBreaks);

        // A positional pattern's last line is where the hugged or chopped items end, which
        // only the render knows, so the result goes in the pattern's own frame.
        if (arm.WhenClause is null
            && PatternVisitor.BuildPositionalThen(
                arm.Pattern,
                tail) is { } patternThenResult)
        {
            return new DocConcat(
                [
                    CommentVisitor.BuildLeading(
                        arm.Pattern),
                    patternThenResult,
                ]);
        }

        var patternEndIndent
            = DocShape.LastLineIndent(
                patternDoc)
            ?? 0;

        var placedTail
            = patternEndIndent > 0
            && !WhenTakesItsOwnLine(
                arm,
                patternBreaks)
            ? new DocIndent(
                patternEndIndent,
                tail)
            : tail;

        return new DocConcat(
            [
                CommentVisitor.BuildLeading(
                    arm.Pattern),
                patternDoc,
                placedTail,
            ]);
    }

    // The when clause follows the pattern (WhenClauseDoc); the result follows `=>` on the
    // same line, or on the line after a when clause of its own (spec § 3).
    private static Doc BuildWhenClauseAndResult(
        SwitchExpressionArmSyntax arm,
        bool patternBreaks)
    {
        if (arm.WhenClause is not { } whenClause)
        {
            return BuildArmResult(
                arm,
                arrowStartsItsLine: false);
        }

        if (!WhenTakesItsOwnLine(
            arm,
            patternBreaks))
        {
            return new DocConcat(
                [
                    WhenClauseDoc.OnThePatternLine(
                        whenClause),
                    BuildArmResult(
                        arm,
                        arrowStartsItsLine: false),
                ]);
        }

        return WhenClauseDoc.OnItsOwnLine(
            whenClause,
            new DocConcat(
                [
                    DocLine.Hard,
                    BuildArmResult(
                        arm,
                        arrowStartsItsLine: true),
                ]));
    }

    // The result lays out as a `return` value does (spec § 3). A comment around the arrow
    // puts the result below the comments: inline after an own-line comment it would join
    // the comment's line.
    private static Doc BuildArmResult(
        SwitchExpressionArmSyntax arm,
        bool arrowStartsItsLine)
    {
        var expression
            = arm.Expression;

        var arrow
            = arrowStartsItsLine
            ? "=>"
            : " =>";

        if (HasCommentAroundArrow(
            arm))
        {
            return BuildArmResultBelowComments(
                arm,
                arrow);
        }

        // A collection result opens `[` on the line below the arrow, which then takes a
        // line of its own as `=` does (spec § 3).
        if (expression is CollectionExpressionSyntax
            {
                Elements.Count: > 0,
            } collection)
        {
            DocConcat arrowAndBlock
                = new(
                    [
                        new DocText(
                            "=>"),
                        CollectionExpressionVisitor.BuildBlock(
                            collection),
                    ]);

            return arrowStartsItsLine
                ? arrowAndBlock
                : new DocIndent(
                    1,
                    new DocConcat(
                        [
                            DocLine.Hard,
                            arrowAndBlock,
                        ]));
        }

        return new DocConcat(
            [
                new DocText(
                    $"{arrow} "),
                ExpressionVisitor.BuildReturnValue(
                    expression),
            ]);
    }

    private static bool HasCommentAroundArrow(
        SwitchExpressionArmSyntax arm)
        => CommentVisitor.HasLeadingCommentOrDirective(
            arm.EqualsGreaterThanToken)
        || CommentVisitor.HasTrailingComment(
            arm.EqualsGreaterThanToken)
        || CommentVisitor.HasLeadingCommentOrDirective(
            arm.Expression);

    private static DocConcat BuildArmResultBelowComments(
        SwitchExpressionArmSyntax arm,
        string arrow)
    {
        var expression
            = arm.Expression;

        return new DocConcat(
            [
                new DocText(
                    arrow),
                CommentVisitor.BuildTrailing(
                    arm.EqualsGreaterThanToken),
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            CommentVisitor.BuildLeadingAsPreceding(
                                arm.EqualsGreaterThanToken),
                            CommentVisitor.BuildLeadingAsPreceding(
                                expression.GetFirstToken()),
                            DocLine.Hard,
                            ExpressionVisitor.Build(
                                expression),
                        ])),
            ]);
    }

    private static bool WhenTakesItsOwnLine(
        SwitchExpressionArmSyntax arm,
        bool patternBreaks)
        => arm.WhenClause is { } whenClause
        && (patternBreaks
            || !WhenClauseDoc.StaysOnThePatternLine(
                whenClause));

    private static Doc BuildArmTrailingComment(
        SeparatedSyntaxList<SwitchExpressionArmSyntax> arms,
        int index)
    {
        // Roslyn parks an arm's same-line comment on the separator comma's trailing trivia
        // when a comma follows, otherwise on the arm's last token.
        if (index < arms.SeparatorCount)
        {
            var doc
                = CommentVisitor.BuildTrailing(
                    arms
                        .GetSeparator(
                            index));

            if (doc is not DocEmpty)
            {
                return doc;
            }
        }

        return CommentVisitor.BuildTrailing(
            arms[index]
                .Expression
                .GetLastToken());
    }

    private static Doc BuildCloseBraceComment(
        SwitchExpressionSyntax @switch)
        // An own-line comment between the last arm and `}` sits in the close brace's leading
        // trivia.
        => CommentVisitor.BuildLeadingAsPreceding(
            @switch.CloseBraceToken);
}
