using BenchmarkDotNet.Running;

namespace Csf.Benchmarks;

internal static class Program
{
    public static void Main(string[] args)
        => BenchmarkRunner.Run(typeof(Program).Assembly, args: args);
}
