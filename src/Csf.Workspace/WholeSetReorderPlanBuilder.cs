using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Workspace;

/// <summary>
/// Builds a <see cref="WholeSetReorderPlan"/> by running <see cref="ReorderPlanner"/>
/// against every (project, target framework) compilation in the workspace and
/// intersecting: a signature family is kept only if it survived the gate everywhere
/// it was considered, every surviving permutation agreed, AND no other compilation
/// reported an unrewritable reference to it.
/// </summary>
internal static class WholeSetReorderPlanBuilder
{
    public static WholeSetReorderPlan Build(
        IReadOnlyList<ProjectCompilation> compilations)
    {
        // The planner walks each compilation's syntax trees TWICE (candidate
        // collection + safety gate) — for a 85-project corpus the sequential
        // cost dominates the pre-pass. Each ReorderPlanner is independent
        // (one compilation, isolated state) and CSharpCompilation.GetSemanticModel
        // is documented thread-safe, so run them in parallel.
        var perCompilationPlans
            = new ReorderPlan[compilations.Count];

        Parallel.For(
            0,
            compilations
                .Count,
            index => perCompilationPlans[index] = new ReorderPlanner(compilations[index].Compilation).BuildPlan());

        var wholeSetReorderPlan
            = BuildFromPerCompilationPlans(
                perCompilationPlans);

        // PlanVerifier (shadow-compilation diagnostic diff) is the catch-all
        // safety net for any reorder shape the static gates miss. It is
        // OPT-IN (CSF_VERIFY_PLAN=1), NOT on the default path: per-project
        // GetDiagnostics() round-trips Roslyn's full type-binding and adds
        // minutes to a cold pre-pass on the id corpus. The canonical
        // params-overload ambiguity shape that motivated it
        // (IsAuthorizedAsync(AuthorizationPolicy, object) vs sibling
        // (object, params IAuthorizationRequirement[])) is caught cheaply by
        // the static gate ReorderPlanner.ReorderCausesAmbiguityWith. Enable
        // the verifier in CI or when adopting csf on an unfamiliar codebase
        // to prove no reorder breaks the build; when it flags something the
        // static gates missed, enrich them and turn it back off.
        if (!IsPlanVerificationRequested())
        {
            return wholeSetReorderPlan;
        }

        var blockedByVerifier
            = PlanVerifier.FamiliesIntroducingNewErrors(
                compilations,
                wholeSetReorderPlan);

        return blockedByVerifier.Count == 0
            ? wholeSetReorderPlan
            : PrunePlanBy(
                blockedByVerifier,
                wholeSetReorderPlan);
    }

    private static bool IsPlanVerificationRequested()
        => string.Equals(Environment.GetEnvironmentVariable("CSF_VERIFY_PLAN"), "1", StringComparison.Ordinal);

    private static WholeSetReorderPlan PrunePlanBy(
        HashSet<string> blockedFamilyKeys,
        WholeSetReorderPlan plan)
    {
        var keptPermutations
            = new Dictionary<string, int[]>(
                StringComparer.Ordinal);

        foreach (var familyKey in plan.FamilyKeys)
        {
            if (blockedFamilyKeys.Contains(familyKey))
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

            keptPermutations[familyKey]
                = permutation;
        }

        return new WholeSetReorderPlan(
            keptPermutations);
    }

    /// <summary>
    /// File-only fallback (no workspace). Wraps a single compilation as a one-element
    /// plan list and reuses the intersection logic — degenerate case, no cross-
    /// compilation gating applies, every surviving family becomes part of the plan.
    /// </summary>
    public static WholeSetReorderPlan BuildFromSingleCompilation(
        CSharpCompilation compilation)
        => BuildFromPerCompilationPlans([new ReorderPlanner(compilation).BuildPlan()]);

