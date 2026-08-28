using BenchmarkDotNet.Running;

namespace Csf.Benchmarks;

internal static class Program
{
    /// <summary>
    /// Runs the benchmark suite. Pass <c>--ci</c> as the first argument to select the
    /// fast <see cref="CiConfig"/> (ShortRun job) used by the CI perf job; any remaining
    /// arguments are forwarded to BenchmarkDotNet as a normal filter (e.g.
    /// <c>--ci --filter *FormatPipeline*</c>). With no <c>--ci</c> flag the fuller
    /// <see cref="LocalConfig"/> (default adaptive job) is used — slower, but with tight
    /// StdDev / StdErr and meaningful percentile columns and density plots. Both configs
    /// report the same statistical columns and the same exporters (see
    /// <see cref="BenchmarkConfigBase"/>).
    /// </summary>
    public static void Main(
        string[] args)
    {
        var assembly
            = typeof(Program)
                .Assembly;

        if (args.Length > 0
            && args[0] == "--ci")
        {
            BenchmarkRunner
                .Run(
                    assembly,
                    new CiConfig(),
                    args[1..]);

            return;
        }

        BenchmarkRunner
            .Run(
                assembly,
                new LocalConfig(),
                args);
    }
}
