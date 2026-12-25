using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Csf.Cli;
using Xunit;
using Xunit.Abstractions;

namespace Csf.GoldenTests;

/// <summary>
/// The comment-placement sweep: one comment is written into every gap between two tokens of
/// every golden case's <c>input.cs</c> (as <c>/* c */</c>, and as <c>// c</c> with the rest
/// of the line moved down), and csf must format each such text, keep the comment exactly
/// once, and leave its own output alone on a second pass. csf never loses a comment: where
/// its layout would, its round-trip check refuses the file. Those placements are the list
/// in <c>comment-sweep-known-refusals.txt</c>, which may only shrink: a refusal that is not
/// listed fails, and so does a listed placement that formats.
/// </summary>
/// <remarks>
/// <para>
/// Every placement is some 74,000 texts and takes minutes, so a plain test run judges a
/// fixed sample (<see cref="CommentSweep.IsInSample"/>) and the scheduled workflow
/// <c>comment-sweep.yml</c> runs them all, with <c>CSF_COMMENT_SWEEP=full</c>.
/// </para>
/// <para>
/// <c>CSF_COMMENT_SWEEP_UPDATE=shrink</c> (with the full sweep) takes the entries that no
/// longer refuse out of the list in the repository; <c>grow</c> also adds the refusals that
/// are not listed, which is for a new golden case alone. Either run then fails, naming what
/// it rewrote, so a run that rewrites the list never passes.
/// <c>CSF_COMMENT_SWEEP_CASES=name,name</c> sweeps those cases only and leaves the other
/// cases' entries as they are: a new case's refusals are listed in seconds.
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

    private const string UpdateVariable
        = "CSF_COMMENT_SWEEP_UPDATE";

    private readonly ITestOutputHelper _output;

    public CommentSweepTests(
        ITestOutputHelper output)
    {
        _output
            = output;
    }

    private static string BuiltListPath
        => Path.Combine(
            AppContext.BaseDirectory,
            CommentSweepKnownRefusals.FileName);

    private static string RepositoryListPath
        => Path.GetFullPath(
            Path.Combine(
                AppContext.BaseDirectory,
                "..",
                "..",
                "..",
                CommentSweepKnownRefusals.FileName));

    [Fact]
    public async Task EveryPlacementFormatsOrIsAKnownRefusal()
    {
        var full
            = Environment.GetEnvironmentVariable(ScopeVariable)
            == "full";

        var update
            = Environment.GetEnvironmentVariable(UpdateVariable);

        Assert.True(
            update is null
                or "shrink"
                or "grow",
            $"{UpdateVariable} is 'shrink' or 'grow', not '{update}'");

        Assert.True(
            update is null || full,
            $"{UpdateVariable} needs every placement: set {ScopeVariable}=full");

        var known
            = CommentSweepKnownRefusals.Parse(
                await File.ReadAllTextAsync(BuiltListPath));

        var cases
            = CasesToSweep();

        var clock
            = Stopwatch.StartNew();

        var results
            = await SweepAsync(
                cases,
                full);

        _output.WriteLine(
            $"{(full ? "every placement" : "the sample")}: {results.Count} placements judged in {clock.Elapsed.TotalSeconds:F0} s, {results.Count(result => result.Verdict.Outcome == SweepOutcome.Refused)} refused, {known.Count} on the list");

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

        // Against the whole list, so that an entry of a case that is gone is found; a run
        // over named cases answers for those cases' entries alone.
        var problems
            = CommentSweep.Problems(
                full,
                Environment.GetEnvironmentVariable(CasesVariable) is
                {
                    Length: > 0,
                }
                    ? known.OfCases(cases)
                    : known,
                results);

        if (update is not null)
        {
            Assert.Fail(
                await RewriteListAsync(
                    cases: cases,
                    grow: update == "grow",
                    known: known,
                    results: results));
        }

        Assert.True(
            problems.Count == 0,
            $"""
                {problems.Count} placements are not as {CommentSweepKnownRefusals.FileName} says (the first {Math.Min(problems.Count, MostProblemsShown)}):
                {string.Join('\n', problems.Take(MostProblemsShown))}

                A refusal that is not on the list, in a case that was there before: csf formatted that comment and now cannot. Fix the layout.
                A new golden case: list its refusals with
                  {ScopeVariable}=full {CasesVariable}=<case> {UpdateVariable}=grow dotnet test test/Csf.GoldenTests --filter FullyQualifiedName~CommentSweepTests
                A listed placement that formats now: take it off the list with
                  {ScopeVariable}=full {UpdateVariable}=shrink dotnet test test/Csf.GoldenTests --filter FullyQualifiedName~CommentSweepTests
                Either command rewrites the list and fails; build and run the tests again.
                """);
    }

    // The cases to sweep: every golden case, or those CSF_COMMENT_SWEEP_CASES names.
    private static IReadOnlyList<string> CasesToSweep()
    {
        var all
            = GoldenTestRunner.EnumerateCases()
                .Select(row => (string)row[0])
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
                == SweepComment.Block
                ? "block"
                : "line",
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

    // Writes the list in the repository from a full sweep and says what changed; the caller
    // fails with that text.
    private static async Task<string> RewriteListAsync(
        IReadOnlyList<string> cases,
        bool grow,
        CommentSweepKnownRefusals known,
        IReadOnlyList<SweepResult> results)
    {
        var refused
            = results
                .Where(
                    result => result
                        .Verdict
                        .Outcome
                        == SweepOutcome.Refused)
                .Select(
                    result => (result.Case,
                               result
                                   .Placement
                                   .Comment,
                               result
                                   .Placement
                                   .Gap))
                .ToHashSet();

        // An entry of a case this run did not sweep stays as it is.
        var kept
            = known
                .Entries
                .Where(
                    entry => refused.Contains(entry)
                        || !cases.Contains(entry.Case))
                .ToList();

        var added
            = grow
            ? refused
                .Where(
                    entry => !known.Contains(
                        entry.Case,
                        entry.Comment,
                        entry.Gap))
                .ToList()
            : [];

        var rewritten
            = CommentSweepKnownRefusals.Of(
                [
                    ..kept,
                    ..added,
                ]);

        await File.WriteAllTextAsync(
            RepositoryListPath,
            rewritten.Format());

        var notRefusals
            = results.Count(
                result => result
                    .Verdict
                    .Outcome is not (SweepOutcome.Formatted
                    or SweepOutcome.Refused));

        var stillUnlisted
            = refused.Count(
                entry => !rewritten.Contains(
                    entry.Case,
                    entry.Comment,
                    entry.Gap));

        return $"""
            {UpdateVariable}: rewrote {RepositoryListPath}: {known.Count} entries before, {known.Count - kept.Count} taken out, {added.Count} added, {rewritten.Count} now.
            Refusals still not listed: {stillUnlisted}. Placements that lose or copy the comment, break the output or change on a second pass: {notRefusals}.
            Build again and run the sweep without {UpdateVariable}.
            """;
    }
}
