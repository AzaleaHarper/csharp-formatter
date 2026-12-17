using BenchmarkDotNet.Running;

namespace Csf.Benchmarks;

internal static class Program
{
    /// <summary>
    /// <c>--ci</c> as the first argument selects <see cref="CiConfig"/>, otherwise
    /// <see cref="LocalConfig"/>; the other arguments go to BenchmarkDotNet (e.g.
    /// <c>--ci --filter *FormatPipeline*</c>).
    /// </summary>
    public static void Main(
        string[] args)
    {
        var assembly
            = typeof(Program).Assembly;

        if (args.Length > 0
            && args[0] == "--ci")
        {
            BenchmarkRunner.Run(
                assembly,
                new CiConfig(),
                args[1..]);

            return;
        }

        BenchmarkRunner.Run(
            assembly,
            new LocalConfig(),
            args);
    }
}
