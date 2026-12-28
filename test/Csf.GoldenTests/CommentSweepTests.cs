using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Csf.Cli;
using Xunit;
using Xunit.Abstractions;

namespace Csf.GoldenTests;

/// <summary>
/// The comment-placement sweep: one comment is written into every gap between two tokens of
/// every golden case's <c>input.cs</c> (as <c>/* c */</c>, as <c>// c</c> with the rest of the
/// line moved down, as <c>// c</c> on a line of its own, and as a directive), and csf must
/// format each such text, keep the comment exactly once, and leave its own output alone on a
/// second pass. No placement is refused: a refusal of code that compiles is a defect.
/// </summary>
/// <remarks>
/// <para>
/// Every placement is some 150,000 texts and takes minutes, so a plain test run judges a
/// fixed sample (<see cref="CommentSweep.IsInSample"/>) and the scheduled workflow
/// <c>comment-sweep.yml</c> runs them all, with <c>CSF_COMMENT_SWEEP=full</c>.
/// </para>
/// <para>
/// <c>CSF_COMMENT_SWEEP_CASES=name,name</c> sweeps those cases only.
/// <c>CSF_COMMENT_SWEEP_REPORT=file</c> writes every judged placement and its outcome to
/// that file, tab-separated.
/// </para>
/// <para>
/// The texts are formatted as the CLI formats a file in no project
/// (<see cref="FormatRunner"/>, bound against the BCL), a case with a <c>Case.csproj</c>
/// included: the sweep is about where a comment may stand, not about the reorders.
/// </para>
/// </remarks>
public sealed class CommentSweepTests
{
    private const string CasesVariable
        = "CSF_COMMENT_SWEEP_CASES";

    private const int MostProblemsShown
        = 25;

    private const string ReportVariable
        = "CSF_COMMENT_SWEEP_REPORT";

    // A plain run shares the machine with the suite's timing tests: it takes four threads.
    private const int SampleThreads
        = 4;

    private const string ScopeVariable
        = "CSF_COMMENT_SWEEP";

    private readonly ITestOutputHelper _output;

    public CommentSweepTests(
        ITestOutputHelper output)
    {
        _output
            = output;
    }

    [Fact]
    public async Task EveryPlacementFormats()
    {
        var full
            = Environment.GetEnvironmentVariable(ScopeVariable)
            == "full";

        var cases
            = CasesToSweep();

        var clock
            = Stopwatch.StartNew();

        var results
            = await SweepAsync(
                cases,
                full);

        _output.WriteLine(
            $"{(full ? "every placement" : "the sample")}: {results.Count} placements judged in {clock.Elapsed.TotalSeconds:F0} s, {results.Count(result => result.Verdict.Outcome == SweepOutcome.Refused)} refused");

        if (Environment.GetEnvironmentVariable(ReportVariable) is
            {
                Length: > 0,
            } report)
        {
            await File.WriteAllLinesAsync(
                report,
                results.Select(ReportLine),
                Encoding.UTF8);
        }

        var problems
            = CommentSweep.Problems(results);

        Assert.True(
            problems.Count == 0,
            $"""
                {problems.Count} placements are not formatted (the first {Math.Min(problems.Count, MostProblemsShown)}):
                {string.Join('\n', problems.Take(MostProblemsShown))}
                """);
    }

    // The cases to sweep: every golden case, or those CSF_COMMENT_SWEEP_CASES names.
    private static IReadOnlyList<string> CasesToSweep()
    {
        var all
            = GoldenTestRunner.EnumerateCases()
                .Select(row => (string)row[0])
                .Where(
                    name => File.Exists(
                        Path.Combine(
                            AppContext.BaseDirectory,
                            "Cases",
                            name,
                            "input.cs")))
                .Order(StringComparer.Ordinal)
                .ToList();

        if (Environment.GetEnvironmentVariable(CasesVariable) is not
        {
            Length: > 0,
        } named)
        {
            return all;
        }

        var wanted
            = named.Split(
                ',',
                StringSplitOptions.RemoveEmptyEntries
                    | StringSplitOptions.TrimEntries);

        Assert.True(
            wanted.All(all.Contains),
            $"{CasesVariable} names a case that is not there: {string.Join(", ", wanted.Except(all))}");

        return wanted;
    }

    private static async Task<IReadOnlyList<SweepResult>> SweepAsync(
        IReadOnlyList<string> cases,
        bool full)
    {
        List<(string Case, SweepPlacement Placement)> placements
            = [];

        foreach (var caseName in cases)
        {
            var source
                = await File.ReadAllTextAsync(
                    Path.Combine(
                        AppContext.BaseDirectory,
                        "Cases",
                        caseName,
                        "input.cs"));

            placements.AddRange(
                CommentSweep.PlacementsIn(
                    (comment,
                     endsItsLine,
                     gap) => full
                         || CommentSweep.IsInSample(
                             caseName,
                             comment,
                             endsItsLine,
                             gap),
                    source)
                    .Select(
                        placement => (caseName,
                                      placement)));
        }

        ConcurrentBag<SweepResult> results
            = [];

        await Parallel.ForEachAsync(
            placements,
            new ParallelOptions
            {
                MaxDegreeOfParallelism
                    = full
                    ? Environment.ProcessorCount
                    : Math.Min(
                        SampleThreads,
                        Environment.ProcessorCount),
            },
            (item,
             _) =>
            {
                results.Add(
                    new SweepResult(
                        item.Case,
                        item.Placement,
                        CommentSweep.Judge(
                            Format,
                            item.Placement)));

                return ValueTask.CompletedTask;
            });

        return results
            .OrderBy(
                result => result.Case,
                StringComparer.Ordinal)
            .ThenBy(
                result => result
                    .Placement
                    .Gap)
            .ThenBy(
                result => result
                    .Placement
                    .Comment)
            .ToList();
    }

    private static SweepAttempt Format(
        string text)
    {
        // The path is never read or written: the text stands in for the file.
        var result
            = new FormatRunner()
                .FormatAsync(
                    captureText: true,
                    checkOnly: false,
                    path: Path.Combine(
                        Path.GetTempPath(),
                        "csf-comment-sweep",
                        "Case.cs"),
                    sourceText: text,
                    useWorkspace: false)
                .GetAwaiter()
                .GetResult();

        return result.Status == FormatStatus.Errored
            ? new SweepAttempt(
                result.ErrorMessage ?? "refused",
                text)
            : new SweepAttempt(
                null,
                result.FormattedText ?? text);
    }

    private static string ReportLine(
        SweepResult result)
        => string.Join(
            '\t',
            result.Case,
            result
                .Placement
                .Comment
                .ToString()
                .ToLowerInvariant(),
            result
                .Placement
                .Gap,
            result
                .Placement
                .Line,
            result
                .Placement
                .EndsItsLine
                ? "end"
                : "mid",
            result
                .Verdict
                .Outcome,
            result
                .Placement
                .Context,
            result
                .Verdict
                .Detail
                .ReplaceLineEndings(" "));
}
