using System.Text;

namespace Csf.Cli;

/// <summary>
/// What <c>csf --check --diff</c> prints for one file: the lines that would change, as a
/// unified diff the way git writes one, so that the log of a failed check shows them.
/// </summary>
internal sealed class UnifiedDiff
{
    // The unchanged lines shown before and after a change, git's own count.
    private const int ContextLines
        = 3;

    /// <summary>
    /// The lines of diff printed for one file; what is past them is counted, not printed.
    /// </summary>
    public const int MaxLinesPerFile
        = 200;

    /// <summary>
    /// The changed lines the search for the shortest diff follows. A file with more keeps
    /// the diff found so far and gets the rest of its lines as one removed block and one
    /// added block: still a diff of the two texts, and one that is cut at
    /// <see cref="MaxLinesPerFile"/> in any case.
    /// </summary>
    internal const int MaxSearchedChanges
        = 1000;

    // No path on this diagonal stays inside the two texts.
    private const int Unreached
        = -1;

    private readonly IReadOnlyList<string> _hunkLines;

    private readonly string _label;

    private UnifiedDiff(
        IReadOnlyList<string> hunkLines,
        string label)
    {
        _hunkLines
            = hunkLines;

        _label
            = label;
    }

    /// <summary>The lines of the file's hunks, all of them.</summary>
    public int LineCount
        => _hunkLines.Count;

    /// <summary>
    /// The diff from <paramref name="oldText"/> to <paramref name="newText"/>, named
    /// <paramref name="label"/> in its header. A line is compared with its ending, so a CRLF
    /// file whose formatted text is CRLF too shows only the lines that change.
    /// </summary>
    public static UnifiedDiff Between(
        string label,
        string newText,
        string oldText)
    {
        var newLines
            = SplitLines(newText);

        var oldLines
            = SplitLines(oldText);

        return new UnifiedDiff(
            HunkLines(
                Edits(
                    newLines,
                    oldLines),
                newLines,
                oldLines),
            label);
    }

    // The text as lines, each with its ending; the last has none when the text does not end
    // in one.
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

    // The hunks as git prints them: each change with ContextLines unchanged lines around it,
    // two changes in one hunk when their context would meet.
    private static List<string> HunkLines(
        List<Edit> edits,
        List<string> newLines,
        List<string> oldLines)
    {
        List<string> lines
            = [];

        var index
            = 0;

        while (true)
        {
            var firstChange
                = NextChange(
                    edits,
                    index);

            if (firstChange == edits.Count)
            {
                return lines;
            }

            var hunkStart
                = Math.Max(
                    firstChange - ContextLines,
                    index);

            var hunkEnd
                = HunkEnd(
                    edits,
                    firstChange);

            AppendHunk(
                edits,
                hunkEnd,
                hunkStart,
                lines,
                newLines,
                oldLines);

            index
                = hunkEnd;
        }
    }

    // One past the last line of the hunk that starts with the change at `firstChange`: the
    // hunk goes on while the next change is no more than twice the context away.
    private static int HunkEnd(
        List<Edit> edits,
        int firstChange)
    {
        var lastChange
            = firstChange;

        while (true)
        {
            var nextChange
                = NextChange(
                    edits,
                    lastChange + 1);

            if (nextChange == edits.Count
                || nextChange
                    - lastChange
                    - 1
                    > 2 * ContextLines)
            {
                return Math.Min(
                    lastChange
                        + 1
                        + ContextLines,
                    edits.Count);
            }

            lastChange
                = nextChange;
        }
    }

    private static int NextChange(
        List<Edit> edits,
        int from)
    {
        var index
            = from;

        while (index < edits.Count
            && edits[index].Kind == EditKind.Equal)
        {
            index++;
        }

        return index;
    }

    private static void AppendHunk(
        List<Edit> edits,
        int hunkEnd,
        int hunkStart,
        List<string> lines,
        List<string> newLines,
        List<string> oldLines)
    {
        var newLength
            = 0;

        var oldLength
            = 0;

        for (var i = hunkStart;
             i < hunkEnd;
             i++)
        {
            if (edits[i].Kind != EditKind.Insert)
            {
                oldLength++;
            }

            if (edits[i].Kind != EditKind.Delete)
            {
                newLength++;
            }
        }

        var oldRange
            = Range(
                oldLength,
                edits[hunkStart].OldIndex);

        var newRange
            = Range(
                newLength,
                edits[hunkStart].NewIndex);

        lines.Add($"@@ -{oldRange} +{newRange} @@");

        for (var i = hunkStart;
             i < hunkEnd;
             i++)
        {
            var edit
                = edits[i];

            AppendLine(
                edit.Kind == EditKind.Insert
                    ? newLines[edit.NewIndex]
                    : oldLines[edit.OldIndex],
                lines,
                edit.Kind switch
                {
                    EditKind.Delete => '-',
                    EditKind.Insert => '+',
                    _ => ' ',
                });
        }
    }

