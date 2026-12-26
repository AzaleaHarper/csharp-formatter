using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The lines of diff one <c>csf --check --diff</c> run prints: each file up to its own limit,
/// all files together up to the run's, and a count of the files that came after it.
/// </summary>
public sealed class DiffBudgetTests
{
    [Fact]
    public void A_File_Past_Its_Own_Limit_Is_Cut_At_It_And_Says_What_Is_Left_Out()
    {
        DiffBudget diffBudget
            = new();

        // 300 lines that all change: a header, 300 removed and 300 added lines.
        var block
            = BlockLines(
                diffBudget.BlockFor(
                    "Big.cs",
                    Numbered(
                        300,
                        "new"),
                    Numbered(
                        300,
                        "old")));

        Assert.Equal(
            3
                + UnifiedDiff.MaxLinesPerFile
                + 1,
            block.Length);

        Assert.Equal(
            "csf: diff cut here; 401 more lines are not shown (at most 200 lines per file)",
            block[^1]);

        Assert.Null(diffBudget.ClosingNotice());
    }

    [Fact]
    public void A_File_That_Meets_The_End_Of_The_Runs_Lines_Is_Cut_There_And_Says_So()
    {
        DiffBudget diffBudget
            = new();

        TakeWholeFiles(
            9,
            diffBudget);

        // 150 of the 200 lines left.
        Assert.Equal(
            3 + 150,
            BlockLines(
                diffBudget.BlockFor(
                    "Middle.cs",
                    Numbered(
                        75,
                        "new"),
                    Numbered(
                        74,
                        "old")))
                .Length);

        var block
            = BlockLines(
                diffBudget.BlockFor(
                    "Last.cs",
                    Numbered(
                        300,
                        "new"),
                    Numbered(
                        300,
                        "old")));

        Assert.Equal(
            3
                + 50
                + 1,
            block.Length);

        Assert.Equal(
            "csf: diff cut here; 551 more lines are not shown (at most 2000 lines per run)",
            block[^1]);

        Assert.Null(diffBudget.ClosingNotice());
    }

    [Fact]
    public void A_File_Within_Both_Limits_Gets_Its_Whole_Diff()
    {
        DiffBudget diffBudget
            = new();

        Assert.Equal(
            UnifiedDiff.Between(
                "Thing.cs",
                "a\nB\nc\n",
                "a\nb\nc\n")
                .Render(
                    isRunLimit: false,
                    maxLines: int.MaxValue),
            diffBudget.BlockFor(
                "Thing.cs",
                "a\nB\nc\n",
                "a\nb\nc\n"));

        Assert.Null(diffBudget.ClosingNotice());
    }

    [Fact]
    public void Files_That_Come_After_The_Runs_Lines_Are_Used_Get_No_Diff_And_Are_Counted()
    {
        DiffBudget diffBudget
            = new();

        TakeWholeFiles(
            DiffBudget.MaxLinesPerRun / UnifiedDiff.MaxLinesPerFile,
            diffBudget);

        Assert.Null(diffBudget.ClosingNotice());

        Assert.Equal(
            "",
            diffBudget.BlockFor(
                "Late.cs",
                "a\nB\nc\n",
                "a\nb\nc\n"));

        Assert.Equal(
            "csf: the diff of 1 more file is not shown (at most 2000 lines per run)",
            diffBudget.ClosingNotice());

        Assert.Equal(
            "",
            diffBudget.BlockFor(
                "Later.cs",
                "a\nB\nc\n",
                "a\nb\nc\n"));

        Assert.Equal(
            "csf: the diffs of 2 more files are not shown (at most 2000 lines per run)",
            diffBudget.ClosingNotice());

        // A file with no line to show takes none: its one sentence is still said.
        Assert.Contains(
            "the file would get its byte order mark",
            diffBudget.BlockFor(
                "Mark.cs",
                "a\n",
                "a\n"),
            StringComparison.Ordinal);

        Assert.Equal(
            "csf: the diffs of 2 more files are not shown (at most 2000 lines per run)",
            diffBudget.ClosingNotice());
    }

    // Files whose diff is longer than a file's limit, so each takes the whole of it.
    private static void TakeWholeFiles(
        int count,
        DiffBudget diffBudget)
    {
        for (var file = 0;
             file < count;
             file++)
        {
            Assert.Equal(
                3
                    + UnifiedDiff.MaxLinesPerFile
                    + 1,
                BlockLines(
                    diffBudget.BlockFor(
                        $"Big{file}.cs",
                        Numbered(
                            300,
                            "new"),
                        Numbered(
                            300,
                            "old")))
                    .Length);
        }
    }

    private static string[] BlockLines(
        string block)
        => block
            .ReplaceLineEndings("\n")
            .Split(
                '\n',
                StringSplitOptions.RemoveEmptyEntries);

    private static string Numbered(
        int count,
        string word)
        => string.Concat(
            Enumerable.Range(
                1,
                count)
                .Select(number => $"{word} {number}\n"));
}
