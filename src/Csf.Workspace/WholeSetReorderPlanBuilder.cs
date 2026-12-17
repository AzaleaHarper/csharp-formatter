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
    /// <summary>
    /// The plan for <paramref name="compilations"/>. The variants of
    /// <paramref name="inactiveCode"/> take part as compilations of their own, each judging only
    /// the code it alone compiles (#308); the references csf cannot rewrite there, and in the
    /// code no variant compiles, go to <paramref name="unboundReferences"/>. With a
    /// <paramref name="planCache"/>, a compilation instance the cache has planned under the same
    /// workspace-wide candidate names keeps its plan and skips both phases; the others are
    /// planned and stored (a warm session: the refresh of one file rebuilds its reverse cone and
    /// no other compilation).
    /// </summary>
    public static WholeSetReorderPlan Build(
        IReadOnlyList<ProjectCompilation> compilations,
        IReadOnlyList<ProjectLoadOutcome> loadOutcomes,
        InactiveCode? inactiveCode = null,
        ICollection<UnboundReference>? unboundReferences = null,
        ReorderPlanCache? planCache = null)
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

        // The cache's entry per compilation instance it has planned; null where the
        // compilation is new to it (a load, the reverse cone of a refresh, or no cache).
        var cached
            = CachedEntries(
                compilations,
                planCache);

        Parallel
            .For(
                0,
                compilations.Count,
                collectOptions,
                index =>
                    planners[index]
                        = cached[index]
                            ?.Planner
                            ?? CollectCandidatesFor(
                                compilations[index],
                                isGenerated));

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

        var namesFingerprint
            = planCache is null
                ? null
                : candidateNames
                    .Fingerprint();

        // A cached plan was gated under the candidate names of its own run. Under other names
        // (a candidate declared or removed since) the gate's pre-filter and its cross-
        // compilation keys would differ, and a planner that has run its gate cannot run it
        // again: every cached planner is replaced by a fresh collect, and the run gates
        // everything, as a run without a cache does.
        if (!CachedPlansApply(
            cached,
            namesFingerprint,
            anyCandidate))
        {
            Parallel
                .For(
                    0,
                    compilations.Count,
                    collectOptions,
                    index =>
                        {
                            if (cached[index] is not null)
                            {
                                planners[index]
                                    = CollectCandidatesFor(
                                        compilations[index],
                                        isGenerated);
                            }
                        });

            Array
                .Clear(
                    cached);
        }

        WorkspacePhaseTimers
            .Add(
                WorkspacePhase.ReorderCollect,
                collectTimestamp);

        // A variant can only add the members of families real code roots (#308), so with no
        // candidate anywhere its candidates are never asked for.
        var variantPlanners
            = VariantPlanners(
                inactiveCode?.Variants ?? [],
                isGenerated,
                anyCandidate,
                collectOptions);

        // #300: force every candidate's signature types to materialize HERE, single-
        // threaded, before the gate's parallel walks bind call sites against them from
        // many threads at once — see ReorderPlanner.PrewarmCandidateSignatures.
        foreach (var planner in planners
                .Concat(
                    variantPlanners))
        {
            planner
                .PrewarmCandidateSignatures();
        }

        var perCompilationPlans
            = new ReorderPlan[compilations.Count];

        var variantPlans
            = new ReorderPlan[variantPlanners.Length];

        var gateTimestamp
            = WorkspacePhaseTimers.Now();

        Parallel
            .For(
                0,
                compilations.Count,
                gateOptions,
                index =>
                    perCompilationPlans[index]
                        = cached[index]
                            ?.Plan
                            ?? planners[index]
                                .CompletePlan(
                                    candidateNames,
                                    anyCandidate));

        Parallel
            .For(
                0,
                variantPlanners.Length,
                gateOptions,
                index =>
                    variantPlans[index]
                        = variantPlanners[index]
                            .CompletePlan(
                                candidateNames,
                                anyCandidate));

        WorkspacePhaseTimers
            .Add(
                WorkspacePhase.ReorderGate,
                gateTimestamp);

        StorePlans(
            anyCandidate,
            cached,
            compilations,
            namesFingerprint,
            perCompilationPlans,
            planCache,
            planners);

        AddUnboundReferences(
            unboundReferences,
            variantPlanners);

        IReadOnlyList<ReorderPlan> everyPlan =
        [
            ..perCompilationPlans,
            ..variantPlans
        ];

        AddUnreachedReferences(
            unboundReferences,
            inactiveCode?.Unreached ?? [],
            everyPlan,
            compilations
                .SelectMany(
                    projectCompilation =>
                        projectCompilation
                            .Compilation
                            .SyntaxTrees));

        var wholeSetReorderPlan
            = WithoutFamiliesUncompiledCodeCouldCall(
                everyPlan,
                BuildFromPerCompilationPlans(
                    everyPlan),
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

    // The cache's entry for each compilation instance, or null: for every one without a cache.
    private static ReorderPlanCache.Entry?[] CachedEntries(
        IReadOnlyList<ProjectCompilation> compilations,
        ReorderPlanCache? planCache)
    {
        var cached
            = new ReorderPlanCache.Entry?[compilations.Count];

        if (planCache is null)
        {
            return cached;
        }

        for (
            int index = 0;
            index < compilations.Count;
            index++)
        {
            cached[index]
                = planCache
                    .Lookup(
                        compilations[index].Compilation);
        }

        return cached;
    }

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

    // True when every cached plan was gated under this run's candidate names and
    // any-candidate flag, so each stands for what its gate would produce now.
    private static bool CachedPlansApply(
        ReorderPlanCache.Entry?[] cached,
        string? namesFingerprint,
        bool anyCandidate)
        => cached
            .All(
                entry =>
                    entry is null
                    || entry.RanGate == anyCandidate
                        && string
                            .Equals(
                                entry.NamesFingerprint,
                                namesFingerprint,
                                StringComparison.Ordinal));

    // Stores the plan of every compilation gated in this run, and the run's counts.
    private static void StorePlans(
        bool anyCandidate,
        ReorderPlanCache.Entry?[] cached,
        IReadOnlyList<ProjectCompilation> compilations,
        string? namesFingerprint,
        ReorderPlan[] perCompilationPlans,
        ReorderPlanCache? planCache,
        ReorderPlanner[] planners)
    {
        if (planCache is null
            || namesFingerprint is null)
        {
            return;
        }

        var reusedCount
            = 0;

        for (
            int index = 0;
            index < compilations.Count;
            index++)
        {
            if (cached[index] is not null)
            {
                reusedCount++;

                continue;
            }

            planCache
                .Store(
                    compilations[index].Compilation,
                    new ReorderPlanCache.Entry(
                        namesFingerprint,
                        perCompilationPlans[index],
                        planners[index],
                        anyCandidate));
        }

        planCache
            .Record(
                compilations.Count - reusedCount,
                reusedCount);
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
        CSharpCompilation compilation,
        InactiveCode? inactiveCode = null,
        ICollection<UnboundReference>? unboundReferences = null)
    {
        var isGenerated
            = GeneratedTrees
                .Test(
                    compilation.SyntaxTrees);

        ReorderPlanner planner
            = new(
                compilation,
                isGenerated);

        planner
            .CollectCandidates();

        ReorderCandidateNames candidateNames
            = new();

        planner
            .ContributeCandidateNamesTo(
                candidateNames);

        var variantPlanners
            = VariantPlanners(
                inactiveCode?.Variants ?? [],
                isGenerated,
                planner.HasCandidates,
                PhaseOptions(
                    sequential: true));

        foreach (var variantPlanner in variantPlanners)
        {
            variantPlanner
                .PrewarmCandidateSignatures();
        }

        ReorderPlan[] perCompilationPlans =
        [
            planner
                .CompletePlan(
                    candidateNames,
                    planner.HasCandidates),
            ..variantPlanners
                .Select(
                    variantPlanner =>
                        variantPlanner
                            .CompletePlan(
                                candidateNames,
                                planner.HasCandidates))
        ];

        AddUnboundReferences(
            unboundReferences,
            variantPlanners);

        AddUnreachedReferences(
            unboundReferences,
            inactiveCode?.Unreached ?? [],
            perCompilationPlans,
            compilation.SyntaxTrees);

        return WithoutFamiliesUncompiledCodeCouldCall(
            perCompilationPlans,
            BuildFromPerCompilationPlans(
                perCompilationPlans),
            compilation.SyntaxTrees);
    }

    // Phase 1 for one compilation: build its planner and collect candidates, leaving the
    // safety gate for CompletePlan once the whole-set candidate count is known.
    // One planner per variant, its candidates collected when any real compilation has one.
    private static ReorderPlanner[] VariantPlanners(
        IReadOnlyList<InactiveCodeVariant> variants,
        Func<SyntaxTree, bool> isGenerated,
        bool anyCandidate,
        ParallelOptions collectOptions)
    {
        var variantPlanners
            = variants
                .Select(
                    variant =>
                        new ReorderPlanner(
                            variant.Compilation,
                            isGenerated,
                            variant.OnlyHere))
                .ToArray();

        if (anyCandidate)
        {
            Parallel
                .ForEach(
                    variantPlanners,
                    collectOptions,
                    planner => planner.CollectCandidates());
        }

        return variantPlanners;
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

    private static void AddUnboundReferences(
        ICollection<UnboundReference>? unboundReferences,
        IEnumerable<ReorderPlanner> variantPlanners)
    {
        if (unboundReferences is null)
        {
            return;
        }

        foreach (var unboundReference in variantPlanners
                .SelectMany(planner => planner.UnboundReferences))
        {
            unboundReferences
                .Add(
                    unboundReference);
        }
    }

    // Per branch no variant compiles, each family its code could call (UncompiledReferences):
    // csf cannot rewrite a call there, so the run reports the branch if it reorders the family.
    private static void AddUnreachedReferences(
        ICollection<UnboundReference>? unboundReferences,
        IReadOnlyList<UnreachedCode> unreached,
        IReadOnlyList<ReorderPlan> plans,
        IEnumerable<SyntaxTree> trees)
    {
        if (unboundReferences is null
            || unreached.Count == 0)
        {
            return;
        }

        var members
            = plans
                .SelectMany(plan => plan.MemberByFamilyKey)
                .DistinctBy(entry => entry.Key)
                .ToList();

        var aliasTargets
            = UncompiledCode
                .AliasTargets(
                    trees.ToList());

        foreach (var code in unreached)
        {
            var references
                = UncompiledCode
                    .InSpan(
                        code.Tree,
                        code.Span,
                        aliasTargets);

            foreach (var (familyKey, member) in members)
            {
                if (references.CouldReach(member))
                {
                    unboundReferences
                        .Add(
                            new UnboundReference(
                                code.Tree,
                                code
                                    .Span
                                    .Start,
                                UnboundReferenceKind.CompiledNowhere,
                                member
                                    .ToDisplayString(
                                        SymbolDisplayFormat.CSharpShortErrorMessageFormat),
                                [
                                    familyKey
                                ]));
                }
            }
        }
    }

    // Drops every family that a file no compilation parses could call (UncompiledCode): the
    // rewriter cannot fix a call there, so reordering the family would leave that call in the
    // old order. A family whose representative no plan names counts as called. Inactive #if
    // code is the variants' to bind (#308) and never drops a family.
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
