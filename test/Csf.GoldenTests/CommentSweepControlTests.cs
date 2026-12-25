using Xunit;

namespace Csf.GoldenTests;

/// <summary>
/// The sweep's own controls: <see cref="CommentSweepTests"/> passes on csf as it stands, so
/// these show that it can fail. Each hands the sweep's parts a formatter or a list that is
/// wrong in one way and requires the sweep to say so.
/// </summary>
public sealed class CommentSweepControlTests
{
    private const string Source
        = """
            class Shelf
            {
                int Count(string name)
                {
                    return name.Length;
                }
            }

            """;

    [Fact]
    public void ACommentThatWouldBeStringTextIsNoPlacement()
    {
        // Inside the string's text the comment would be text; inside the hole it is one.
        var placements
            = CommentSweep.PlacementsIn(
                (_,
                 _,
                 _) => true,
                """
                    class Shelf
                    {
                        string Label(int count) => $"shelf {count} of";
                    }

                    """);

        Assert.All(
            placements,
            placement => Assert.Contains(
                """$"shelf {""",
                placement.Text,
                StringComparison.Ordinal));

        Assert.All(
            placements,
            placement => Assert.Contains(
                "} of\"",
                placement.Text,
                StringComparison.Ordinal));

        Assert.Contains(
            placements,
            placement => placement
                .Text
                .Contains(
                    "{count /* c */ }",
                    StringComparison.Ordinal));
    }

    [Fact]
    public void AFormatterThatChangesItsOwnOutputIsCaught()
    {
        var verdict
            = CommentSweep.Judge(
                text => new SweepAttempt(
                    null,
                    $"{text}\n"),
                AnyPlacement());

        Assert.Equal(
            SweepOutcome.SecondPassChanged,
            verdict.Outcome);
    }

    [Fact]
    public void AFormatterThatCopiesTheCommentIsCaught()
    {
        var verdict
            = CommentSweep.Judge(
                text => new SweepAttempt(
                    null,
                    text.Replace(
                        CommentSweep.BlockText,
                        $"{CommentSweep.BlockText} {CommentSweep.BlockText}",
                        StringComparison.Ordinal)),
                AnyPlacement());

        Assert.Equal(
            SweepOutcome.CommentCountChanged,
            verdict.Outcome);
    }

    [Fact]
    public void AFormatterThatDropsTheCommentIsCaught()
    {
        var verdict
            = CommentSweep.Judge(
                text => new SweepAttempt(
                    null,
                    text.Replace(
                        CommentSweep.BlockText,
                        "",
                        StringComparison.Ordinal)),
                AnyPlacement());

        Assert.Equal(
            SweepOutcome.CommentCountChanged,
            verdict.Outcome);

        Assert.Contains(
            "0 times, expected 1",
            verdict.Detail,
            StringComparison.Ordinal);
    }

    [Fact]
    public void AFormatterThatKeepsTheTextFormats()
    {
        var verdict
            = CommentSweep.Judge(
                text => new SweepAttempt(
                    null,
                    text),
                AnyPlacement());

        Assert.Equal(
            SweepOutcome.Formatted,
            verdict.Outcome);
    }

    [Fact]
    public void AFormatterThatRefusesItsOwnOutputIsCaught()
    {
        var calls
            = 0;

        var verdict
            = CommentSweep.Judge(
                text => ++calls == 1
                    ? new SweepAttempt(
                        null,
                        text)
                    : new SweepAttempt(
                        "round-trip check failed",
                        text),
                AnyPlacement());

        Assert.Equal(
            SweepOutcome.SecondPassRefused,
            verdict.Outcome);
    }

    [Fact]
    public void AFormatterWhoseOutputDoesNotParseIsCaught()
    {
        var verdict
            = CommentSweep.Judge(
                text => new SweepAttempt(
                    null,
                    $"{text} }}"),
                AnyPlacement());

        Assert.Equal(
            SweepOutcome.OutputDoesNotParse,
            verdict.Outcome);
    }

    [Theory]
    [InlineData("010-attributes-single block 2 2\n")]
    [InlineData("010-attributes-single block 2-4 3\n")]
    [InlineData("010-attributes-single both 2\n")]
    [InlineData("010-attributes-single block 4-2\n")]
    [InlineData("010-attributes-single block 2x\n")]
    [InlineData("010-attributes-single block\n")]
    public void AListThatCannotBeReadIsNotRead(
        string text)
        => Assert.Throws<FormatException>(
            () => CommentSweepKnownRefusals.Parse(text));

    [Fact]
    public void AListedPlacementThatFormatsIsAProblem()
    {
        var problems
            = CommentSweep.Problems(
                full: false,
                known: ListOf(
                    Result(SweepOutcome.Formatted)),
                results: [
                    Result(SweepOutcome.Formatted),
                ]);

        Assert.Single(problems);

        Assert.Contains(
            "is on the list and formats now",
            problems[0],
            StringComparison.Ordinal);
    }

    [Fact]
    public void AListedRefusalIsNoProblem()
        => Assert.Empty(
            CommentSweep.Problems(
                full: true,
                known: ListOf(
                    Result(SweepOutcome.Refused)),
                results: [
                    Result(SweepOutcome.Refused),
                ]));

