using Xunit;

namespace Csf.GoldenTests;

/// <summary>
/// The sweep's own controls: <see cref="CommentSweepTests"/> passes on csf as it stands, so
/// these show that it can fail. Each hands the sweep's parts a formatter or a result that is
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

    // The outcome by name: the enum is internal, and a public test cannot take it.
    [Theory]
    [InlineData(nameof(SweepOutcome.CommentCountChanged))]
    [InlineData(nameof(SweepOutcome.OutputDoesNotParse))]
    [InlineData(nameof(SweepOutcome.Refused))]
    [InlineData(nameof(SweepOutcome.SecondPassChanged))]
    [InlineData(nameof(SweepOutcome.SecondPassRefused))]
    public void APlacementThatIsNotFormattedIsAProblem(
        string outcomeName)
    {
        var problems
            = CommentSweep.Problems(
                [
                    Result(
                        Enum.Parse<SweepOutcome>(outcomeName)),
                    Result(SweepOutcome.Formatted),
                ]);

        Assert.EndsWith(
            $" {outcomeName}: why",
            Assert.Single(problems),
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

    private static SweepPlacement AnyPlacement()
        => CommentSweep.PlacementsIn(
            (comment,
             _,
             _) => comment == SweepComment.Block,
            Source)[3];

    [Fact]
    public void ASourceThatDoesNotParseHasNoPlacement()
        => Assert.Empty(
            CommentSweep.PlacementsIn(
                (_,
                 _,
                 _) => true,
                "class Shelf {"));

    [Fact]
    public void EveryGapTakesEachComment()
    {
        var placements
            = CommentSweep.PlacementsIn(
                (_,
                 _,
                 _) => true,
                "class Shelf\n{\n    int count;\n}\n");

        // Seven tokens before the end of the file: a gap after each, each with the four of them.
        Assert.Equal(
            28,
            placements.Count);

        Assert.Equal(
            [
                "class /* c */ Shelf\n{\n    int count;\n}\n",
                "class // c\n    Shelf\n{\n    int count;\n}\n",
                "class\n    // c\n    Shelf\n{\n    int count;\n}\n",
                "class\n#pragma warning disable c\n    Shelf\n{\n    int count;\n}\n",
                "class Shelf /* c */\n{\n    int count;\n}\n",
                "class Shelf // c\n{\n    int count;\n}\n",
                "class Shelf\n    // c\n{\n    int count;\n}\n",
                "class Shelf\n#pragma warning disable c\n{\n    int count;\n}\n",
            ],
            placements
                .Take(8)
                .Select(placement => placement.Text));

        Assert.Equal(
            [
                false,
                false,
                false,
                false,
                true,
                true,
                true,
                true,
            ],
            placements
                .Take(8)
                .Select(placement => placement.EndsItsLine));

        Assert.Equal(
            "class Shelf\n{\n    int count;\n}\n#pragma warning disable c\n",
            placements[^1].Text);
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
