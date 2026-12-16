using System.Diagnostics;

namespace Csf.Workspace;

/// <summary>
/// The sub-phases of the whole-set pre-pass that <see cref="WorkspacePhaseTimers"/>
/// accumulates — the loader's per-project work and the reorder planner's phases. The
/// order is the report order; like any enum, do not renumber shipped members.
/// </summary>
public enum WorkspacePhase
{
    // ProjectLoader per-project work, accumulated INSIDE its parallel loops — sums of
    // per-thread time, so totals exceed wall clock; the ratios are the signal.
    MsBuildEval,
    AssetsParse,
    TreeParse,
    ReferenceResolve,
    CompilationCreate,
    // Whole-set pre-pass stages, each wrapped OUTSIDE its (internally parallel)
    // region — wall-clock exclusive.
    Fingerprint,
    ReorderCollect,
    ReorderGate,
    ReorderExtract,
    PostReorderFold,
}

/// <summary>
/// Opt-in sub-phase timing for the whole-set pre-pass (project loader + parameter
/// reorder), the same way <c>Csf.Domain.PerfTimers</c> covers the per-file pipeline.
/// Enabled by <c>CSF_PHASE_TIMINGS=1</c> — the env var that already prints the
/// coarse <c>[phase]</c> lines these figures break down; OFF by default, where every
/// call is a single predicted branch.
/// </summary>
/// <remarks>
/// The loader phases accumulate across <c>Parallel.For</c> project loads, so their
/// totals are summed thread-time (exceeding wall clock); the pre-pass stages are
/// wrapped outside their parallel regions, so they read as wall clock. The report
/// labels the two groups accordingly. Usage mirrors <c>PerfTimers</c>:
/// <c>var ts = WorkspacePhaseTimers.Now(); /* work */ WorkspacePhaseTimers.Add(phase, ts);</c>.
/// </remarks>
public static class WorkspacePhaseTimers
{
    /// <summary>
    /// Whether sub-phase timing is on for this process (<c>CSF_PHASE_TIMINGS=1</c>).
    /// Read once at startup; when false every other member is a no-op.
    /// </summary>
    public static readonly bool Enabled
        = string
            .Equals(
                Environment
                    .GetEnvironmentVariable(
                        "CSF_PHASE_TIMINGS"),
                "1",
                StringComparison.Ordinal);

    private static readonly long[] PhaseTicks
        = new long[Enum.GetValues<WorkspacePhase>().Length];

    /// <summary>Accumulates the elapsed ticks since <paramref name="startTimestamp"/> onto <paramref name="phase"/>.</summary>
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
    /// A timestamp to pass to <see cref="Add"/>, or 0 when timing is off (so the
    /// surrounding work is not measured and pays nothing).
    /// </summary>
    public static long Now()
        => Enabled
            ? Stopwatch.GetTimestamp()
            : 0L;

    /// <summary>
    /// Writes the accumulated breakdown to <paramref name="writer"/> as two
    /// <c>[phase]</c> detail lines (loader thread-time sums, pre-pass wall stages).
    /// A no-op when timing is off.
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
                $"[phase]     loader detail: msbuildEval={Seconds(
                    WorkspacePhase.MsBuildEval)} assetsParse={Seconds(
                    WorkspacePhase.AssetsParse)} treeParse={Seconds(
                    WorkspacePhase.TreeParse)} referenceResolve={Seconds(
                    WorkspacePhase.ReferenceResolve)} compilationCreate={Seconds(
                    WorkspacePhase.CompilationCreate)} (thread-s, summed; {Loading.MSBuildEvaluator.ProcessCount} msbuild processes, {Loading.MSBuildEvaluator.BatchedEvaluationCount} evaluations batched)");

        writer
            .WriteLine(
                $"[phase]     pre-pass detail: fingerprint={Seconds(
                    WorkspacePhase.Fingerprint)} reorderCollect={Seconds(
                    WorkspacePhase.ReorderCollect)} reorderGate={Seconds(
                    WorkspacePhase.ReorderGate)} reorderExtract={Seconds(
                    WorkspacePhase.ReorderExtract)} postReorderFold={Seconds(
                    WorkspacePhase.PostReorderFold)} (wall-s)");
    }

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
