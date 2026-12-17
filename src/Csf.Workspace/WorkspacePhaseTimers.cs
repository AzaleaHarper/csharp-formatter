using System.Diagnostics;

namespace Csf.Workspace;

/// <summary>
/// The sub-phases of the whole-set pre-pass that <see cref="WorkspacePhaseTimers"/>
/// accumulates, in report order.
/// </summary>
public enum WorkspacePhase
{
    // Loader work, accumulated inside its parallel loops: sums of per-thread time, so the
    // totals exceed wall clock and the ratios are the signal.
    MsBuildEval,
    AssetsParse,
    TreeParse,
    ReferenceResolve,
    CompilationCreate,
    // Pre-pass stages, each timed outside its parallel region: wall clock.
    ReorderCollect,
    ReorderGate,
    ReorderExtract,
    PostReorderFold,
}

/// <summary>
/// Opt-in sub-phase timing for the whole-set pre-pass, as <c>Csf.Domain.PerfTimers</c> is
/// for the per-file pipeline: <c>CSF_PHASE_TIMINGS=1</c> breaks the coarse <c>[phase]</c>
/// lines down. Off by default, where every call is one predicted branch.
/// </summary>
/// <remarks>
/// Usage: <c>var ts = WorkspacePhaseTimers.Now(); /* work */ WorkspacePhaseTimers.Add(phase, ts);</c>.
/// </remarks>
public static class WorkspacePhaseTimers
{
    private static readonly long[] PhaseTicks
        = new long[Enum.GetValues<WorkspacePhase>().Length];

    private static volatile bool _enabled
        = EnvironmentSaysOn();

    /// <summary>
    /// Whether timing is on, as the environment was when the run began
    /// (<see cref="Loading.RunScope.Begin"/>), so a run the daemon serves goes by its own
    /// client's environment. When false every other member is a no-op.
    /// </summary>
    public static bool Enabled
        => _enabled;

    public static void Add(
        WorkspacePhase phase,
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

    /// <summary>
    /// Rereads the switch and zeroes every phase, so a run's report covers that run and not
    /// every run since the process started.
    /// </summary>
    internal static void BeginRun()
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
    }

    /// <summary>A timestamp for <see cref="Add"/>, or 0 when timing is off so the caller pays nothing.</summary>
    public static long Now()
        => Enabled
            ? Stopwatch.GetTimestamp()
            : 0L;

    public static void Report(
        TextWriter writer)
    {
        if (!Enabled)
        {
            return;
        }

        writer
            .WriteLine(
                $"[phase]     loader detail: msbuildEval={Seconds(
                    WorkspacePhase.MsBuildEval)} assetsParse={Seconds(
                    WorkspacePhase.AssetsParse)} treeParse={Seconds(
                    WorkspacePhase.TreeParse)} referenceResolve={Seconds(
                    WorkspacePhase.ReferenceResolve)} compilationCreate={Seconds(
                    WorkspacePhase.CompilationCreate)} (thread-s, summed; {Loading.MSBuildEvaluator.ProcessCount} msbuild processes, {Loading.MSBuildEvaluator.BatchedEvaluationCount} evaluations batched)");

        writer
            .WriteLine(
                $"[phase]     pre-pass detail: reorderCollect={Seconds(
                    WorkspacePhase.ReorderCollect)} reorderGate={Seconds(
                    WorkspacePhase.ReorderGate)} reorderExtract={Seconds(
                    WorkspacePhase.ReorderExtract)} postReorderFold={Seconds(
                    WorkspacePhase.PostReorderFold)} (wall-s)");
    }

    private static bool EnvironmentSaysOn()
        => Loading
            .RunScope
            .SwitchIsOn(
                "CSF_PHASE_TIMINGS");

    private static string Seconds(
        WorkspacePhase phase)
        => (Interlocked
            .Read(
                ref PhaseTicks[(int)phase])
            / (double)Stopwatch.Frequency)
            .ToString(
                "F1",
                System
                    .Globalization
                    .CultureInfo
                    .InvariantCulture);
}
