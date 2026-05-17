using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Exporters;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Reports;
using Perfolizer.Horology;

namespace Csf.Benchmarks;

/// <summary>
/// Shared base configuration for the benchmark suite. It fixes the parts that must
/// be identical regardless of how the suite is launched — the statistical columns
/// reported, the exporters and the diagnosers — so the CI and the local configs
/// differ <i>only</i> in job length.
/// <para>
/// <b>Statistics.</b> The default BenchmarkDotNet summary shows Mean / Error /
/// StdDev only. This config additionally surfaces <see cref="StatisticColumn.StdErr"/>,
/// <see cref="StatisticColumn.Median"/>, <see cref="StatisticColumn.Min"/>,
/// <see cref="StatisticColumn.Max"/> and the P80 / P95 percentiles, so every report
/// carries a proper picture of the measurement distribution and its dispersion.
/// </para>
/// <para>
/// <b>Visualization.</b> <see cref="RPlotExporter"/> auto-renders box + kernel-density
/// plots when R is installed and, as a dependency, always writes the raw per-iteration
/// measurements as <c>*-measurements.csv</c> — the tidy data a violin / density plot is
/// built from. See <c>README.md</c> for how to view them.
/// </para>
/// </summary>
internal abstract class BenchmarkConfigBase
    : ManualConfig
{
    protected BenchmarkConfigBase()
    {
        AddDiagnoser(
            MemoryDiagnoser.Default);

        AddColumnProvider(
            DefaultColumnProviders.Instance);

        AddColumn(
            StatisticColumn.Mean,
            StatisticColumn.StdDev,
            StatisticColumn.StdErr,
            StatisticColumn.Median,
            StatisticColumn.Min,
            StatisticColumn.Max,
            StatisticColumn.P80,
            StatisticColumn.P95);

        // Markdown table for the CI job summary; full HTML for local browsing.
        AddExporter(
            MarkdownExporter.GitHub);

        AddExporter(
            HtmlExporter.Default);

        // Visualization. RPlotExporter renders box + kernel-density plots and, as a
        // dependency, always writes the raw per-iteration measurements as
        // `*-measurements.csv` — the tidy distribution data a violin / density plot
        // is built from. The plot images need R on PATH; when R is absent the CSV is
        // still produced (and the plot step is a harmless no-op). Registering
        // CsvMeasurementsExporter explicitly is redundant — RPlotExporter pulls it in
        // — and triggers a config warning, so it is intentionally NOT added here.
        // Generated plot images and the CSV are gitignored artifacts.
        AddExporter(
            RPlotExporter.Default);

        AddLogger(
            ConsoleLogger.Default);

        // Pin the time columns to milliseconds. The formatter's end-to-end times span
        // ~1.5 ms (small) to ~140 ms (large) and the per-stage breakdown ~0.3 ms (parse)
        // to ~180 ms (semantic) — every measurement sits naturally in ms. Left to its
        // default per-column auto-scaling BenchmarkDotNet picks microseconds, printing
        // unreadable figures like `142,185.7 us`; a fixed ms unit yields `142.2 ms`.
        WithSummaryStyle(
            SummaryStyle
                .Default
                .WithTimeUnit(
                    TimeUnit.Millisecond));
    }
}

/// <summary>
/// Fast configuration for CI runs, selected from <c>Program.cs</c> when the process
/// is passed <c>--ci</c>. A full publication-grade run launches a fresh process per
/// benchmark with a long warmup/iteration count and takes many minutes; CI wants a
/// regression-awareness signal in a couple of minutes. <see cref="Job.ShortRun"/>
/// trims warmup and iteration counts hard while still producing enough iterations
/// for StdDev / StdErr / percentiles to be reported (they are inherited from
/// <see cref="BenchmarkConfigBase"/>) — they are just wider than a full run's.
/// </summary>
internal sealed class CiConfig
    : BenchmarkConfigBase
{
    public CiConfig()
    {
        AddJob(
            Job.ShortRun);

        // CI hosts are noisy shared runners; tolerate the wider variance rather than
        // failing the run with "the result is unstable" warnings-as-errors.
        WithOptions(
            ConfigOptions.DisableLogFile);
    }
}

/// <summary>
/// Fuller default configuration for local runs, where statistical quality matters
/// more than wall-clock speed. <see cref="Job.Default"/> uses BenchmarkDotNet's
/// adaptive warmup and a generous iteration count, so StdDev / StdErr are tight and
/// the percentile columns and the R density plots are meaningful. Used whenever the
/// process is launched without <c>--ci</c>.
/// </summary>
internal sealed class LocalConfig
    : BenchmarkConfigBase
{
    public LocalConfig()
    {
        AddJob(
            Job.Default);
    }
}
