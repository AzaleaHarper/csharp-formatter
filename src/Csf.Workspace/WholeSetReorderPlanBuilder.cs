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
        IReadOnlyList<ProjectCompilation> compilations,
        IReadOnlyList<ProjectLoadOutcome> loadOutcomes)
    {
        // The planner walks each compilation's syntax trees TWICE — Phase 1 collects
        // candidates (binds declarations only), Phase 2's safety gate binds every
        // reference and is the dominant cost. The gate ONLY ever blocks candidates
        // (locally, and cross-(project, TFM) via UnrewritableReferenceFamilyKeys), so a
        // workspace with no candidate anywhere has nothing to block — its plan is empty
        // regardless of the gate. Split the phases across a barrier: collect everywhere
        // first (cheap), and pay for the gate only if some compilation found a candidate.
        // On an already-reorder-normal set (the steady state: a re-format, a second pass,
        // the daemon warm path) that skips ~two-thirds of the planning cost. Each
        // ReorderPlanner is independent (one compilation, isolated state) and
        // CSharpCompilation.GetSemanticModel is documented thread-safe, so run the
        // compilations in parallel within each phase.
        var planners
            = new ReorderPlanner[compilations.Count];

        // Which trees come from generated files (spec § 4.15), one test for the whole set:
        // only the safety gate asks, and GeneratedTrees reads nothing until it does.
        var isGenerated
            = GeneratedTrees
                .Test(
                    compilations
                        .SelectMany(
                            projectCompilation =>
                                projectCompilation
                                    .Compilation
                                    .SyntaxTrees));

        var collectTimestamp
            = WorkspacePhaseTimers.Now();

        // COLLECT RUNS SEQUENTIAL BY DEFAULT — the #300 fix. Candidate collection's
        // GetDeclaredSymbol + family-root linking walks base/interface chains through
        // symbols SHARED across compilations (CompilationReference source symbols, PE
        // reference symbols), and running those first-touches from many threads at once
        // intermittently left shared lazy state unresolvable for the rest of the run:
        // every referring compilation's bind of an affected member then failed TOGETHER
        // (fresh SemanticModels included — the poison lives below the model), flipping
        // the whole-set plan between identical runs (private corpus: 0/1/14/15 files across
        // 16 runs). Serializing ONLY this phase pinned 16/16 runs to the race-free
        // verdict while the gate — the expensive phase — keeps full parallelism: by gate
        // time the shared declaration graph is already materialized, and 16/16 parallel
        // gates over a sequentially-collected workspace stayed stable. Cost: ~2.5s on
        // the warm private corpus. CSF_REORDER_SEQ overrides for diagnosis: `1` serializes
        // both phases, `gate` just the gate, `0` forces the old full-parallel collect.
        var sequentialMode
            = Environment
                .GetEnvironmentVariable(
                    "CSF_REORDER_SEQ");

        var collectOptions
            = PhaseOptions(
                sequentialMode is not ("0"
                    or "gate"));

        var gateOptions
            = PhaseOptions(
                sequentialMode is "1"
                    or "gate");

        Parallel
            .For(
                0,
                compilations.Count,
                collectOptions,
                index =>
                    planners[index]
                        = CollectCandidatesFor(
                            compilations[index],
                            isGenerated));

        WorkspacePhaseTimers
            .Add(
                WorkspacePhase.ReorderCollect,
                collectTimestamp);

        var anyCandidate
            = planners
                .Any(planner => planner.HasCandidates);

        // The names by which any candidate can be referenced anywhere in the set — built
        // once, then read concurrently by every compilation's gate to skip binding
        // references that cannot name a candidate. Workspace-wide because a compilation's
        // gate must recognise references to candidates OTHER compilations own.
        var candidateNames
            = WorkspaceCandidateNames(
                planners);

        // #300: force every candidate's signature types to materialize HERE, single-
        // threaded, before the gate's parallel walks bind call sites against them from
        // many threads at once — see ReorderPlanner.PrewarmCandidateSignatures.
        foreach (var planner in planners)
        {
            planner
                .PrewarmCandidateSignatures();
        }

        var perCompilationPlans
            = new ReorderPlan[compilations.Count];

        var gateTimestamp
            = WorkspacePhaseTimers.Now();

        Parallel
            .For(
                0,
                compilations.Count,
                gateOptions,
                index =>
                    perCompilationPlans[index]
                        = planners[index]
                            .CompletePlan(
                                candidateNames,
                                anyCandidate));

        WorkspacePhaseTimers
            .Add(
                WorkspacePhase.ReorderGate,
                gateTimestamp);

        var wholeSetReorderPlan
            = WithoutFamiliesUncompiledCodeCouldCall(
                perCompilationPlans,
                BuildFromPerCompilationPlans(
                    perCompilationPlans),
                compilations
                    .SelectMany(
                        projectCompilation =>
                            projectCompilation
                                .Compilation
                                .SyntaxTrees));

        // PlanVerifier (shadow-compilation diagnostic diff) is the catch-all
        // safety net for any reorder shape the static gates miss. It is
        // OPT-IN (CSF_VERIFY_PLAN=1), NOT on the default path: per-project
        // GetDiagnostics() round-trips Roslyn's full type-binding and adds
        // minutes to a cold pre-pass on the private corpus. The canonical
        // params-overload ambiguity shape that motivated it
        // (IsAuthorizedAsync(AuthorizationPolicy, object) vs sibling
        // (object, params IAuthorizationRequirement[])) is caught cheaply by
        // the static gate ReorderPlanner.ReorderCausesAmbiguityWith. Enable
        // the verifier in CI or when adopting csf on an unfamiliar codebase
        // to prove no reorder breaks the build; when it flags something the
        // static gates missed, enrich them and turn it back off.
        if (IsPlanVerificationRequested())
        {
            var blockedByVerifier
                = PlanVerifier
                    .FamiliesIntroducingNewErrors(
                        compilations,
                        wholeSetReorderPlan);

            if (blockedByVerifier.Count > 0)
            {
                wholeSetReorderPlan
                    = PrunePlanBy(
                        blockedByVerifier,
                        wholeSetReorderPlan);
            }
        }

        var reorderSafeProjectPaths
            = ReorderEligibility
                .ReorderSafeProjectPaths(
                    loadOutcomes);

        // Fully-Sound (or empty) workspace ⇒ every project is reorder-safe ⇒ no-op. Return the
        // SAME plan unchanged so reorder output stays byte-identical on clean repos and we skip
        // the family→project mapping entirely. (On an all-Sound workspace a family is reorderable
        // regardless of which Sound project declares it, so the duplicate-assembly ambiguity
        // handling below is unnecessary here — it only matters when some project is non-Sound.)
        if (reorderSafeProjectPaths.Count == loadOutcomes.Count
            && loadOutcomes
                .All(outcome => outcome.Soundness == ProjectSoundness.Sound))
        {
            return wholeSetReorderPlan;
        }

        var declaringProjectPathByFamilyKey
            = DeclaringProjectPathByFamilyKey(
                compilations,
                perCompilationPlans);

        return ReorderEligibility
            .PruneToSafeProjects(
                declaringProjectPathByFamilyKey,
                wholeSetReorderPlan,
                reorderSafeProjectPaths);
    }

    private static ParallelOptions PhaseOptions(
        bool sequential)
        => new()
        {
            MaxDegreeOfParallelism
                = sequential
                    ? 1
                    : -1,
        };

    // Phase 1 for one compilation: build its planner and collect candidates, leaving the
    // safety gate for CompletePlan once the whole-set candidate count is known.
    private static ReorderPlanner CollectCandidatesFor(
        ProjectCompilation projectCompilation,
        Func<SyntaxTree, bool> isGenerated)
    {
        ReorderPlanner reorderPlanner
            = new(
                projectCompilation.Compilation,
                isGenerated);

        reorderPlanner
            .CollectCandidates();

        return reorderPlanner;
    }

    // The union of every compilation's candidate names — the gate's syntactic pre-filter.
    private static ReorderCandidateNames WorkspaceCandidateNames(
        IReadOnlyList<ReorderPlanner> planners)
    {
        ReorderCandidateNames reorderCandidateNames
            = new();

        foreach (var planner in planners)
        {
            planner
                .ContributeCandidateNamesTo(
                    reorderCandidateNames);
        }

        return reorderCandidateNames;
    }

    private static bool IsPlanVerificationRequested()
        => string
            .Equals(
                Environment
                    .GetEnvironmentVariable(
                        "CSF_VERIFY_PLAN"),
                "1",
                StringComparison.Ordinal);

    // family key -> declaring project path. The representative member symbol in any
    // per-compilation plan carries the declaring ASSEMBLY (a source symbol in the owning
    // project, or a metadata symbol in a referrer — both report the owning assembly name).
    // Map that assembly name to its project path via the loaded compilations.
    private static Dictionary<string, string> DeclaringProjectPathByFamilyKey(
        IReadOnlyList<ProjectCompilation> compilations,
        IReadOnlyList<ReorderPlan> perCompilationPlans)
    {
        Dictionary<string, string> projectPathByAssemblyName
            = new(
                StringComparer.Ordinal);

        HashSet<string> ambiguousAssemblyNames
            = new(
                StringComparer.Ordinal);

        foreach (var projectCompilation in compilations)
        {
            var assemblyName
                = projectCompilation
                    .Compilation
                    .AssemblyName;

            if (assemblyName is null)
            {
                continue; // can't attribute families to a nameless assembly; skip gracefully
            }

            if (projectPathByAssemblyName
                .TryGetValue(
                    assemblyName,
                    out var existingPath))
            {
                if (!string
                    .Equals(
                        existingPath,
                        projectCompilation
                            .Project
                            .ProjectFilePath,
                        StringComparison.Ordinal))
                {
                    // Two DISTINCT projects share an assembly name (a misconfigured duplicate
                    // <AssemblyName> — also breaks a real build). Ambiguous: we cannot prove
                    // which project declares a family, so drop the attribution and let the
                    // prune freeze those families (positive proof only).
                    ambiguousAssemblyNames
                        .Add(
                            assemblyName);
                }

                continue; // multi-target (same path) keeps the first entry — identical value
            }

            projectPathByAssemblyName[assemblyName]
                = projectCompilation
                    .Project
                    .ProjectFilePath;
        }

        Dictionary<string, string> declaringProjectPathByFamilyKey
            = new(
                StringComparer.Ordinal);

        foreach (var plan in perCompilationPlans)
        {
            foreach (var (familyKey, member) in plan.MemberByFamilyKey)
            {
                if (declaringProjectPathByFamilyKey.ContainsKey(familyKey))
                {
                    continue;
                }

                var assemblyName
                    = member
                        .ContainingAssembly
                        ?.Name;

                if (assemblyName is not null
                    && !ambiguousAssemblyNames
                        .Contains(
                            assemblyName)
                    && projectPathByAssemblyName
                        .TryGetValue(
                            assemblyName,
                            out var projectPath))
                {
                    declaringProjectPathByFamilyKey[familyKey]
                        = projectPath;
                }
            }
        }

        return declaringProjectPathByFamilyKey;
    }

    /// <summary>
    /// File-only fallback (no workspace). Wraps a single compilation as a one-element
    /// plan list and reuses the intersection logic — degenerate case, no cross-
    /// compilation gating applies, every surviving family becomes part of the plan.
    /// </summary>
    public static WholeSetReorderPlan BuildFromSingleCompilation(
        CSharpCompilation compilation)
    {
        ReorderPlan[] perCompilationPlans =
        [
            new ReorderPlanner(
                compilation,
                GeneratedTrees
                    .Test(
                        compilation.SyntaxTrees))
                .BuildPlan()
        ];

        return WithoutFamiliesUncompiledCodeCouldCall(
            perCompilationPlans,
            BuildFromPerCompilationPlans(
                perCompilationPlans),
            compilation.SyntaxTrees);
    }

    // Drops every family that code compiled nowhere could call (UncompiledCode): an inactive
    // #if branch, or a file that does not parse. The rewriter cannot fix a call there, so
    // reordering the family would leave that call in the old order. A family whose
    // representative no plan names counts as called.
    private static WholeSetReorderPlan WithoutFamiliesUncompiledCodeCouldCall(
        IReadOnlyList<ReorderPlan> perCompilationPlans,
        WholeSetReorderPlan plan,
        IEnumerable<SyntaxTree> trees)
    {
        if (plan.IsEmpty)
        {
            return plan;
        }

        var references
            = UncompiledCode
                .In(
                    trees);

        HashSet<string> called
            = new(
                StringComparer.Ordinal);

        foreach (var familyKey in plan
                .FamilyKeys)
        {
            var representative
                = perCompilationPlans
                    .Select(
                        perCompilationPlan =>
                            perCompilationPlan
                                .MemberByFamilyKey
                                .GetValueOrDefault(
                                    familyKey))
                    .FirstOrDefault(member => member is not null);

            if (representative is null
                || references
                    .CouldReach(
                        representative))
            {
                called
                    .Add(
                        familyKey);
            }
        }

        return called.Count == 0
            ? plan
            : PrunePlanBy(
                called,
                plan);
    }

    private static WholeSetReorderPlan PrunePlanBy(
        HashSet<string> blockedFamilyKeys,
        WholeSetReorderPlan plan)
    {
        Dictionary<string, int[]> keptPermutations
            = new(
                StringComparer.Ordinal);

        foreach (var familyKey in plan
                .FamilyKeys)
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

        Dictionary<string, int[]> keptPermutations
            = new(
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
        HashSet<string> considered
            = new(
                StringComparer.Ordinal);

        foreach (var plan in perCompilationPlans)
        {
            considered
                .UnionWith(
                    plan.ConsideredFamilyKeys);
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
        HashSet<string> blocked
            = new(
                StringComparer.Ordinal);

        foreach (var plan in perCompilationPlans)
        {
            foreach (var familyKey in plan
                    .UnrewritableReferenceFamilyKeys)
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

    // Records a family if it survived every compilation that considered it AND
    // no other compilation cross-blocked it AND every surviving permutation
    // agreed. Otherwise the family is silently dropped.
    private static void AddIfKept(
        HashSet<string> crossCompilationBlocked,
        string familyKey,
        Dictionary<string, int[]> keptPermutations,
        IReadOnlyList<ReorderPlan> perCompilationPlans)
    {
        var diagMatch
            = ReorderPlanner
                .DiagMatchesText(
                    familyKey);

        if (crossCompilationBlocked.Contains(familyKey))
        {
            if (diagMatch)
            {
                DiagLine(
                    $"family DROPPED (cross-compilation block): {familyKey}");
            }

            return;
        }

        if (!TryConsensusPermutation(
            familyKey,
            perCompilationPlans,
            out var permutation))
        {
            if (diagMatch)
            {
                DiagLine(
                    $"family DROPPED (blocked in a considering compilation, or no consensus): {familyKey}");
            }

            return;
        }

        if (diagMatch)
        {
            DiagLine(
                $"family KEPT perm=[{string
                    .Join(
                        ',',
                        permutation)}]: {familyKey}");
        }

        keptPermutations[familyKey]
            = permutation;
    }

    // #300 diagnosis sibling of ReorderPlanner.Diag for the whole-set intersection,
    // which has no single owning compilation to prefix with.
    private static void DiagLine(
        string message)
        => Console
            .Error
            .WriteLine(
                $"[reorder-diag] (intersection): {message}");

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
            = agreed
                ?? [];

        return agreed is not null;
    }
}
