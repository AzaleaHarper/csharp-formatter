using System.Collections.Concurrent;
using System.Diagnostics;
using Csf.Cli;
using Xunit;
using Xunit.Abstractions;

namespace Csf.CorpusTests;

/// <summary>
/// Smoke test that runs the formatter over every <c>.cs</c> file in a corpus
/// directory (default: <c>~/projects/id/src/</c>) and reports a pass rate.
/// Spec § 8 round-trip safety net is exercised end-to-end across thousands of
/// real-world files. Plan 2 / Task 24.
/// </summary>
/// <remarks>
/// Opt-in via the <c>CSF_RUN_CORPUS=1</c> environment variable — CI hosts that
/// don't have the corpus available skip silently. Override the corpus root with
/// <c>CSF_CORPUS_ROOT</c>; defaults to <c>$HOME/projects/id/src</c>.
/// <para>
/// Acceptance per the plan: ≥ 95% of files format without error (no parse
/// errors, no round-trip failures) and the full corpus completes in &lt; 30 s
/// on a warm cache. Failing files are catalogued in the test output so they
/// become candidate goldens for Plan 3.
/// </para>
/// </remarks>
public class CorpusTests
{
    // Plan 4 Phase A closed every fixable corpus failure: the formatter now
    // formats 4289/4289 (100%) on ~/projects/id. The 95% bar is kept as a
    // coarse regression floor; the exact exit gate is the zero-error assertion
    // below (every Errored file is a regression — see FormatsCorpusAtAcceptanceRate).
    private const double MinimumPassRate = 0.95;

    private const int PerformanceBudgetSeconds = 30;

    private readonly ITestOutputHelper _output;

    public CorpusTests(
        ITestOutputHelper output)
        => _output = output;

    [Fact]
    public async Task FormatsCorpusAtAcceptanceRate()
    {
        if (!IsOptedIn())
        {
            _output
                .WriteLine(
                    "CSF_RUN_CORPUS != 1 — skipping (opt-in only).");

            return;
        }

        var corpusRoot = ResolveCorpusRoot();

        if (!Directory.Exists(
            corpusRoot))
        {
            _output
                .WriteLine(
                    $"corpus root missing: {corpusRoot} — skipping.");

            return;
        }

        var files = DiscoverFiles(
            corpusRoot);

        _output
            .WriteLine(
                $"corpus root: {corpusRoot}");

        _output
            .WriteLine(
                $"file count: {files
                .Count}");

        var stopwatch = Stopwatch.StartNew();

        var result = await FormatAllAsync(
            files);

        stopwatch
            .Stop();

        var passRate = (double)result.Passed / files.Count;

        _output
            .WriteLine(
                $"passed: {result
                .Passed}/{files
                .Count} ({passRate:P1})");

        _output
            .WriteLine(
                $"failed: {result
                .Failed
                .Count}");

        _output
            .WriteLine(
                $"elapsed: {stopwatch
                .Elapsed
                .TotalSeconds:F1} s");

        for (
            var failureIndex = 0;
            failureIndex < Math.Min(20, result.Failed.Count);
            failureIndex++)
        {
            var failure = result
                .Failed[failureIndex];

            _output
                .WriteLine(
                    $"  - {failure
                    .Path}: {failure
                    .Reason}");
        }

        Assert.True(
            passRate >= MinimumPassRate,
            $"pass rate {passRate:P1} below threshold {MinimumPassRate:P0}; " + $"first failure: {(result.Failed.Count > 0 ? result.Failed[0].Reason : """none""")}");

        // Plan 4 exit gate — zero tolerance. Phase A closed every fixable corpus
        // failure and the Roslyn 4.14 bump (#92) fixed the last invalid-input
        // file, so the corpus formats 4289/4289. Any Errored file is therefore a
        // regression: fix the formatter, or consciously amend this test — never
        // let it drift silently.
        Assert.Empty(
            result
                .Failed);

        Assert.True(
            stopwatch.Elapsed.TotalSeconds < PerformanceBudgetSeconds,
            $"corpus took {stopwatch.Elapsed.TotalSeconds:F1} s; budget is " + $"{PerformanceBudgetSeconds} s");
    }

    private static bool IsOptedIn()
        => Environment.GetEnvironmentVariable("CSF_RUN_CORPUS") == "1";

    private static string ResolveCorpusRoot()
    {
        var overrideRoot = Environment.GetEnvironmentVariable(
            "CSF_CORPUS_ROOT");

        if (!string.IsNullOrEmpty(
            overrideRoot))
        {
            return overrideRoot;
        }

        var home
            = Environment.GetEnvironmentVariable(
                "HOME")
                ?? Environment.GetEnvironmentVariable("USERPROFILE") ?? "";

        // The corpus sits beside this repo under ~/nas/projects; fall back to the
        // plain ~/projects layout for hosts without the nas mount.
        var nasRoot = Path.Combine(
            home,
            "nas",
            "projects",
            "id",
            "src");

        return Directory.Exists(
            nasRoot)
            ? nasRoot
            : Path.Combine(
                home,
                "projects",
                "id",
                "src");
    }

    private static IReadOnlyList<string> DiscoverFiles(
        string root)
        // Skip `bin/` and `obj/` so generated assembly artefacts don't dominate the
        // result. Skip `*.g.cs` / `*.designer.cs` — generated code is out of scope.
        => [..Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).Where(IsSourceFile)];

    private static async Task<CorpusResult> FormatAllAsync(
        IReadOnlyList<string> files)
    {
        var formatRunner = new FormatRunner();

        var passed = 0;

        // Written from multiple threads — the formatter is thread-safe (the shared
        // base compilation in SemanticModelProvider is immutable), so the corpus
        // run mirrors the CLI's parallel formatting loop in Csf.Cli/Program.cs.
        var failed = new ConcurrentBag<CorpusFailure>();

        await Parallel.ForEachAsync(
            files,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = Environment.ProcessorCount
            },
            async (path, ct) =>
                {
                    var tempPath = Path.Combine(
                        Path.GetTempPath(),
                        $"csf-corpus-{Guid.NewGuid():N}.cs");

                    try
                    {
                        File.Copy(
                            path,
                            tempPath,
                            overwrite: true);

                        var result = await formatRunner
                            .FormatAsync(
                                cancellationToken: ct,
                                checkOnly: false,
                                path: tempPath);

                        if (result.Status == FormatStatus.Errored)
                        {
                            failed
                                .Add(
                                    new CorpusFailure(
                                    path,
                                    result.ErrorMessage ?? """unknown"""));

                            return;
                        }

                        Interlocked.Increment(
                            ref passed);
                    }
                    catch (Exception ex)
                    {
                        failed
                            .Add(
                                new CorpusFailure(
                                path,
                                $"exception: {ex
                                    .GetType()
                                    .Name}: {ex
                                    .Message}"));
                    }
                    finally
                    {
                        if (File.Exists(tempPath))
                        {
                            File.Delete(
                                tempPath);
                        }
                    }
                });

        return new CorpusResult(
            passed,
            [
                ..failed]);
    }

    private static bool IsSourceFile(
        string path)
    {
        if (path.Contains("/bin/", StringComparison.Ordinal)
            || path.Contains("""/obj/""", StringComparison.Ordinal))
        {
            return false;
        }

        if (path.EndsWith(".g.cs", StringComparison.Ordinal)
            || path.EndsWith(""".designer.cs""", StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }

    private sealed record CorpusFailure(
        string Path,
        string Reason);

    private sealed record CorpusResult(
        int Passed,
        IReadOnlyList<CorpusFailure> Failed);
}
