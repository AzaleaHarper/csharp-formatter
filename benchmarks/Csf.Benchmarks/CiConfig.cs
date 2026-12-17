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
/// The columns, exporters and diagnosers both the CI and the local config report, so
/// their reports compare. Beyond BenchmarkDotNet's default Mean / Error / StdDev it adds
/// StdErr, Median, Min, Max and the P80 / P95 percentiles, for the spread of the
/// measurements, not only their centre.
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

        // RPlotExporter always writes the raw per-iteration measurements
        // (`*-measurements.csv`) and renders density plots from them when R is on PATH.
        // CsvMeasurementsExporter is not added: RPlotExporter pulls it in, and registering
        // it again triggers a config warning.
        AddExporter(
            RPlotExporter.Default);

        AddLogger(
            ConsoleLogger.Default);

        // Every measurement here sits in the millisecond range; left to its per-column
        // auto-scaling, BenchmarkDotNet picks microseconds and prints `142,185.7 us`.
        WithSummaryStyle(
            SummaryStyle.Default
                .WithTimeUnit(
                    TimeUnit.Millisecond));
    }
}

/// <summary>
/// The config for <c>--ci</c>: a full run takes many minutes, and CI wants a regression
/// signal in a couple. <see cref="Job.ShortRun"/> still runs enough iterations for the
/// spread columns, just wider than a full run's.
/// </summary>
internal sealed class CiConfig
    : BenchmarkConfigBase
{
    public CiConfig()
    {
        AddJob(
            Job.ShortRun);

        WithOptions(
            ConfigOptions.DisableLogFile);
    }
}

/// <summary>
/// The config without <c>--ci</c>, where statistical quality matters more than time:
/// <see cref="Job.Default"/>'s adaptive warmup and iteration count keep StdDev / StdErr
/// tight and the percentiles and density plots meaningful.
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
