using System.Text;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The diff <c>csf --check --diff</c> prints for one file: git's unified form, hunk by hunk,
/// what it does with line endings and a missing final newline, where it is cut, and the name
/// the file gets in it.
/// </summary>
public sealed class UnifiedDiffTests
{
    private const string NoNewline
        = "\\ No newline at end of file";

    private const int Unlimited
        = int.MaxValue;

    [Fact]
    public void A_Changed_Line_Comes_With_Three_Lines_Of_Context_On_Each_Side()
        => Assert.Equal(
            Lines(
                "diff --git a/src/Thing.cs b/src/Thing.cs",
                "--- a/src/Thing.cs",
                "+++ b/src/Thing.cs",
                "@@ -2,7 +2,7 @@",
                " line 2",
                " line 3",
                " line 4",
                "-line 5",
                "+LINE 5",
                " line 6",
                " line 7",
                " line 8"),
            Render(
                "src/Thing.cs",
                Numbered(10)
                    .Replace(
                        "line 5\n",
                        "LINE 5\n"),
                Numbered(10)));

    [Fact]
    public void A_Crlf_Text_Shows_The_Line_That_Changed_And_No_Carriage_Return()
    {
        var crlf
            = Numbered(10)
                .Replace(
                    "\n",
                    "\r\n");

        var rendered
            = Render(
                "Thing.cs",
                crlf.Replace(
                    "line 5\r\n",
                    "LINE 5\r\n"),
                crlf);

        Assert.Equal(
            Render(
                "Thing.cs",
                Numbered(10)
                    .Replace(
                        "line 5\n",
                        "LINE 5\n"),
                Numbered(10)),
            rendered);

        Assert.DoesNotContain(
            '\r',
            rendered.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void A_Diff_Longer_Than_Its_Limit_Is_Cut_And_Says_How_Many_Lines_Are_Left_Out()
    {
        var unifiedDiff
            = UnifiedDiff.Between(
                "Thing.cs",
                Numbered(10)
                    .Replace(
                        "line 5\n",
                        "LINE 5\n"),
                Numbered(10));

        Assert.Equal(
            9,
            unifiedDiff.LineCount);

        Assert.Equal(
            Lines(
                "diff --git a/Thing.cs b/Thing.cs",
                "--- a/Thing.cs",
                "+++ b/Thing.cs",
                "@@ -2,7 +2,7 @@",
                " line 2",
                " line 3",
                " line 4",
                "csf: diff cut here; 5 more lines are not shown (at most 200 lines per file)"),
            Normal(
                unifiedDiff.Render(
                    isRunLimit: false,
                    maxLines: 4)));

        Assert.EndsWith(
            "-line 5\ncsf: diff cut here; 4 more lines are not shown (at most 2000 lines per run)\n",
            Normal(
                unifiedDiff.Render(
                    isRunLimit: true,
                    maxLines: 5)));

        Assert.EndsWith(
            " line 7\ncsf: diff cut here; 1 more line is not shown (at most 200 lines per file)\n",
            Normal(
                unifiedDiff.Render(
                    isRunLimit: false,
                    maxLines: 8)));

        Assert.EndsWith(
            " line 7\n line 8\n",
            Normal(
                unifiedDiff.Render(
                    isRunLimit: false,
                    maxLines: 9)));
    }

    [Fact]
    public void A_File_Is_Named_From_The_Working_Folder_With_Forward_Slashes()
    {
        var folder
            = Path.Combine(
                Path.GetTempPath(),
                "repo");

        Assert.Equal(
            "src/App/Thing.cs",
            UnifiedDiff.LabelFor(
                Path.Combine(
                    folder,
                    "src",
                    "App",
                    "Thing.cs"),
                folder));

        Assert.Equal(
            "src/Thing.cs",
            UnifiedDiff.LabelFor(
                Path.Combine(
                    "src",
                    "Thing.cs"),
                folder));

        // Two dots at the start of a name are a name, not the folder above.
        Assert.Equal(
            "..notes/Thing.cs",
            UnifiedDiff.LabelFor(
                Path.Combine(
                    folder,
                    "..notes",
                    "Thing.cs"),
                folder));
    }

    [Fact]
    public void A_File_Outside_The_Working_Folder_Is_Named_By_Its_Full_Path_Without_The_Root()
    {
        var folder
            = Path.Combine(
                Path.GetTempPath(),
                "repo");

        var outside
            = Path.Combine(
                Path.GetTempPath(),
                "other",
                "Thing.cs");

        var label
            = UnifiedDiff.LabelFor(
                outside,
                folder);

        Assert.Equal(
            outside[
                Path.GetPathRoot(outside)!
                    .Length..]
                .Replace(
                    Path.DirectorySeparatorChar,
                    '/'),
            label);

        Assert.EndsWith(
            "other/Thing.cs",
            label,
            StringComparison.Ordinal);

        Assert.DoesNotContain(
            "..",
            label,
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_Last_Line_Without_A_Newline_Is_Marked_In_Gits_Words_Wherever_It_Stands()
    {
        // The text gains its final newline: the last line changes.
        Assert.Equal(
            Lines(
                "@@ -1,2 +1,2 @@",
                " a",
                "-b",
                NoNewline,
                "+b"),
            Hunks(
                "a\nb\n",
                "a\nb"));

        // The text loses it.
        Assert.Equal(
            Lines(
                "@@ -1,2 +1,2 @@",
                " a",
                "-b",
                "+b",
                NoNewline),
            Hunks(
                "a\nb",
                "a\nb\n"));

        // Neither text has one, and the last line is context.
        Assert.Equal(
            Lines(
                "@@ -1,3 +1,3 @@",
                "-a",
                "+A",
                " b",
                " c",
                NoNewline),
            Hunks(
                "A\nb\nc",
                "a\nb\nc"));
    }

    [Fact]
    public void A_Text_Made_From_Nothing_And_A_Text_Emptied_Name_The_Line_Before()
    {
        Assert.Equal(
            Lines(
                "@@ -0,0 +1,2 @@",
                "+a",
                "+b"),
            Hunks(
                "a\nb\n",
                ""));

        Assert.Equal(
            Lines(
                "@@ -1,2 +0,0 @@",
                "-a",
                "-b"),
            Hunks(
                "",
                "a\nb\n"));

        // One line on each side is written without its length.
        Assert.Equal(
            Lines(
                "@@ -1 +1 @@",
                "-a",
                "+b"),
            Hunks(
                "b\n",
                "a\n"));
    }

    [Fact]
    public void A_Text_With_More_Changes_Than_The_Search_Follows_Gets_A_Diff_That_Applies()
    {
        var changes
            = UnifiedDiff.MaxSearchedChanges;

        // Every line differs, so the search finds no line to keep.
        var allOld
            = Numbered(
                changes,
                "old");

        var allNew
            = Numbered(
                changes,
                "new");

        Assert.Equal(
            allNew,
            Apply(
                allOld,
                Render(
                    "Thing.cs",
                    allNew,
                    allOld)));

        // Blocks of changed lines with a kept line between them, and a changed last line so
        // that the lines both texts end with do not shorten the search: the search is part
        // of the way through when it stops, and what it found is kept.
        var oldText
            = Blocks("old");

        var newText
            = Blocks("new");

        var rendered
            = Render(
                "Thing.cs",
                newText,
                oldText);

        Assert.Equal(
            newText,
            Apply(
                oldText,
                rendered));

        // The first kept line is found before the search stops, so it is context, not a
        // removed and an added line.
        Assert.Contains(
            "\n kept 0\n",
            Normal(rendered),
            StringComparison.Ordinal);
    }

    // Eight blocks of lines that start with `word`, each a quarter of the changes the search
    // follows and each followed by a line that is the same whatever the word, then one more
    // line with the word.
    private static string Blocks(
        string word)
        => string.Concat(
            Enumerable.Range(
                0,
                8)
                .Select(
                    block => $"{Numbered(
                        UnifiedDiff.MaxSearchedChanges / 4,
                        $"{word} {block}")}kept {block}\n"))
        + $"{word} end\n";

    [Fact]
    public void Every_Diff_Of_Random_Texts_Applies_And_Has_As_Few_Changed_Lines_As_Can_Be()
    {
        Random random
            = new(20261225);

        for (var pair = 0;
             pair < 2000;
             pair++)
        {
            var oldText
                = RandomText(random);

            var newText
                = pair % 2
                == 0
                ? RandomText(random)
                : Mutated(
                    oldText,
                    random);

            var rendered
                = Render(
                    "Thing.cs",
                    newText,
                    oldText);

            if (oldText == newText)
            {
                // No hunk: the sentence for a file whose text stays as it is.
                Assert.Equal(
                    0,
                    ChangedLines(rendered));

                continue;
            }

            Assert.True(
                Apply(
                    oldText,
                    rendered)
                    == newText,
                $"pair {pair}: the diff does not give the new text\nold:\n{oldText}\nnew:\n{newText}\ndiff:\n{rendered}");

            var oldLines
                = SplitLines(oldText);

            var newLines
                = SplitLines(newText);

            var fewest
                = oldLines.Count + newLines.Count
                - 2
                    * CommonLines(
                        newLines,
                        oldLines);

            Assert.True(
                ChangedLines(rendered)
                    == fewest,
                $"pair {pair}: {ChangedLines(rendered)} changed lines, {fewest} would do\nold:\n{oldText}\nnew:\n{newText}\ndiff:\n{rendered}");
        }
    }

    // Up to thirty lines drawn from a few, so that many lines repeat, with or without a
    // final newline.
    private static string RandomText(
        Random random)
    {
        var kinds
            = random.Next(
                1,
                6);

        var text
            = string.Concat(
                Enumerable.Range(
                    0,
                    random.Next(31))
                    .Select(_ => $"text {random.Next(kinds)}\n"));

        return random.Next(4)
            == 0
            ? text.TrimEnd('\n')
            : text;
    }

    // The old text with a few of its lines removed, replaced or given a line before them.
    private static string Mutated(
        string oldText,
        Random random)
    {
        var lines
            = SplitLines(oldText);

        for (var change
                 = random.Next(
                     1,
                     5);
             change > 0;
             change--)
        {
            var at
                = random.Next(
                    lines.Count + 1);

            switch (random.Next(3))
            {
                case 0 when at < lines.Count:
                {
                    lines.RemoveAt(at);

                    break;
                }
                case 1 when at < lines.Count:
                {
                    lines[at]
                        = $"changed {random.Next(3)}\n";

                    break;
                }
                default:
                {
                    lines.Insert(
                        at,
                        $"added {random.Next(3)}\n");

                    break;
                }
            }
        }

        // A line that lost its newline in the middle would join the next one.
        return string.Concat(
            lines.Select(
                line => line.EndsWith('\n')
                    ? line
                    : $"{line}\n"));
    }

    private static int ChangedLines(
        string rendered)
        => Normal(rendered)
            .Split('\n')
            .Skip(3)
            .Count(
                line => line.StartsWith('+')
                    || line.StartsWith('-'));

    // The text the hunks of `rendered` make of `oldText`. Every context line and every removed
    // line is compared to the old text, and every hunk's header to the lines under it, so a
    // diff that names the wrong lines fails here. Both texts end their lines with LF.
    private static string Apply(
        string oldText,
        string rendered)
    {
        var oldLines
            = SplitLines(oldText);

        var diffLines
            = Normal(rendered)
                .Split(
                    '\n',
                    StringSplitOptions.RemoveEmptyEntries)
                .Skip(3)
                .ToList();

        StringBuilder newText
            = new();

        var newCount
            = 0;

        var oldIndex
            = 0;

        var newLeft
            = 0;

        var oldLeft
            = 0;

        for (var i = 0;
             i < diffLines.Count;
             i++)
        {
            var line
                = diffLines[i];

            var isLastOfItsText
                = i + 1
                < diffLines.Count
                && diffLines[
                    i + 1]
                    == NoNewline;

            if (line.StartsWith(
                "@@",
                StringComparison.Ordinal))
            {
                Assert.True(
                    newLeft == 0
                        && oldLeft == 0,
                    $"the hunk before '{line}' has not the lines its header counts");

                var (oldBefore,
                     oldLength,
                     newBefore,
                     newLength)
                    = Header(line);

                Assert.True(
                    oldBefore >= oldIndex,
                    $"'{line}' starts before the hunk above it ends");

                while (oldIndex < oldBefore)
                {
                    newText.Append(oldLines[oldIndex]);

                    oldIndex++;

                    newCount++;
                }

                Assert.True(
                    newBefore == newCount,
                    $"'{line}' names new line {newBefore + 1}, the text is at {newCount + 1}");

                newLeft
                    = newLength;

                oldLeft
                    = oldLength;

                continue;
            }

            if (line == NoNewline)
            {
                continue;
            }

            var text
                = line[1..];

            if (line[0] != '+')
            {
                Assert.True(
                    oldLines[oldIndex]
                        == (isLastOfItsText
                            ? text
                            : $"{text}\n"),
                    $"'{line}' is not old line {oldIndex + 1}: '{oldLines[oldIndex]}'");

                oldIndex++;

                oldLeft--;
            }

            if (line[0] != '-')
            {
                newText.Append(
                    isLastOfItsText
                        ? text
                        : $"{text}\n");

                newCount++;

                newLeft--;
            }
        }

        Assert.True(
            newLeft == 0
                && oldLeft == 0,
            "the last hunk has not the lines its header counts");

        while (oldIndex < oldLines.Count)
        {
            newText.Append(oldLines[oldIndex]);

            oldIndex++;
        }

        return newText.ToString();
    }

    // The text as lines, each with its line ending; the last has none when the text does not
    // end in one.
    private static List<string> SplitLines(
        string text)
    {
        List<string> lines
            = [];

        var start
            = 0;

        while (start < text.Length)
        {
            var end
                = text.IndexOf(
                    '\n',
                    start);

            if (end < 0)
            {
                lines.Add(text[start..]);

                break;
            }

            lines.Add(
                text[
                    start..(end + 1)]);

            start
                = end + 1;
        }

        return lines;
    }

    // A hunk header's ranges: the lines before the hunk and its length, in each text.
    private static (int OldBefore, int OldLength, int NewBefore, int NewLength) Header(
        string line)
    {
        var ranges
            = line.Split(' ');

        var (oldBefore,
             oldLength)
            = Range(ranges[1][1..]);

        var (newBefore,
             newLength)
            = Range(ranges[2][1..]);

        return (oldBefore,
                oldLength,
                newBefore,
                newLength);
    }

    // "3,2" is two lines from line 3; "3" is line 3 alone; "3,0" is no line, after line 3.
    private static (int Before, int Length) Range(
        string range)
    {
        var parts
            = range.Split(',');

        var first
            = int.Parse(
                parts[0],
                System.Globalization.CultureInfo.InvariantCulture);

        var length
            = parts.Length == 1
            ? 1
            : int.Parse(
                parts[1],
                System.Globalization.CultureInfo.InvariantCulture);

        return (length == 0
                    ? first
                    : first - 1,
                length);
    }

    // The most lines the two texts can keep in common, in order: the lines of the longest
    // common subsequence.
    private static int CommonLines(
        List<string> newLines,
        List<string> oldLines)
    {
        var common
            = new int[oldLines.Count + 1, newLines.Count + 1];

        for (var old = 1;
             old <= oldLines.Count;
             old++)
        {
            for (var @new = 1;
                 @new <= newLines.Count;
                 @new++)
            {
                common[old, @new]
                    = oldLines[
                        old - 1]
                    == newLines[
                        @new - 1]
                    ? common[
                        old - 1,
                        @new - 1]
                        + 1
                    : Math.Max(
                        common[
                            old - 1,
                            @new],
                        common[
                            old,
                            @new - 1]);
            }
        }

        return common[oldLines.Count, newLines.Count];
    }

    [Fact]
    public void Lines_Added_After_The_Last_Line_Come_With_The_Lines_Before_Them()
        => Assert.Equal(
            Lines(
                "@@ -3,3 +3,5 @@",
                " line 3",
                " line 4",
                " line 5",
                "+line 6",
                "+line 7"),
            Hunks(
                Numbered(7),
                Numbered(5)));

    [Fact]
    public void Removed_Lines_Come_Before_The_Lines_That_Replace_Them()
        => Assert.Equal(
            Lines(
                "@@ -1,4 +1,4 @@",
                " a",
                "-b",
                "-c",
                "+X",
                "+Y",
                " d"),
            Hunks(
                "a\nX\nY\nd\n",
                "a\nb\nc\nd\n"));

    // A search that stops has the lines it added behind it and the lines it never reached
    // still to remove: that change is ordered like every other.
    [Fact]
    public void Removed_Lines_Come_First_Where_The_Search_Stopped_As_Well()
    {
        var changes
            = UnifiedDiff.MaxSearchedChanges;

        var hunkLines
            = Hunks(
                Numbered(
                    changes,
                    "new"),
                Numbered(
                    changes,
                    "old"))
                .Split(
                    '\n',
                    StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(
            $"@@ -1,{changes} +1,{changes} @@",
            hunkLines[0]);

        Assert.Equal(
            Enumerable.Range(
                1,
                changes)
                .Select(number => $"-old {number}")
                .Concat(
                    Enumerable.Range(
                        1,
                        changes)
                        .Select(number => $"+new {number}")),
            hunkLines.Skip(1));
    }

    [Fact]
    public void Texts_That_Are_The_Same_Say_That_The_Byte_Order_Mark_Is_What_Would_Change()
    {
        var unifiedDiff
            = UnifiedDiff.Between(
                "Thing.cs",
                Numbered(3),
                Numbered(3));

        Assert.Equal(
            0,
            unifiedDiff.LineCount);

        Assert.Equal(
            Lines(
                "diff --git a/Thing.cs b/Thing.cs",
                "--- a/Thing.cs",
                "+++ b/Thing.cs",
                "csf: no line changes; the file would get its byte order mark"),
            Normal(
                unifiedDiff.Render(
                    isRunLimit: false,
                    maxLines: 0)));
    }

    private static string Lines(
        params string[] lines)
        => string.Concat(
            lines.Select(line => $"{line}\n"));

    [Fact]
    public void Two_Changes_Share_A_Hunk_When_Six_Lines_Or_Fewer_Lie_Between_Them()
    {
        // Lines 3 and 10 change: the six lines between them are all context of one or the other.
        Assert.Equal(
            [
                "@@ -1,13 +1,13 @@",
            ],
            Headers(
                Numbered(20)
                    .Replace(
                        "line 3\n",
                        "LINE 3\n")
                    .Replace(
                        "line 10\n",
                        "LINE 10\n"),
                Numbered(20)));

        // Lines 3 and 11: line 7 is context of neither.
        Assert.Equal(
            [
                "@@ -1,6 +1,6 @@",
                "@@ -8,7 +8,7 @@",
            ],
            Headers(
                Numbered(20)
                    .Replace(
                        "line 3\n",
                        "LINE 3\n")
                    .Replace(
                        "line 11\n",
                        "LINE 11\n"),
                Numbered(20)));
    }

    private static string[] Headers(
        string newText,
        string oldText)
        => Hunks(
            newText,
            oldText)
            .Split(
                '\n',
                StringSplitOptions.RemoveEmptyEntries)
            .Where(
                line => line.StartsWith(
                    "@@",
                    StringComparison.Ordinal))
            .ToArray();

    // The diff's lines under its three header lines.
    private static string Hunks(
        string newText,
        string oldText)
        => string.Concat(
            Render(
                "Thing.cs",
                newText,
                oldText)
                .Split(
                    '\n',
                    StringSplitOptions.RemoveEmptyEntries)
                .Skip(3)
                .Select(line => $"{line}\n"));

    private static string Render(
        string label,
        string newText,
        string oldText)
        => Normal(
            UnifiedDiff.Between(
                label,
                newText,
                oldText)
                .Render(
                    isRunLimit: false,
                    maxLines: Unlimited));

    // What the diff prints, with LF for the platform's line ending.
    private static string Normal(
        string rendered)
        => rendered.ReplaceLineEndings("\n");

    private static string Numbered(
        int count,
        string word = "line")
        => string.Concat(
            Enumerable.Range(
                1,
                count)
                .Select(number => $"{word} {number}\n"));
}