    // A hunk's range as git writes it: the first line counted from one, then the length
    // unless it is one; a side with no line names the line before it.
    private static string Range(
        int length,
        int linesBefore)
        => length switch
        {
            0 => $"{linesBefore},0",
            1 => $"{linesBefore + 1}",
            _ => $"{linesBefore + 1},{length}",
        };

    // One line of a hunk, without its ending; a last line that has none is followed by the
    // notice git prints for it.
    private static void AppendLine(
        string line,
        List<string> lines,
        char marker)
    {
        if (line.EndsWith('\n'))
        {
            lines.Add($"{marker}{line.TrimEnd('\n').TrimEnd('\r')}");

            return;
        }

        lines.Add($"{marker}{line}");

        lines.Add("\\ No newline at end of file");
    }

    // The edits that turn the old lines into the new: the lines both texts begin and end
    // with are kept, and the shortest edit script is searched between them.
    private static List<Edit> Edits(
        List<string> newLines,
        List<string> oldLines)
    {
        var prefix
            = 0;

        while (prefix < oldLines.Count
            && prefix < newLines.Count
            && oldLines[prefix] == newLines[prefix])
        {
            prefix++;
        }

        var suffix
            = 0;

        while (suffix
            < oldLines.Count - prefix
            && suffix
                < newLines.Count - prefix
            && oldLines[
                oldLines.Count
                    - 1
                    - suffix]
                == newLines[
                    newLines.Count
                        - 1
                        - suffix])
        {
            suffix++;
        }

        List<Edit> edits
            = [];

        for (var i = 0;
             i < prefix;
             i++)
        {
            edits.Add(
                new Edit(
                    EditKind.Equal,
                    i,
                    i));
        }

        edits.AddRange(
            MiddleEdits(
                newLines.Count
                    - prefix
                    - suffix,
                newLines,
                oldLines.Count
                    - prefix
                    - suffix,
                oldLines,
                prefix));

        for (var i = 0;
             i < suffix;
             i++)
        {
            edits.Add(
                new Edit(
                    EditKind.Equal,
                    newLines.Count - suffix
                        + i,
                    oldLines.Count - suffix
                        + i));
        }

        return RemovalsFirst(edits);
    }

    // Myers' search for the shortest edit script over the lines between the common start and
    // end: `oldCount` old lines and `newCount` new ones, both from `start`. Each round allows
    // one more changed line and keeps, for every diagonal, the furthest old line a path with
    // that many changes reaches. A search that would pass MaxSearchedChanges stops: the path
    // that got furthest is kept, and the lines after it are one removed and one added block.
    private static List<Edit> MiddleEdits(
        int newCount,
        List<string> newLines,
        int oldCount,
        List<string> oldLines,
        int start)
    {
        var limit
            = Math.Min(
                newCount + oldCount,
                MaxSearchedChanges);

        // furthest[offset + k] is the old line reached on diagonal k (old minus new).
        var offset
            = limit + 1;

        var furthest
            = new int[2 * limit + 3];

        // rounds[d] is `furthest` as it stood when round d began, for the diagonals -d to d:
        // what round d - 1 found, which is what round d stepped from.
        List<int[]> rounds
            = [];

        var endOld
            = Unreached;

        var endNew
            = Unreached;

        for (var round = 0;
             round <= limit
                 && endOld == Unreached;
             round++)
        {
            rounds.Add(
                furthest
                    .AsSpan(
                        offset - round,
                        2 * round
                            + 1)
                    .ToArray());

            for (var diagonal = -round;
                 diagonal <= round;
                 diagonal += 2)
            {
                var reachedOld
                    = StepOnto(
                        diagonal,
                        furthest,
                        newCount,
                        offset,
                        oldCount,
                        round,
                        out _);

                if (reachedOld == Unreached)
                {
                    furthest[
                        offset + diagonal]
                        = Unreached;

                    continue;
                }

                var reachedNew
                    = reachedOld - diagonal;

                while (reachedOld < oldCount
                    && reachedNew < newCount
                    && oldLines[
                        start + reachedOld]
                        == newLines[
                            start + reachedNew])
                {
                    reachedOld++;

                    reachedNew++;
                }

                furthest[
                    offset + diagonal]
                    = reachedOld;

                if (reachedOld == oldCount
                    && reachedNew == newCount)
                {
                    endOld
                        = reachedOld;

                    endNew
                        = reachedNew;

                    break;
                }
            }
        }

        var lastRound
            = rounds.Count - 1;

        // The search stopped at its limit: the path that got furthest stands for it.
        if (endOld == Unreached)
        {
            (endOld,
             endNew)
                = FurthestReached(
                    furthest,
                    lastRound,
                    offset);
        }

        var edits
            = PathBack(
                endNew,
                endOld,
                lastRound,
                newCount,
                oldCount,
                rounds,
                start);

        for (var oldIndex = endOld;
             oldIndex < oldCount;
             oldIndex++)
        {
            edits.Add(
                new Edit(
                    EditKind.Delete,
                    start + endNew,
                    start + oldIndex));
        }

        for (var newIndex = endNew;
             newIndex < newCount;
             newIndex++)
        {
            edits.Add(
                new Edit(
                    EditKind.Insert,
                    start + newIndex,
                    start + oldCount));
        }

        return edits;
    }

