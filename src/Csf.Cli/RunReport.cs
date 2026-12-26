using Csf.Workspace;

namespace Csf.Cli;

/// <summary>
/// What one run says and counts: a line for every file it formats, refuses or warns about,
/// the callers it rewrites, its last line and its exit code. Under <paramref name="diff"/> the
/// lines a file would change follow its line. <paramref name="source"/> is the text of a run
/// over standard input, whose standard output is the formatted text and nothing else. Files
/// are formatted side by side, so <see cref="FileAsync"/> may run on several threads at once.
/// </summary>
internal sealed class RunReport(
    bool checkOnly,
    bool diff,
    ShownPaths shownPaths,
    string? source)
{
    private int _changedCount;

    // The lines `--check --diff` may print over the whole run; null when no diff is asked.
    private readonly DiffBudget? _diffBudget
        = diff
        ? new DiffBudget()
        : null;

    private int _erroredCount;

    private string ActionVerb
        => checkOnly
        ? "would format"
        : "formatted";

    /// <summary>
    /// The run's exit code: 2 when a file errored, 1 when a check found a file that would
    /// change, else 0.
    /// </summary>
    public int ExitCode
    {
        get
        {
            if (_erroredCount > 0)
            {
                return 2;
            }

            return checkOnly
                && _changedCount > 0
                ? 1
                : 0;
        }
    }

    /// <summary>
    /// Whether <see cref="FileAsync"/> needs a file's texts: a diff is made from the two, and
    /// a run over standard input prints the new one.
    /// </summary>
    public bool NeedsTexts
        => source is not null || _diffBudget is not null;

    /// <summary>
    /// Counts a caller outside the files given, which the parameter reorder rewrote (or, in a
    /// check, would rewrite) to <paramref name="text"/>, and says so.
    /// </summary>
    public async Task CallerAsync(
        string path,
        string text)
    {
        _changedCount++;

        var shownPath
            = shownPaths.Of(path);

        if (!checkOnly)
        {
            Console.WriteLine($"rewrote caller: {shownPath}");

            return;
        }

        await Console.Error
            .WriteLineAsync($"would rewrite caller: {shownPath}");

        if (_diffBudget is not null)
        {
            Console.Out
                .Write(
                    await CallerDiffAsync(
                        _diffBudget,
                        path,
                        shownPath,
                        text));
        }
    }

    // What `--check --diff` prints for a caller outside the files given: the lines between the
    // file as it is and the text the reorder would write. The caller was not formatted, so
    // its text is read here; a file that cannot be read any more gets a warning and no diff.
    // `shownPath` is the path as the run's lines name it.
    internal static async Task<string> CallerDiffAsync(
        DiffBudget diffBudget,
        string path,
        string shownPath,
        string text)
    {
        string onDisk;

        try
        {
            onDisk
                = (await Csf.Io.SourceFileReader.ReadAsync(
                    path,
                    CancellationToken.None))
                    .Text;
        }
        catch (Exception exception)
        {
            await Console.Error
                .WriteLineAsync(
                    $"warning: {shownPath}: no diff, the file could not be read: {exception.Message}");

            return "";
        }

        return diffBudget.BlockFor(
            UnifiedDiff.LabelFor(
                path,
                Directory.GetCurrentDirectory()),
            text,
            onDisk);
    }

    /// <summary>Says how many diffs were left out and, last, what the run did.</summary>
    public void Close()
    {
        if (_diffBudget?.ClosingNotice() is { } closingNotice)
        {
            Console.WriteLine(closingNotice);
        }

        // A run over standard input is a filter: its standard output is the text, and it has
        // one file.
        if (source is null
            && RunSummary.Line(
                _changedCount,
                checkOnly,
                _erroredCount) is { } summary)
        {
            Console.WriteLine(summary);
        }
    }

    /// <summary>Counts a file and says what became of it.</summary>
    public async Task FileAsync(
        FormatResult result)
    {
        switch (result.Status)
        {
            case FormatStatus.Changed:
            {
                Interlocked.Increment(ref _changedCount);

                await ChangedAsync(result);

                break;
            }
            case FormatStatus.Errored:
            {
                Interlocked.Increment(ref _erroredCount);

                await ErroredAsync(result);

                break;
            }
            case FormatStatus.NoChange:
            {
                await UnchangedAsync(result);

                break;
            }
        }

        // Warnings are said for every file that did not error, reformatted or not.
        await WarningsAsync(result);
    }

    private async Task ChangedAsync(
        FormatResult result)
    {
        if (source is not null)
        {
            if (!checkOnly)
            {
                await Console.Out
                    .WriteAsync(result.FormattedText);
            }
            else if (_diffBudget is not null)
            {
                // A check of standard input prints nothing else, so the diff stands alone.
                Console.Out
                    .Write(
                        DiffOf(
                            _diffBudget,
                            result));
            }

            return;
        }

        if (_diffBudget is null)
        {
            Console.WriteLine($"{ActionVerb}: {shownPaths.Of(result.Path)}");

            return;
        }

        // The file's line and its diff in one write: files are checked side by side, and the
        // lines of two of them must not mix.
        Console.Out
            .Write(
                $"{ActionVerb}: {shownPaths.Of(result.Path)}{Environment.NewLine}{DiffOf(
                    _diffBudget,
                    result)}");
    }

    // What `--check --diff` prints for a file that would change: the lines that differ
    // between the text read and the text csf would write, or nothing when the run has printed
    // its share of diff lines.
    private static string DiffOf(
        DiffBudget diffBudget,
        FormatResult result)
        => diffBudget.BlockFor(
            UnifiedDiff.LabelFor(
                result.Path,
                Directory.GetCurrentDirectory()),
            result.FormattedText ?? "",
            result.OriginalText ?? "");

    // `error: <path>:<line>:<column>: <what>`, with the line and the column when the error has
    // a place in the file; the path stands once.
    private Task ErroredAsync(
        FormatResult result)
    {
        var place
            = (result.ErrorLine,
               result.ErrorColumn) switch
            {
                ({ } line,
                 { } column) => $":{line}:{column}",
                ({ } line,
                 null) => $":{line}",
                _ => "",
            };

        return Console.Error
            .WriteLineAsync(
                $"error: {shownPaths.Of(result.Path)}{place}: {result.ErrorMessage}");
    }

    // An editor takes stdout as the buffer whatever csf found, so an unchanged input goes
    // back too; a file left alone (a skip marker, generated code) has no formatted text, and
    // the input stands for it.
    private async Task UnchangedAsync(
        FormatResult result)
    {
        if (source is null || checkOnly)
        {
            return;
        }

        await Console.Out
            .WriteAsync(
                result.FormattedText ?? source);
    }

    // Warnings go to stderr, like errors, so stdout stays the formatter's output alone.
    private async Task WarningsAsync(
        FormatResult result)
    {
        foreach (string warning in result.Warnings)
        {
            await Console.Error
                .WriteLineAsync(
                    $"warning: {shownPaths.Of(result.Path)}: {warning}");
        }
    }

    /// <summary>
    /// Says the calls in inactive <c>#if</c> code the parameter reorder could not rewrite,
    /// which the pre-pass found: once a run, before any file's line.
    /// </summary>
    public void InactiveCodeWarnings(
        IReadOnlyList<InactiveCodeWarning>? inactiveCodeWarnings)
    {
        foreach (var warning in inactiveCodeWarnings ?? [])
        {
            Console.Error
                .WriteLine(
                    $"warning: {shownPaths.Of(warning.Path)}:{warning.Line}: {warning.Message}");
        }
    }
}
