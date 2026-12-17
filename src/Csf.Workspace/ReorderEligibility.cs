using Csf.Workspace.Loading;

namespace Csf.Workspace;

/// <summary>
/// Decides which signature families the whole-set reorder may rewrite when some projects
/// did not load soundly. A family is safe only if its declaring project and every project
/// that transitively depends on it are <see cref="ProjectSoundness.Sound"/>: the
/// intersection gate in <see cref="WholeSetReorderPlanBuilder"/> sees only the
/// compilations that loaded, so a call in an unsound dependent would be left stale.
/// </summary>
internal static class ReorderEligibility
{
    /// <summary>
    /// <paramref name="plan"/> without the families whose declaring project is not in
    /// <paramref name="reorderSafeProjectPaths"/>.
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

    // A family whose declaring project is unknown counts as unsafe: positive proof only,
    // like the loader's other safety floors.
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
    /// The projects whose families are safe to reorder: those no unsound project
    /// transitively depends on.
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