    // The point the search got furthest to in its last round, counted in lines of both
    // texts.
    private static (int Old, int New) FurthestReached(
        int[] furthest,
        int lastRound,
        int offset)
    {
        var bestOld
            = 0;

        var bestNew
            = 0;

        for (var diagonal = -lastRound;
             diagonal <= lastRound;
             diagonal += 2)
        {
            var reached
                = furthest[
                    offset + diagonal];

            if (reached != Unreached
                && reached + reached
                    - diagonal
                    > bestOld + bestNew)
            {
                bestOld
                    = reached;

                bestNew
                    = reached - diagonal;
            }
        }

        return (bestOld,
                bestNew);
    }

    // The edits of the path that ends at (endOld, endNew) after `lastRound` changed lines,
    // read back round by round from what each round found, and returned first to last.
    private static List<Edit> PathBack(
        int endNew,
        int endOld,
        int lastRound,
        int newCount,
        int oldCount,
        List<int[]> rounds,
        int start)
    {
        List<Edit> backwards
            = [];

        var oldIndex
            = endOld;

        var newIndex
            = endNew;

        for (var round = lastRound;
             round >= 0;
             round--)
        {
            // rounds[round] holds the diagonals -round to round, so its offset is `round`.
            var steppedOld
                = StepOnto(
                    oldIndex - newIndex,
                    rounds[round],
                    newCount,
                    round,
                    oldCount,
                    round,
                    out var isRemoval);

            var steppedNew
                = steppedOld
                - (oldIndex - newIndex);

            while (oldIndex > steppedOld
                && newIndex > steppedNew)
            {
                oldIndex--;

                newIndex--;

                backwards.Add(
                    new Edit(
                        EditKind.Equal,
                        start + newIndex,
                        start + oldIndex));
            }

            if (round == 0)
            {
                break;
            }

            if (isRemoval)
            {
                oldIndex--;

                backwards.Add(
                    new Edit(
                        EditKind.Delete,
                        start + newIndex,
                        start + oldIndex));
            }
            else
            {
                newIndex--;

                backwards.Add(
                    new Edit(
                        EditKind.Insert,
                        start + newIndex,
                        start + oldIndex));
            }
        }

        backwards.Reverse();

        return backwards;
    }

    // Where a path with `round` changed lines first stands on `diagonal`: one step right from
    // the diagonal below (an old line removed) or one step down from the diagonal above (a
    // new line added), whichever is further along and stays inside both texts. `furthest`
    // holds the round before. `isRemoval` says which step it was.
    private static int StepOnto(
        int diagonal,
        int[] furthest,
        int newCount,
        int offset,
        int oldCount,
        int round,
        out bool isRemoval)
    {
        isRemoval
            = false;

        if (round == 0)
        {
            return 0;
        }

        var best
            = Unreached;

        if (diagonal + 1
            <= round - 1)
        {
            var above
                = furthest[
                    offset
                        + diagonal
                        + 1];

            if (above != Unreached
                && above - diagonal
                    <= newCount)
            {
                best
                    = above;
            }
        }

        if (diagonal - 1
            >= 1 - round)
        {
            var below
                = furthest[
                    offset + diagonal
                        - 1];

            if (below != Unreached
                && below + 1
                    <= oldCount
                && below + 1
                    > best)
            {
                best
                    = below + 1;

                isRemoval
                    = true;
            }
        }

        return best;
    }

