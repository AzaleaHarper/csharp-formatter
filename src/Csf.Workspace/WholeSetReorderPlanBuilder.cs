using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// Builds a <see cref="WholeSetReorderPlan"/> by running <see cref="ReorderPlanner"/>
/// against every per-TFM compilation and intersecting: a signature family is kept
/// only if it survived the gate in every TFM that considered it, with an identical
/// permutation everywhere.
/// </summary>
internal static class WholeSetReorderPlanBuilder
{
    public static WholeSetReorderPlan Build(
        IReadOnlyList<TfmCompilation> compilations)
    {
        var perTfmPlans
            = compilations
                .Select(tfmCompilation => (tfmCompilation.TargetFramework, Plan: new ReorderPlanner(tfmCompilation.Compilation).BuildPlan()))
                .ToList();

        var keptFamilyKeys = KeptFamilyKeys(
            perTfmPlans);

        var byMoniker = new Dictionary<string, IReadOnlyDictionary<ISymbol, int[]>>(
            StringComparer.Ordinal);

        foreach (var(targetFramework, plan) in perTfmPlans)
        {
            byMoniker[targetFramework.Moniker] = FilterToKept(
                keptFamilyKeys,
                plan);
        }

        return new WholeSetReorderPlan(
            byMoniker);
    }

    private static Dictionary<ISymbol, int[]> FilterToKept(
        HashSet<string> keptFamilyKeys,
        ReorderPlan plan)
    {
        var filtered = new Dictionary<ISymbol, int[]>(
            SymbolEqualityComparer.Default);

        foreach (var(member, permutation) in plan.Permutations)
        {
            if (keptFamilyKeys.Contains(plan.FamilyKeyOf[member]))
            {
                filtered[member] = permutation;
            }
        }

        return filtered;
    }

    private static bool IsSafeEverywhere(
        string familyKey,
        IReadOnlyList<(TargetFramework TargetFramework, ReorderPlan Plan)> perTfmPlans)
    {
        int[]? agreedPermutation = null;

        foreach (var(_, plan) in perTfmPlans)
        {
            if (!plan
                .ConsideredFamilyKeys
                .Contains(
                    familyKey))
            {
                // The family did not appear in this TFM — no constraint.
                continue;
            }

            var permutation = SurvivingPermutation(
                familyKey,
                plan);

            if (permutation is null)
            {
                // Considered here but blocked by the gate — drop it everywhere.
                return false;
            }

            if (agreedPermutation is null)
            {
                agreedPermutation = permutation;
            }
            else if (!agreedPermutation
                .SequenceEqual(
                    permutation))
            {
                // The family's signature differs across TFMs (e.g. a #if'd
                // parameter) — a single rewrite cannot satisfy both. Drop it.
                return false;
            }
        }

        return agreedPermutation is not null;
    }

    // A family key is kept when, for every per-TFM plan that CONSIDERED it, the
    // family survived the gate AND every surviving permutation is identical.
    private static HashSet<string> KeptFamilyKeys(
        IReadOnlyList<(TargetFramework TargetFramework, ReorderPlan Plan)> perTfmPlans)
    {
        var allConsidered
            = perTfmPlans
                .SelectMany(
                    entry =>
                    entry
                        .Plan
                        .ConsideredFamilyKeys)
                .Distinct(
                    StringComparer.Ordinal);

        var kept = new HashSet<string>(
            StringComparer.Ordinal);

        foreach (string familyKey in allConsidered)
        {
            if (IsSafeEverywhere(familyKey, perTfmPlans))
            {
                kept
                    .Add(
                        familyKey);
            }
        }

        return kept;
    }

    // The permutation of a family that survived the gate in `plan`, or null when the
    // family was blocked (no surviving member carries its key). O(1) via the plan's
    // reverse family-key -> representative-member index.
    private static int[]? SurvivingPermutation(
        string familyKey,
        ReorderPlan plan)
        => plan
            .MemberByFamilyKey
            .TryGetValue(
                familyKey,
                out var member)
            ? plan
                .Permutations[member]
            : null;
}
