using System.Runtime.CompilerServices;
using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace.Loading;

namespace Csf.Cli;

/// <summary>
/// The set of file paths whose project compilation holds an <c>unused_private_member</c> removal
/// candidate (<see cref="ProjectDeadCandidateAnalysis"/>), computed ONCE per
/// <see cref="WorkspaceModel"/> and MEMOIZED on it. The per-file rule short-circuits its
/// whole-compilation reachability/diagnostic work — the O(files²) cost — for any file ABSENT from
/// the set, so the two whole-compilation signals are paid a single time per workspace load instead
/// of once per file.
/// </summary>
/// <remarks>
/// <para>
/// The in-memory memo is keyed on the (immutable) <see cref="WorkspaceModel"/> instance via a
/// <see cref="ConditionalWeakTable{TKey,TValue}"/>: the one-shot CLI builds a fresh model per run
/// (computed once), while the daemon's WARM session reuses ONE model across many requests — so the
/// analysis is paid once when the session loads, not once per request. Returns <c>null</c> when the
/// model is absent (single-file mode) or NOT fully sound, where the rule's own soundness floor
/// vetoes every removal anyway, so the optimization stays off and the full per-file path runs.
/// </para>
/// </remarks>
internal static class DeadCandidateFiles
{
    private static readonly ConditionalWeakTable<
        WorkspaceModel,
        IReadOnlySet<string>>
            Cache
                = new();

    /// <summary>
    /// The set for <paramref name="workspaceModel"/>, computed on first use and memoized on
    /// the model: the one-shot CLI builds one model per run and the daemon's warm session
    /// reuses one model across requests, so the analysis is paid once per workspace load.
    /// Null when the model is absent (single-file mode) or NOT fully sound, where the rule's
    /// own soundness floor vetoes every removal anyway, so the optimization stays off and the
    /// full per-file path runs.
    /// </summary>
    public static IReadOnlySet<string>? For(
        WorkspaceModel? workspaceModel)
    {
        if (workspaceModel is null
            || !workspaceModel
                .IsFullySound)
        {
            return null;
        }

        return Cache
            .GetValue(
                workspaceModel,
                model => Compute(model));
    }

    private static HashSet<string> Compute(
        WorkspaceModel workspaceModel)
    {
        // Each compilation's analysis is independent and dominated by a whole-compilation
        // GetDiagnostics + reachability walk, so run them IN PARALLEL — that per-(project,TFM)
        // analysis is the work. Each writes its own slot; the union below is a cheap sequential
        // merge. Roslyn compilations are immutable and CompilationUsageIndex.ForCompilation memoizes
        // thread-safely, so distinct compilations never contend.
        var perCompilation
            = new IReadOnlySet<string>[workspaceModel.Compilations.Count];

        System
            .Threading
            .Tasks
            .Parallel
            .For(
                0,
                workspaceModel
                    .Compilations
                    .Count,
                index =>
                    perCompilation[index]
                        = ProjectDeadCandidateAnalysis
                            .FilesWithDeadCandidates(
                                workspaceModel.Compilations[index].Compilation));

        HashSet<string> deadCandidateFiles
            = new(
                StringComparer.Ordinal);

        foreach (var compilationCandidates in perCompilation)
        {
            deadCandidateFiles
                .UnionWith(
                    compilationCandidates);
        }

        return deadCandidateFiles;
    }
}