    // Records a family if it survived every compilation that considered it AND
    // no other compilation cross-blocked it AND every surviving permutation
    // agreed. Otherwise the family is silently dropped.
    private static void AddIfKept(
        HashSet<string> crossCompilationBlocked,
        string familyKey,
        Dictionary<string, int[]> keptPermutations,
        IReadOnlyList<ReorderPlan> perCompilationPlans)
    {
        if (crossCompilationBlocked.Contains(familyKey))
        {
            return;
        }

        if (!TryConsensusPermutation(
            familyKey,
            perCompilationPlans,
            out var permutation))
        {
            return;
        }

        keptPermutations[familyKey]
            = permutation;
    }

    // Returns true with the consensus permutation when every compilation that
    // considered `familyKey` kept it AND every surviving permutation is
    // identical. Otherwise false; the family is dropped.
    private static bool TryConsensusPermutation(
        string familyKey,
        IReadOnlyList<ReorderPlan> perCompilationPlans,
        out int[] permutation)
    {
        int[]? agreed
            = null;

        foreach (var plan in perCompilationPlans)
        {
            if (!plan
                .ConsideredFamilyKeys
                .Contains(
                    familyKey))
            {
                continue;
            }

            if (!plan
                .MemberByFamilyKey
                .TryGetValue(
                    familyKey,
                    out var member))
            {
                permutation
                    = [];

                return false;
            }

            var planPermutation
                = plan
                    .Permutations[member];

            if (agreed is null)
            {
                agreed
                    = planPermutation;

                continue;
            }

            if (!agreed
                .SequenceEqual(
                    planPermutation))
            {
                permutation
                    = [];

                return false;
            }
        }

        permutation
            = agreed ?? [];

        return agreed is not null;
    }

    private static WholeSetReorderPlan BuildFromPerCompilationPlans(
        IReadOnlyList<ReorderPlan> perCompilationPlans)
    {
        var universalConsidered
            = UniversalConsidered(
                perCompilationPlans);

        if (universalConsidered.Count == 0)
        {
            return WholeSetReorderPlan.Empty;
        }

        var crossCompilationBlocked
            = CrossCompilationBlocked(
                perCompilationPlans,
                universalConsidered);

        var keptPermutations
            = new Dictionary<string, int[]>(
                StringComparer.Ordinal);

        foreach (string familyKey in universalConsidered)
        {
            AddIfKept(
                crossCompilationBlocked,
                familyKey,
                keptPermutations,
                perCompilationPlans);
        }

        return new WholeSetReorderPlan(
            keptPermutations);
    }

    // The union of every compilation's considered family keys — the universe of
    // candidate families before intersection.
    private static HashSet<string> UniversalConsidered(
        IReadOnlyList<ReorderPlan> perCompilationPlans)
    {
        var considered
            = new HashSet<string>(
                StringComparer.Ordinal);

        foreach (var plan in perCompilationPlans)
        {
            considered
                .UnionWith(
                    plan
                        .ConsideredFamilyKeys);
        }

        return considered;
    }

    // Family keys an unrewritable reference touched in a compilation that does
    // NOT itself own the family. A compilation that owns the family handles its
    // own unrewritable references via the local gate (the family then fails the
    // consensus check below); cross-compilation blocking is the only mechanism
    // by which a non-owning compilation's reference can gate a family.
    private static HashSet<string> CrossCompilationBlocked(
        IReadOnlyList<ReorderPlan> perCompilationPlans,
        HashSet<string> universalConsidered)
    {
        var blocked
            = new HashSet<string>(
                StringComparer.Ordinal);

        foreach (var plan in perCompilationPlans)
        {
            foreach (var familyKey in plan.UnrewritableReferenceFamilyKeys)
            {
                if (!universalConsidered
                    .Contains(
                        familyKey))
                {
                    continue;
                }

                if (plan.ConsideredFamilyKeys.Contains(familyKey))
                {
                    continue;
                }

                blocked
                    .Add(
                        familyKey);
            }
        }

        return blocked;
    }
}
