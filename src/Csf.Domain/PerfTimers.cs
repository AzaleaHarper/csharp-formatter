using System.Collections.Concurrent;
using System.Diagnostics;

namespace Csf.Domain;

/// <summary>
/// The phases the per-file format pipeline is broken into for <see cref="PerfTimers"/>. The order
/// is the pipeline flow order (it is also the report order); it is a display contract, not a wire
/// contract, but — like any enum — do not renumber shipped members.
/// </summary>
public enum PerfPhase
{
    // FormatRunner.FormatOnce seams.
    Parse,
    BindPrimary,
    Rewrite,
    BindRender,
    Build,
    Render,
    RoundTrip,
    // CSharpDocBuilder.Rewrite sub-stages (nested inside Rewrite above).
    Split,
    SemanticPipeline,
    SyntacticPipeline,
    Settle,
    Newspaper,
}

/// <summary>
/// Opt-in, near-zero-overhead profiling of the per-file format pipeline, for benchmarking where
/// time goes. Enabled by the <c>CSF_FINE_TIMINGS=1</c> environment variable; OFF by default, where
/// every method is a single predicted branch (no timestamp read, no Interlocked) so the hot path is
/// unaffected. Complements the top-level <c>CSF_PHASE_TIMINGS</c> phase breakdown.
/// </summary>
/// <remarks>
/// Accumulates CPU-ticks per <see cref="PerfPhase"/> and per semantic-rule id, summed across the
/// parallel per-file loop — so the totals exceed wall time; the RATIOS are the signal. Usage at a
/// call site: <c>var ts = PerfTimers.Now(); /* work */ PerfTimers.Add(PerfPhase.X, ts);</c>. When
/// disabled, <see cref="Now"/> returns 0 and <see cref="Add"/>/<see cref="AddRule"/> no-op, so the
/// surrounding work runs untimed at full speed. <see cref="Report"/> emits the breakdown once at the
/// end of a run.
/// </remarks>
public static class PerfTimers
{
    private static readonly long[] PhaseTicks
        = new long[Enum.GetValues<PerfPhase>().Length];

    private static readonly ConcurrentDictionary<string, long> RuleTicks
        = new(
            StringComparer.Ordinal);

    private static volatile bool _enabled
        = EnvironmentSaysOn();

    /// <summary>
    /// Whether fine-grained timing is on (<c>CSF_FINE_TIMINGS=1</c>): as the environment was when
    /// the current run began (the run reads it again through <see cref="BeginRun"/>, so a run
    /// the daemon serves goes by its own client's), or at the start of the process outside a run.
    /// When false every other member is a no-op.
    /// </summary>
    public static bool Enabled
        => _enabled;

    /// <summary>Accumulates the elapsed ticks since <paramref name="startTimestamp"/> onto <paramref name="phase"/>.</summary>
    public static void Add(
        PerfPhase phase,
        long startTimestamp)
    {
        if (!Enabled)
        {
            return;
        }

        Interlocked
            .Add(
                ref PhaseTicks[(int)phase],
                Stopwatch.GetTimestamp() - startTimestamp);
    }

    /// <summary>Accumulates the elapsed ticks since <paramref name="startTimestamp"/> onto a semantic-rule id.</summary>
    public static void AddRule(
        string ruleId,
        long startTimestamp)
    {
        if (!Enabled)
        {
            return;
        }

        var elapsed
            = Stopwatch.GetTimestamp() - startTimestamp;

        RuleTicks
            .AddOrUpdate(
                ruleId,
                elapsed,
                (_, existing) => existing + elapsed);
    }

    /// <summary>
    /// Reads <c>CSF_FINE_TIMINGS</c> again and forgets every phase's and rule's ticks, for the
    /// run that begins: its report then covers that run, not every run since the process
    /// started. The runs of one process are served one at a time, so the value is the current
    /// run's.
    /// </summary>
    public static void BeginRun()
    {
        _enabled
            = EnvironmentSaysOn();

        for (
            var phase = 0;
            phase < PhaseTicks.Length;
            phase++)
        {
            Interlocked
                .Exchange(
                    ref PhaseTicks[phase],
                    0L);
        }

        RuleTicks
            .Clear();
    }

    /// <summary>
    /// A timestamp to pass to <see cref="Add"/>/<see cref="AddRule"/>, or 0 when timing is off (so
    /// the surrounding work is not measured and pays nothing).
    /// </summary>
    public static long Now()
        => Enabled
            ? Stopwatch.GetTimestamp()
            : 0L;

    private static bool EnvironmentSaysOn()
        => string
            .Equals(
                Environment
                    .GetEnvironmentVariable(
                        "CSF_FINE_TIMINGS"),
                "1",
                StringComparison.Ordinal);

    /// <summary>
    /// Writes the accumulated breakdown to <paramref name="writer"/> (the per-file seams, the
    /// CSharpDocBuilder.Rewrite sub-stages, and each semantic rule by descending cost). A no-op when
    /// timing is off. Times are CPU-seconds summed across the parallel loop.
    /// </summary>
    public static void Report(
        TextWriter writer)
    {
        if (!Enabled)
        {
            return;
        }

        writer
            .WriteLine(
                $"[perf] parse={Seconds(
                    PerfPhase.Parse)} bindPrimary={Seconds(
                    PerfPhase.BindPrimary)} rewrite={Seconds(
                    PerfPhase.Rewrite)} bindRender={Seconds(
                    PerfPhase.BindRender)} build={Seconds(
                    PerfPhase.Build)} render={Seconds(
                    PerfPhase.Render)} roundtrip={Seconds(
                    PerfPhase.RoundTrip)} (CPU-s, summed across threads)");

        writer
            .WriteLine(
                $"[perf]   rewrite: split={Seconds(
                    PerfPhase.Split)} semanticPipeline={Seconds(
                    PerfPhase.SemanticPipeline)} syntacticPipeline={Seconds(
                    PerfPhase.SyntacticPipeline)} settle={Seconds(
                    PerfPhase.Settle)} newspaper={Seconds(
                    PerfPhase.Newspaper)}");

        foreach (var entry in RuleTicks
            .OrderByDescending(
                entry => entry
                    .Value))
        {
            writer
                .WriteLine(
                    $"[perf-rule]   {entry
                        .Key,-28} {Seconds(
                        entry
                            .Value),7}s");
        }
    }

    private static string Seconds(
        PerfPhase phase)
        => Seconds(
            Interlocked
                .Read(
                    ref PhaseTicks[(int)phase]));

    private static string Seconds(
        long ticks)
        => (ticks / (double)Stopwatch.Frequency)
            .ToString(
                "F1",
                System
                    .Globalization
                    .CultureInfo
                    .InvariantCulture);
}
