using Csf.Workspace.Loading;

namespace Csf.Workspace;

/// <summary>
/// Decides which signature families whole-set reorder may safely rewrite under PARTIAL
/// loading. A family is reorder-safe only if its declaring project and EVERY project that
/// transitively depends on it are fully <see cref="ProjectSoundness.Sound"/> — otherwise a
/// stale call site (or an unrewritable reference) in a non-Sound dependent would be left
/// behind, because the static intersection gate in
/// <see cref="WholeSetReorderPlanBuilder"/> only sees the compilations that loaded.
/// </summary>
internal static class ReorderEligibility
{
    /// <summary>
    /// Returns a copy of <paramref name="plan"/> with every family whose declaring project is
    /// NOT in <paramref name="reorderSafeProjectPaths"/> removed. A no-op (same families) when
    /// every project is safe — the fully-Sound workspace case.
    /// </summary>
    public static WholeSetReorderPlan PruneToSafeProjects(
        IReadOnlyDictionary<string, string> declaringProjectPathByFamilyKey,
        WholeSetReorderPlan plan,
        ISet<string> reorderSafeProjectPaths)
    {
        Dictionary<string, int[]> kept
            = new(
                StringComparer.Ordinal);

        foreach (var familyKey in plan
                .FamilyKeys)
        {
            if (!FamilyIsReorderSafe(
                declaringProjectPathByFamilyKey,
                familyKey,
                reorderSafeProjectPaths))
            {
                continue;
            }

            var permutation
                = plan
                    .PermutationForFamilyKey(
                        familyKey);

            if (permutation is null)
            {
                continue;
            }

            kept[familyKey]
                = permutation;
        }

        return new WholeSetReorderPlan(
            kept);
    }

    // A family is reorder-safe when we can name its declaring project AND that project is in
    // the safe set. A family whose declaring project is unknown (no symbol mapping) is treated
    // as UNSAFE: positive proof only, mirroring the loader's other safety floors.
    private static bool FamilyIsReorderSafe(
        IReadOnlyDictionary<string, string> declaringProjectPathByFamilyKey,
        string familyKey,
        ISet<string> reorderSafeProjectPaths)
        => declaringProjectPathByFamilyKey
            .TryGetValue(
                familyKey,
                out var declaringProjectPath)
            && reorderSafeProjectPaths
                .Contains(
                    declaringProjectPath);

    /// <summary>
    /// The project paths whose families are safe to reorder: those NOT reachable, over the
    /// depends-on graph, from any non-Sound project. Forward-BFS seeds from every non-Sound
    /// project and marks it plus everything it (transitively) depends on as unsafe; the
    /// complement is returned. O(V+E).
    /// </summary>
    public static HashSet<string> ReorderSafeProjectPaths(
        IReadOnlyList<ProjectLoadOutcome> outcomes)
    {
        var dependenciesByPath
            = outcomes
                .ToDictionary(
                    outcome =>
                        outcome
                            .Project
                            .ProjectFilePath,
                    outcome =>
                        (IReadOnlyList<string>)outcome
                            .Project
                            .ProjectReferencePaths
                            .ToList(),
                    StringComparer.Ordinal);

        HashSet<string> unsafePaths
            = new(
                StringComparer.Ordinal);

        foreach (var outcome in outcomes)
        {
            if (outcome.Soundness != ProjectSoundness.Sound)
            {
                MarkUnsafeFrom(
                    dependenciesByPath,
                    outcome
                        .Project
                        .ProjectFilePath,
                    unsafePaths);
            }
        }

        HashSet<string> safePaths
            = new(
                StringComparer.Ordinal);

        foreach (var outcome in outcomes)
        {
            if (!unsafePaths
                .Contains(
                    outcome
                        .Project
                        .ProjectFilePath))
            {
                safePaths
                    .Add(
                        outcome
                            .Project
                            .ProjectFilePath);
            }
        }

        return safePaths;
    }

    // Forward-BFS over depends-on edges: marks `startPath` and every project it transitively
    // depends on as unsafe. Visits each node once.
    private static void MarkUnsafeFrom(
        Dictionary<string, IReadOnlyList<string>> dependenciesByPath,
        string startPath,
        HashSet<string> unsafePaths)
    {
        Queue<string> frontier
            = new();

        frontier
            .Enqueue(
                startPath);

        while (frontier.Count > 0)
        {
            var path
                = frontier
                    .Dequeue();

            if (!unsafePaths
                .Add(
                    path))
            {
                continue;
            }

            if (!dependenciesByPath
                .TryGetValue(
                    path,
                    out var dependencies))
            {
                continue;
            }

            foreach (var dependency in dependencies)
            {
                frontier
                    .Enqueue(
                        dependency);
            }
        }
    }
}
