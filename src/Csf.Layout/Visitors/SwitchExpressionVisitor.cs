using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for the C# 8+ <see cref="SwitchExpressionSyntax"/>:
/// <c>state switch { … }</c>. Spec § 4.3 — every arm on its own line; the
/// result expression ALWAYS wraps to a new line at +1 indent after <c>=&gt;</c>;
/// trailing comma after every arm including the last.
/// </summary>
/// <remarks>
/// Plan 2 / Task 18. The switch-EXPRESSION is distinct from the
/// switch-STATEMENT (<see cref="SwitchStatementSyntax"/>); the two share the
/// keyword but have different layout rules and live in different visitors.
/// <para>
/// Each arm renders as <c>pattern[ when filter] =&gt;\n    result,</c> — pattern
/// via <see cref="PatternVisitor"/>, result via <see cref="ExpressionVisitor"/>
/// at +1 indent from the arm. The whole arm-block is a brace-delimited list
/// at +1 indent under the surrounding context, mirroring the object-initializer
/// shape but with switch-arm-specific arm rendering.
/// </para>
/// </remarks>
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
        // `\n{\n}` — Allman empty body. Rare but legal (e.g. exhaustive switch
        // over an empty enum).
        // A comment after the `{` stays on its line (`{ /* why */`), here and below.
        => new DocConcat(
            [
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "{"),
                CommentVisitor
                    .SameLineTrailingComments(
                        @switch.OpenBraceToken),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "}"),
            ]);

    private static DocConcat BuildPopulatedArmsBlock(
        SwitchExpressionSyntax @switch)
        => new DocConcat(
            [
                new DocLine(
                    LineMode.Hard),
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
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "}"),
            ]);

    private static DocConcat BuildArmList(
        SeparatedSyntaxList<SwitchExpressionArmSyntax> arms)
    {
        // Spec § 4.3 calls for a trailing comma after EVERY arm including the
        // last — but adding one when the author omitted it is a SYNTAX REWRITE
        // (the parsed tree gains a separator) and would fail the round-trip
        // safety check. Same precedent as InitializerVisitor (and § 4.6 line 231):
        // Plan 2 preserves the author's trailing-comma choice; Plan 3's "Add
        // trailing comma" rewriter normalizes the input shape so this code
        // becomes correct without modification once that lands.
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
                    new DocLine(
                        LineMode.Hard));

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
        // Plan 4 Task 24h: `=>` wraps iff the arm's result expression wraps under the
        // unified rule. A non-chaining result renders inline (`0 => 100`); a wrapping
        // result keeps `=>` at line end with the result on the next line at +1 indent.
        // The trailing comma after every arm is added by BuildArmList, not here.
        //
        // An own-line comment above an arm (`// note\n    Foo => …`) is parked in the
        // leading trivia of the arm's first token — the pattern's first token. Emit it
        // before the pattern so the comment survives the round-trip; BuildLeading
        // appends its own trailing hard line, so the pattern lands on the next line.
        //
        // A pattern that chops onto a deeper line (`A` / `    or B`) leaves the when
        // clause and the result on that line, so whatever of them wraps is indented
        // from it, not from the arm's first line.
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
    /// The when clause and the result. The clause stays on the pattern's line while that line
    /// fits through the result's first line, else starts the next line one level in while
    /// that line fits so, else stays on the pattern's line with the result below while that
    /// line fits up to <c> =&gt;</c>, else starts the next line with the result below, else
    /// stays on the pattern's line with its condition broken there, since moving it would gain
    /// nothing (<see cref="WhenClauseLayout"/>, her ruling 2026-12-13); a compound condition
    /// stays on the pattern's line while its first operand fits there. After a condition on
    /// one line or chopped by its shape, the result places itself as after a pattern. After a
    /// condition that broke because it did not fit even on a line of its own, the result stays
    /// after <c>=&gt;</c> on the condition's last line only when all of it fits there, as
    /// <c>shipment.Depot) =&gt; 7,</c> does, and otherwise goes on the next line
    /// one level in: a result that breaks by its shape (a call whose arguments chop) starting
    /// on that line put its own lines at the condition's indent.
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

        // After a condition on one line or chopped by its shape, the result places itself as it
        // does after a pattern.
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

    // A comment between the pattern (or when clause) and the result: before `=>`, after
    // it on its line, or on its own lines above the result. Dropped, it failed the
    // round-trip check and the whole file went unformatted.
    private static bool HasCommentAroundArrow(
        SwitchExpressionArmSyntax arm)
        => CommentVisitor
            .BuildLeading(
                arm.EqualsGreaterThanToken) is not DocEmpty
            || CommentVisitor
                .BuildTrailing(
                    arm.EqualsGreaterThanToken) is not DocEmpty
            || CommentVisitor
                .BuildLeading(
                    arm.Expression) is not DocEmpty;

    // `=>` ends the line (a same-line comment stays on it); every own-line comment takes a
    // line of its own at +1 indent, then the result, which always wraps here: an inline
    // result after the comments would join the last one.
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
                            new DocLine(
                                LineMode.Hard),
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

        // ` when <condition>` — single space before `when`. A wrapping
        // condition (a compound &&/|| chain, a complex-argument call) chops
        // through the expression visitors — flat-island parity, ruled
        // 2026-08-28: the when filter was the ONE position a compound
        // logical never chopped (147-col arms on UserController). A simple
        // condition keeps the flat NormalizeWhitespace render while the line fits.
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
                .SafeNormalizedText(
                    whenClause.Condition)
                .Trim();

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
    /// A result after a when clause that broke: after <c>=&gt;</c> on the clause's last line
    /// when all of it fits there, and otherwise on the next line one level in. A result that
    /// wraps by its shape goes there as it always does (<see cref="BuildArmResult"/>).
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
                                    new DocLine(
                                        LineMode.Hard),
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
        // A wrapping binary result (`a && b && c`) brings its own +1 indent AND leading
        // hard line (BinaryExpressionVisitor.Build), so it glues directly onto ` =>`, as a
        // lambda's binary body does (#297): `x =>` ⏎ `    a` ⏎ `    && b`. Adding the usual
        // hard line and indent as well rendered a blank line after `=>` and indented the
        // chain twice (found 2026-12-12: 14 arms in one real-world repo).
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
                            new DocLine(
                                LineMode.Hard),
                            ExpressionVisitor
                                .BuildBodyLevel(
                                    expression),
                        ])),
            ]);
    }

    /// <summary>
    /// A result that does not wrap by its shape stays on the arm's line when the line
    /// fits in the width, and otherwise goes on the next line one level in, the place
    /// a wrapping result takes (spec 4.2, 4.3: <c>pattern =></c> then the result). A
    /// result that renders on more than one line (a call whose arguments chop, an
    /// initializer) is judged by its first line, <c>pattern => Head(</c>
    /// (<see cref="DocFirstLineChoice"/>). Until 2026-12-12 such a result kept the arm's
    /// line however long that line ran.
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
        // the arm's line fits, as before; a result that breaks renders as it did on the
        // arm's line.
        return new DocFirstLineChoice(
            Otherwise: new DocConcat(
                [
                    new DocText(
                        " =>"),
                    new DocIndent(
                        1,
                        new DocConcat(
                            [
                                new DocLine(
                                    LineMode.Hard),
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
        // A same-line trailing comment on an arm (`0 => 100, // note`) is parked by
        // Roslyn on the SEPARATOR comma's trailing trivia when a comma follows the
        // arm, otherwise on the arm's own last token (the result expression's last
        // token). Check the separator first, then fall back to the arm — the same
        // per-element shape InitializerVisitor.TrailingComment uses. Emitted after
        // the `,` so the comment lands on the arm's line.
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
        // An own-line comment between the last arm and the closing `}`
        // (`SlSi => "sl-SI",\n// no default\n}`) is parked in the close brace's
        // leading trivia. Same-line trailing comments on any arm — including the
        // last — are routed per-arm by BuildArmTrailingComment, so this handles
        // only the close-brace own-line comment, at the arms' +1 indent above the
        // close brace's own line.
        => CommentVisitor
            .BuildLeadingAsPreceding(
                @switch.CloseBraceToken);
}
