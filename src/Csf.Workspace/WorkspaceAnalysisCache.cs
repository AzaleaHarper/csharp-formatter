using System.Runtime.CompilerServices;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Workspace;

/// <summary>
/// What a warm workspace session keeps between runs: of the parameter-reorder pre-pass, so
/// that a run over an unchanged workspace plans nothing and a run after a source edit plans
/// only the compilations the edit rebuilt; and the files found clean
/// (<see cref="CleanFiles"/>), so that a run skips a file none of whose inputs changed. One
/// per session; a run in its own process has none and plans and formats everything, as it
/// always did.
/// <list type="bullet">
///   <item>The workspace-wide analysis (<see cref="WorkspaceReorderAnalysis"/>) per
///   <see cref="WorkspaceModel"/> instance and reorder switch. A load or a refresh makes a
///   new model instance, so the entry goes with the old one: the cache is invalidated exactly
///   when the session's version moves. Independent of the formatting scope.</item>
///   <item>The per-compilation plans (<see cref="Plans"/>), per <see cref="CSharpCompilation"/>
///   instance. A refresh rebuilds only the reverse cone of the changed files and keeps every
///   other compilation instance, whose plan is reused.</item>
///   <item>The clean files (<see cref="CleanFileMemo"/>), per path, each under the key of the
///   inputs its format read; the session clears them when it loads the workspace anew.</item>
/// </list>
/// The pre-pass entries are held weakly by their key and die with it.
/// </summary>
public sealed class WorkspaceAnalysisCache
{
    private readonly ConditionalWeakTable<WorkspaceModel, ModelEntry> _byModel
        = new();

    /// <summary>The files a run found clean, with the inputs it read them under.</summary>
    public CleanFileMemo CleanFiles { get; }
        = new();

    /// <summary>How many compilations the last plan built here gated afresh.</summary>
    public int LastPlannedCompilationCount
        => Plans
            .LastPlannedCount;

    /// <summary>How many compilations the last plan built here took from the cache.</summary>
    public int LastReusedCompilationCount
        => Plans
            .LastReusedCount;

    /// <summary>The per-compilation plans, for <see cref="WholeSetReorderPlanBuilder"/>.</summary>
    internal ReorderPlanCache Plans { get; }
        = new();

    /// <summary>
    /// Keeps <paramref name="analysis"/> as the workspace-wide pre-pass result over this very
    /// <paramref name="model"/> instance with <paramref name="parameterReorderEnabled"/>.
    /// </summary>
    public void KeepReorderAnalysis(
        WorkspaceModel model,
        bool parameterReorderEnabled,
        WorkspaceReorderAnalysis analysis)
    {
        var entry
            = _byModel
                .GetOrCreateValue(
                    model);

        lock (entry)
        {
            if (parameterReorderEnabled)
            {
                entry
                    .WithReorder
                    = analysis;
            }
            else
            {
                entry
                    .WithoutReorder
                    = analysis;
            }
        }
    }

    /// <summary>
    /// The workspace-wide pre-pass result kept over this very <paramref name="model"/> instance
    /// with <paramref name="parameterReorderEnabled"/>, or null.
    /// </summary>
    public WorkspaceReorderAnalysis? ReorderAnalysisOf(
        WorkspaceModel model,
        bool parameterReorderEnabled)
    {
        if (!_byModel
            .TryGetValue(
                model,
                out var entry))
        {
            return null;
        }

        lock (entry)
        {
            return parameterReorderEnabled
                ? entry
                    .WithReorder
                : entry
                    .WithoutReorder;
        }
    }

    private sealed class ModelEntry
    {
        public WorkspaceReorderAnalysis? WithReorder { get; set; }

        public WorkspaceReorderAnalysis? WithoutReorder { get; set; }
    }
}

/// <summary>
/// The workspace-wide half of the parameter-reorder pre-pass over one loaded model: everything
/// that does not depend on which files the run formats.
/// </summary>
/// <param name="DisabledReason">
/// Why the reorder was skipped for the whole run, or the load's degradation summary; null when
/// every project loaded soundly and the reorder ran.
/// </param>
/// <param name="Model">The model to publish: the loaded one with the rewrites folded in.</param>
/// <param name="Rewrites">The rewritten text of every universe file the reorder changed.</param>
/// <param name="Warnings">The calls in inactive <c>#if</c> code the reorder could not rewrite.</param>
public sealed record WorkspaceReorderAnalysis(
    string? DisabledReason,
    WorkspaceModel Model,
    IReadOnlyDictionary<string, string> Rewrites,
    IReadOnlyList<InactiveCodeWarning> Warnings);

/// <summary>
/// The per-compilation half of a whole-set plan, per <see cref="CSharpCompilation"/> instance:
/// the planner after its collect phase and the plan its gate produced, with the workspace-wide
/// candidate names (<see cref="ReorderCandidateNames.Fingerprint"/>) and the any-candidate flag
/// the gate ran under. A plan is reused only under the same names and flag: the gate's
/// pre-filter and its cross-compilation blocking both read them.
/// </summary>
internal sealed class ReorderPlanCache
{
    private readonly ConditionalWeakTable<CSharpCompilation, Entry>
        _byCompilation
            = new();

    public int LastPlannedCount { get; private set; }

    public int LastReusedCount { get; private set; }

    public Entry? Lookup(
        CSharpCompilation compilation)
        => _byCompilation
            .TryGetValue(
                compilation,
                out var entry)
            ? entry
            : null;

    public void Record(
        int plannedCount,
        int reusedCount)
    {
        LastPlannedCount
            = plannedCount;

        LastReusedCount
            = reusedCount;
    }

    public void Store(
        CSharpCompilation compilation,
        Entry entry)
        => _byCompilation
            .AddOrUpdate(
                compilation,
                entry);

    public sealed record Entry(
        string NamesFingerprint,
        ReorderPlan Plan,
        ReorderPlanner Planner,
        bool RanGate);
}
