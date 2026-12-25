namespace Csf.Cli;

/// <summary>
/// The lines of diff one <c>csf --check --diff</c> run may still print. Files are checked
/// side by side, so each takes its lines here before it prints them; a file that comes when
/// none are left prints no diff and is counted, for the run's last line.
/// </summary>
internal sealed class DiffBudget
{
    /// <summary>The lines of diff one run prints, over all its files.</summary>
    public const int MaxLinesPerRun
        = 2000;

    private readonly object _gate
        = new();

    private int _filesWithoutDiff;

    private int _linesLeft
        = MaxLinesPerRun;

    /// <summary>
    /// The run's last line when it left the diff of whole files out, saying of how many;
    /// null when every file that would change got its diff, cut or not.
    /// </summary>
    public string? ClosingNotice()
    {
        lock (_gate)
        {
            return _filesWithoutDiff switch
            {
                0 => null,
                1 => $"csf: the diff of 1 more file is not shown (at most {MaxLinesPerRun} lines per run)",
                _ => $"csf: the diffs of {_filesWithoutDiff} more files are not shown (at most {MaxLinesPerRun} lines per run)",
            };
        }
    }

    /// <summary>
    /// What the run prints for a file that goes from <paramref name="oldText"/> to
    /// <paramref name="newText"/>: its diff, cut at the file's limit or at what the run has
    /// left, or nothing when the run has no line left.
    /// </summary>
    public string BlockFor(
        string label,
        string newText,
        string oldText)
    {
        // Once the run's lines are used no diff is made: a check over a repository that was
        // never formatted would make thousands that nobody sees. A file whose text stays as
        // it is has no line to show and still gets its one sentence.
        if (newText != oldText
            && !HasLinesLeft())
        {
            return CountedOut();
        }

        var unifiedDiff
            = UnifiedDiff.Between(
                label,
                newText,
                oldText);

        var wanted
            = Math.Min(
                unifiedDiff.LineCount,
                UnifiedDiff.MaxLinesPerFile);

        var granted
            = Take(wanted);

        // Another file took the last lines in the meantime.
        if (wanted > 0
            && granted == 0)
        {
            return CountedOut();
        }

        return unifiedDiff.Render(
            isRunLimit: granted < wanted,
            maxLines: granted);
    }

    private string CountedOut()
    {
        lock (_gate)
        {
            _filesWithoutDiff++;
        }

        return "";
    }

    private bool HasLinesLeft()
    {
        lock (_gate)
        {
            return _linesLeft > 0;
        }
    }

    // As many of the `wanted` lines as the run still has, taken from what is left.
    private int Take(
        int wanted)
    {
        lock (_gate)
        {
            var granted
                = Math.Min(
                    _linesLeft,
                    wanted);

            _linesLeft
                -= granted;

            return granted;
        }
    }
}
