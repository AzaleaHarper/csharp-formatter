using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Exporters;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Loggers;

namespace Csf.Benchmarks;

/// <summary>
/// A deliberately fast BenchmarkDotNet configuration for CI runs. A full default run
/// launches a fresh process per benchmark with a long warmup/iteration count and takes
/// many minutes; CI wants a regression-awareness signal in a couple of minutes, not a
/// publication-grade measurement. <see cref="Job.ShortRun"/> trims warmup and iteration
/// counts hard, and <see cref="MarkdownExporter.GitHub"/> emits a job-summary-friendly
/// table. Selected from <c>Program.cs</c> when the process is passed <c>--ci</c>.
/// </summary>
internal sealed class CiConfig : ManualConfig
{
    public CiConfig()
    {
        AddJob(Job.ShortRun);
        AddDiagnoser(MemoryDiagnoser.Default);
        AddExporter(MarkdownExporter.GitHub);
        AddLogger(ConsoleLogger.Default);
        AddColumnProvider(DefaultColumnProviders.Instance);

        // CI hosts are noisy shared runners; tolerate the wider variance rather than
        // failing the run with "the result is unstable" warnings-as-errors.
        WithOptions(ConfigOptions.DisableLogFile);
    }
}