    // The outcome by name: the enum is internal, and a public test cannot take it.
    [Theory]
    [InlineData(nameof(SweepOutcome.CommentCountChanged))]
    [InlineData(nameof(SweepOutcome.OutputDoesNotParse))]
    [InlineData(nameof(SweepOutcome.SecondPassChanged))]
    [InlineData(nameof(SweepOutcome.SecondPassRefused))]
    public void ALostCommentOrUnstableOutputIsAProblemTheListCannotExcuse(
        string outcomeName)
    {
        var result
            = Result(
                Enum.Parse<SweepOutcome>(outcomeName));

        Assert.Single(
            CommentSweep.Problems(
                full: false,
                known: ListOf(result),
                results: [
                    result,
                ]));
    }

    private static CommentSweepKnownRefusals ListOf(
        SweepResult result)
        => CommentSweepKnownRefusals.Of(
            [
                (result.Case,
                 result
                     .Placement
                     .Comment,
                 result
                     .Placement
                     .Gap),
            ]);

    [Fact]
    public void ARefusalIsARefusalWithItsReason()
    {
        var verdict
            = CommentSweep.Judge(
                text => new SweepAttempt(
                    "trivia count changed: 1 → 0",
                    text),
                AnyPlacement());

        Assert.Equal(
            new SweepVerdict(
                "trivia count changed: 1 → 0",
                SweepOutcome.Refused),
            verdict);
    }

    [Fact]
    public void ASourceThatDoesNotParseHasNoPlacement()
        => Assert.Empty(
            CommentSweep.PlacementsIn(
                (_,
                 _,
                 _) => true,
                "class Shelf {"));

    [Fact]
    public void AnEntryForNoPlacementIsAProblemOfTheFullSweepOnly()
    {
        var known
            = CommentSweepKnownRefusals.Of(
                [
                    ("no-such-case",
                     SweepComment.Line,
                     3),
                ]);

        Assert.Empty(
            CommentSweep.Problems(
                full: false,
                known: known,
                results: []));

        var problems
            = CommentSweep.Problems(
                full: true,
                known: known,
                results: []);

        Assert.Equal(
            [
                "no-such-case line gap 3 is on the list and is no placement of that case",
            ],
            problems);
    }

    [Fact]
    public void AnUnlistedRefusalIsAProblem()
    {
        var problems
            = CommentSweep.Problems(
                full: false,
                known: CommentSweepKnownRefusals.Of([]),
                results: [
                    Result(SweepOutcome.Refused),
                ]);

        Assert.Single(problems);

        Assert.Contains(
            "is refused and not on the list",
            problems[0],
            StringComparison.Ordinal);
    }

    private static SweepResult Result(
        SweepOutcome outcome)
        => new(
            "010-attributes-single",
            AnyPlacement(),
            new SweepVerdict(
                "why",
                outcome));

    private static SweepPlacement AnyPlacement()
        => CommentSweep.PlacementsIn(
            (comment,
             _,
             _) => comment == SweepComment.Block,
            Source)[3];

    [Fact]
    public void EveryGapTakesBothComments()
    {
        var placements
            = CommentSweep.PlacementsIn(
                (_,
                 _,
                 _) => true,
                "class Shelf\n{\n    int count;\n}\n");

        // Seven tokens before the end of the file: a gap after each, each with both comments.
        Assert.Equal(
            14,
            placements.Count);

        Assert.Equal(
            [
                "class /* c */ Shelf\n{\n    int count;\n}\n",
                "class // c\n    Shelf\n{\n    int count;\n}\n",
                "class Shelf /* c */\n{\n    int count;\n}\n",
                "class Shelf // c\n{\n    int count;\n}\n",
            ],
            placements
                .Take(4)
                .Select(placement => placement.Text));

        Assert.Equal(
            [
                false,
                false,
                true,
                true,
            ],
            placements
                .Take(4)
                .Select(placement => placement.EndsItsLine));

        Assert.Equal(
            "class Shelf\n{\n    int count;\n} // c\n",
            placements[^1].Text);
    }

    [Fact]
    public void TheListReadsBackWhatItWrites()
    {
        var known
            = CommentSweepKnownRefusals.Of(
                [
                    ("020-method-empty",
                     SweepComment.Line,
                     9),
                    ("010-attributes-single",
                     SweepComment.Line,
                     4),
                    ("010-attributes-single",
                     SweepComment.Block,
                     7),
                    ("010-attributes-single",
                     SweepComment.Block,
                     2),
                    ("010-attributes-single",
                     SweepComment.Block,
                     3),
                    ("010-attributes-single",
                     SweepComment.Block,
                     4),
                ]);

        var text
            = known.Format();

        Assert.EndsWith(
            """
                010-attributes-single block 2-4 7
                010-attributes-single line 4
                020-method-empty line 9

                """
                .ReplaceLineEndings("\n"),
            text,
            StringComparison.Ordinal);

        Assert.Equal(
            known.Entries,
            CommentSweepKnownRefusals.Parse(text)
                .Entries);
    }

    [Fact]
    public void TheSampleIsTheSameEverywhere()
    {
        // Pinned: a change of the hash would change, unseen, which placements a plain run
        // judges.
        Assert.True(
            CommentSweep.IsInSample(
                "000-empty-class",
                SweepComment.Line,
                endsItsLine: true,
                gap: 4));

        Assert.False(
            CommentSweep.IsInSample(
                "000-empty-class",
                SweepComment.Line,
                endsItsLine: true,
                gap: 5));

        var sampled
            = Enumerable.Range(
                0,
                10_000)
                .Count(
                    gap => CommentSweep.IsInSample(
                        "010-attributes-single",
                        SweepComment.Block,
                        endsItsLine: true,
                        gap: gap));

        Assert.InRange(
            sampled,
            450,
            550);
    }
}
