using System.Runtime.CompilerServices;
using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace.Loading;

namespace Csf.Cli;

/// <summary>
/// The files whose project compilation holds an <c>unused_private_member</c> removal candidate
/// (<see cref="ProjectDeadCandidateAnalysis"/>), computed once per <see cref="WorkspaceModel"/>:
/// the rule skips its whole-compilation work for a file not in the set, which otherwise made it
/// quadratic in the number of files.
/// </summary>
internal static class DeadCandidateFiles
{
    private static readonly ConditionalWeakTable<
        WorkspaceModel,
        IReadOnlySet<string>>
            Cache
                = new();

    /// <summary>
    /// The set for <paramref name="workspaceModel"/>, memoized on the model so a daemon
    /// session pays for it once across requests. Null when the model is absent or not fully
    /// sound, where the rule's own soundness floor stops every removal anyway.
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
                model => Compute(
                    model));
    }

    private static HashSet<string> Compute(
        WorkspaceModel workspaceModel)
    {
        // The per-compilation analyses are independent and are the whole cost, so they run in
        // parallel into their own slots; compilations are immutable and
        // CompilationUsageIndex.ForCompilation memoizes thread-safely.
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
                index => perCompilation[index]
                    = ProjectDeadCandidateAnalysis
                        .FilesWithDeadCandidates(
                            workspaceModel
                                .Compilations[index]
                                .Compilation));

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