    // The same edits with each run of changes ordered as git prints one: every removed line,
    // then every added line.
    private static List<Edit> RemovalsFirst(
        List<Edit> edits)
    {
        List<Edit> ordered
            = new(edits.Count);

        var index
            = 0;

        while (index < edits.Count)
        {
            if (edits[index].Kind == EditKind.Equal)
            {
                ordered.Add(edits[index]);

                index++;

                continue;
            }

            var runEnd
                = index;

            var removed
                = 0;

            while (runEnd < edits.Count
                && edits[runEnd].Kind != EditKind.Equal)
            {
                if (edits[runEnd].Kind == EditKind.Delete)
                {
                    removed++;
                }

                runEnd++;
            }

            // The run's first edit stands where the run starts in both texts.
            var firstNew
                = edits[index].NewIndex;

            var firstOld
                = edits[index].OldIndex;

            for (var i = 0;
                 i < removed;
                 i++)
            {
                ordered.Add(
                    new Edit(
                        EditKind.Delete,
                        firstNew,
                        firstOld + i));
            }

            for (var i = 0;
                 i
                     < runEnd
                         - index
                         - removed;
                 i++)
            {
                ordered.Add(
                    new Edit(
                        EditKind.Insert,
                        firstNew + i,
                        firstOld + removed));
            }

            index
                = runEnd;
        }

        return ordered;
    }

    /// <summary>
    /// A file's name in its diff, which git writes from the folder it runs in and with forward
    /// slashes: <paramref name="path"/> from <paramref name="workingDirectory"/>, or, for a
    /// file outside that folder, its full path without the root.
    /// </summary>
    public static string LabelFor(
        string path,
        string workingDirectory)
    {
        var fullPath
            = Path.GetFullPath(
                path,
                workingDirectory);

        var relativePath
            = Path.GetRelativePath(
                workingDirectory,
                fullPath);

        var isOutside
            = Path.IsPathRooted(relativePath)
            || relativePath == ".."
            || relativePath.StartsWith(
                $"..{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal);

        var label
            = isOutside
            ? fullPath[
                (Path.GetPathRoot(fullPath)?.Length
                    ?? 0)..]
            : relativePath;

        return label.Replace(
            Path.DirectorySeparatorChar,
            '/');
    }

    /// <summary>
    /// The header and the first <paramref name="maxLines"/> lines of the hunks, each line
    /// ended. When lines are left out, a last line says how many, and which limit cut them:
    /// the file's, or the run's when <paramref name="isRunLimit"/>.
    /// </summary>
    public string Render(
        bool isRunLimit,
        int maxLines)
    {
        StringBuilder text
            = new();

        AppendDiffLine(
            text,
            $"diff --git a/{_label} b/{_label}");

        AppendDiffLine(
            text,
            $"--- a/{_label}");

        AppendDiffLine(
            text,
            $"+++ b/{_label}");

        if (_hunkLines.Count == 0)
        {
            // The texts are the same and the file still counts as changed: its
            // `.editorconfig` asks for the byte order mark it does not have.
            AppendDiffLine(
                text,
                "csf: no line changes; the file would get its byte order mark");

            return text.ToString();
        }

        var shown
            = Math.Min(
                _hunkLines.Count,
                maxLines);

        for (var i = 0;
             i < shown;
             i++)
        {
            AppendDiffLine(
                text,
                _hunkLines[i]);
        }

        if (shown < _hunkLines.Count)
        {
            AppendDiffLine(
                text,
                CutNotice(
                    isRunLimit,
                    _hunkLines.Count - shown));
        }

        return text.ToString();
    }

    // A line feed on every system: git does not take a patch for an LF file whose lines end
    // in CRLF, which is what StringBuilder.AppendLine writes on Windows.
    private static void AppendDiffLine(
        StringBuilder text,
        string line)
        => text
            .Append(line)
            .Append('\n');

    private static string CutNotice(
        bool isRunLimit,
        int leftOut)
    {
        var limit
            = isRunLimit
            ? $"at most {DiffBudget.MaxLinesPerRun} lines per run"
            : $"at most {MaxLinesPerFile} lines per file";

        return leftOut == 1
            ? $"csf: diff cut here; 1 more line is not shown ({limit})"
            : $"csf: diff cut here; {leftOut} more lines are not shown ({limit})";
    }

    // One step of the diff. NewIndex and OldIndex are where the step stands in each text: the
    // line itself on the side that has it, and the line the other side is at.
    private readonly record struct Edit(
        EditKind Kind,
        int NewIndex,
        int OldIndex);

    private enum EditKind
    {
        Delete,
        Equal,
        Insert,
    }
}
