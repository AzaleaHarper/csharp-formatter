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
    /// the code it alone compiles; the references csf cannot rewrite there, and in the
    /// code no variant compiles, go to <paramref name="unboundReferences"/>. With a
    /// <paramref name="planCache"/>, a compilation instance the cache has planned under the same
    /// workspace-wide candidate names keeps its plan and skips both phases; the others are
    /// planned and stored (a warm session: the refresh of one file rebuilds its reverse cone and
    /// no other compilation). With an <paramref name="outsideCallerHold"/>, the families that
    /// code outside the repository can call leave the finished plan, which a cached plan
    /// therefore serves as well.
    /// </summary>
    public static WholeSetReorderPlan Build(
        IReadOnlyList<ProjectCompilation> compilations,
        IReadOnlyList<ProjectLoadOutcome> loadOutcomes,
        InactiveCode? inactiveCode = null,
        ICollection<UnboundReference>? unboundReferences = null,
        ReorderPlanCache? planCache = null,
        OutsideCallerHold? outsideCallerHold = null)
    {
        // Candidates are collected in every compilation before any gate runs: the gate
        // binds every reference, which is the dominant cost, and only ever blocks
        // candidates, so a set with none anywhere (the steady state of a formatted set)
        // skips it altogether.
        var planners
            = new ReorderPlanner[compilations.Count];

        // Which trees come from generated files (spec § 15), one test for the whole set:
        // only the safety gate asks, and GeneratedTrees reads nothing until it does.
        var isGenerated
            = GeneratedTrees.Test(
                compilations.SelectMany(
                    projectCompilation => projectCompilation
                        .Compilation
                        .SyntaxTrees));

        var unseenCallerPaths
            = ReorderEligibility.ProjectPathsWithUnseenCallers(loadOutcomes);

        var collectTimestamp
            = WorkspacePhaseTimers.Now();

        // Collection runs sequentially: it walks base and interface chains through symbols
        // the compilations share (project references, PE references), and first touches
        // from many threads at once can leave Roslyn's shared lazy state unresolvable for
        // the rest of the run, so the plan would differ between identical runs. By gate time
        // the declaration graph is materialized and the gate, the expensive phase, stays
        // parallel. CSF_REORDER_SEQ overrides for diagnosis: `1` serializes both phases,
        // `gate` just the gate, `0` neither.
        var sequentialMode
            = Environment.GetEnvironmentVariable("CSF_REORDER_SEQ");

        var collectOptions
            = PhaseOptions(
                sequentialMode is not ("0" or "gate"));

        var gateOptions
            = PhaseOptions(
                sequentialMode is "1" or "gate");

        var cached
            = CachedEntries(
                compilations,
                planCache);

        ReorderPlanner CollectFor(
            int index)
            => CollectCandidatesFor(
                compilations[index],
                isGenerated,
                callersSeen: !unseenCallerPaths.Contains(
                    compilations[index]
                        .Project
                        .ProjectFilePath));

        Parallel.For(
            0,
            compilations.Count,
            collectOptions,
            index => planners[index]
                = cached[index]?.Planner
                ?? CollectFor(index));

        var anyCandidate
            = planners.Any(planner => planner.HasCandidates);

        // Workspace-wide, because a compilation's gate must recognise references to
        // candidates other compilations own.
        var candidateNames
            = WorkspaceCandidateNames(planners);

        var namesFingerprint
            = planCache is null
            ? null
            : candidateNames.Fingerprint();

        // A cached plan was gated under the candidate names of its own run. Under other names
        // (a candidate declared or removed since) the gate's pre-filter and its cross-
        // compilation keys would differ, and a planner that has run its gate cannot run it
        // again: every cached planner is replaced by a fresh collect, and the run gates
        // everything, as a run without a cache does.
        if (!CachedPlansApply(
            anyCandidate,
            cached,
            namesFingerprint))
        {
            Parallel.For(
                0,
                compilations.Count,
                collectOptions,
                index =>
                {
                    if (cached[index] is not null)
                    {
                        planners[index]
                            = CollectFor(index);
                    }
                });

            Array.Clear(cached);
        }

        WorkspacePhaseTimers.Add(
            WorkspacePhase.ReorderCollect,
            collectTimestamp);

        // A variant can only add the members of families real code roots, so with no
        // candidate anywhere its candidates are never asked for.
        var variantPlanners
            = VariantPlanners(
                inactiveCode?.Variants ?? [],
                isGenerated,
                anyCandidate,
                collectOptions);

        // Single-threaded, before the parallel gates bind calls against the signatures
        // (ReorderPlanner.PrewarmCandidateSignatures).
        foreach (var planner in planners.Concat(variantPlanners))
        {
            planner.PrewarmCandidateSignatures();
        }

        var perCompilationPlans
            = new ReorderPlan[compilations.Count];

        var variantPlans
            = new ReorderPlan[variantPlanners.Length];

        var gateTimestamp
            = WorkspacePhaseTimers.Now();

        Parallel.For(
            0,
            compilations.Count,
            gateOptions,
            index => perCompilationPlans[index]
                = cached[index]?.Plan
                ?? planners[index].CompletePlan(
                    candidateNames,
                    anyCandidate));

        Parallel.For(
            0,
            variantPlanners.Length,
            gateOptions,
            index => variantPlans[index]
                = variantPlanners[index].CompletePlan(
                    candidateNames,
                    anyCandidate));

        WorkspacePhaseTimers.Add(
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

        IReadOnlyList<ReorderPlan> everyPlan
            =
            [
                ..perCompilationPlans,
                ..variantPlans,
            ];

        AddUnreachedReferences(
            unboundReferences,
            inactiveCode?.Unreached ?? [],
            everyPlan,
            compilations.SelectMany(
                projectCompilation => projectCompilation
                    .Compilation
                    .SyntaxTrees));

        // The hold comes before the verifier, whose shadow then holds the rewrites this run
        // applies and no other.
        var wholeSetReorderPlan
            = WithoutFamiliesOutsideCodeCanCall(
                outsideCallerHold,
                WithoutFamiliesUncompiledCodeCouldCall(
                    everyPlan,
                    BuildFromPerCompilationPlans(everyPlan),
                    compilations.SelectMany(
                        projectCompilation => projectCompilation
                            .Compilation
                            .SyntaxTrees)),
                [
                    ..planners,
                    ..variantPlanners,
                ]);

        // Opt-in (CSF_VERIFY_PLAN=1): a full GetDiagnostics per project adds minutes to a
        // cold pre-pass on a large set. Turn it on in CI or when adopting csf on an
        // unfamiliar codebase; when it flags a shape the static gates miss, teach them it.
        if (IsPlanVerificationRequested())
        {
            var blockedByVerifier
                = PlanVerifier.FamiliesIntroducingNewErrors(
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
            = ReorderEligibility.ReorderSafeProjectPaths(loadOutcomes);

        // With every project sound, a family is reorderable whichever project declares it,
        // so the family-to-project attribution and its ambiguities are skipped.
        if (reorderSafeProjectPaths.Count == loadOutcomes.Count
            && loadOutcomes.All(
                outcome => outcome.Soundness == ProjectSoundness.Sound))
        {
            return wholeSetReorderPlan;
        }

        var declaringProjectPathByFamilyKey
            = DeclaringProjectPathByFamilyKey(
                compilations,
                perCompilationPlans);

        return ReorderEligibility.PruneToSafeProjects(
            declaringProjectPathByFamilyKey,
            wholeSetReorderPlan,
            reorderSafeProjectPaths);
    }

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

        for (int index = 0;
             index < compilations.Count;
             index++)
        {
            cached[index]
                = planCache.Lookup(compilations[index].Compilation);
        }

        return cached;
    }

    private static ReorderPlanner CollectCandidatesFor(
        ProjectCompilation projectCompilation,
        Func<SyntaxTree, bool> isGenerated,
        bool callersSeen)
    {
        ReorderPlanner reorderPlanner
            = new(
                compilation: projectCompilation.Compilation,
                callersSeen: callersSeen,
                isGenerated: isGenerated);

        reorderPlanner.CollectCandidates();

        return reorderPlanner;
    }

    private static ReorderCandidateNames WorkspaceCandidateNames(
        IReadOnlyList<ReorderPlanner> planners)
    {
        ReorderCandidateNames reorderCandidateNames
            = new();

        foreach (var planner in planners)
        {
            planner.ContributeCandidateNamesTo(reorderCandidateNames);
        }

        return reorderCandidateNames;
    }

    // True when every cached plan was gated under this run's candidate names and
    // any-candidate flag, so each stands for what its gate would produce in this run.
    private static bool CachedPlansApply(
        bool anyCandidate,
        ReorderPlanCache.Entry?[] cached,
        string? namesFingerprint)
        => cached.All(
            entry => entry is null
                || entry.RanGate == anyCandidate
                    && string.Equals(
                        entry.NamesFingerprint,
                        namesFingerprint,
                        StringComparison.Ordinal));

    private static void StorePlans(
        bool anyCandidate,
        ReorderPlanCache.Entry?[] cached,
        IReadOnlyList<ProjectCompilation> compilations,
        string? namesFingerprint,
        ReorderPlan[] perCompilationPlans,
        ReorderPlanCache? planCache,
        ReorderPlanner[] planners)
    {
        if (planCache is null || namesFingerprint is null)
        {
            return;
        }

        var reusedCount
            = 0;

        for (int index = 0;
             index < compilations.Count;
             index++)
        {
            if (cached[index] is not null)
            {
                reusedCount++;

                continue;
            }

            planCache.Store(
                compilations[index].Compilation,
                new ReorderPlanCache.Entry(
                    namesFingerprint,
                    perCompilationPlans[index],
                    planners[index],
                    anyCandidate));
        }

        planCache.Record(
            compilations.Count - reusedCount,
            reusedCount);
    }

    private static bool IsPlanVerificationRequested()
        => string.Equals(
            Environment.GetEnvironmentVariable("CSF_VERIFY_PLAN"),
            "1",
            StringComparison.Ordinal);

    // A family's representative member, source or metadata symbol, names its declaring
    // assembly; the loaded compilations map that name to a project path.
    private static Dictionary<string, string> DeclaringProjectPathByFamilyKey(
        IReadOnlyList<ProjectCompilation> compilations,
        IReadOnlyList<ReorderPlan> perCompilationPlans)
    {
        Dictionary<string, string> projectPathByAssemblyName
            = new(StringComparer.Ordinal);

        HashSet<string> ambiguousAssemblyNames
            = new(StringComparer.Ordinal);

        foreach (var projectCompilation in compilations)
        {
            var assemblyName
                = projectCompilation
                    .Compilation
                    .AssemblyName;

            if (assemblyName is null)
            {
                continue;
            }

            if (projectPathByAssemblyName.TryGetValue(
                assemblyName,
                out var existingPath))
            {
                if (!string.Equals(
                    existingPath,
                    projectCompilation
                        .Project
                        .ProjectFilePath,
                    StringComparison.Ordinal))
                {
                    // Two projects share an assembly name, so neither can be proven to
                    // declare a family: no attribution, and the prune freezes the family.
                    ambiguousAssemblyNames.Add(assemblyName);
                }

                continue;
            }

            projectPathByAssemblyName[assemblyName]
                = projectCompilation
                    .Project
                    .ProjectFilePath;
        }

        Dictionary<string, string> declaringProjectPathByFamilyKey
            = new(StringComparer.Ordinal);

        foreach (var plan in perCompilationPlans)
        {
            foreach (var (familyKey, member) in plan.MemberByFamilyKey)
            {
                if (declaringProjectPathByFamilyKey.ContainsKey(familyKey))
                {
                    continue;
                }

                var assemblyName
                    = member.ContainingAssembly?.Name;

                if (assemblyName is not null
                    && !ambiguousAssemblyNames.Contains(assemblyName)
                    && projectPathByAssemblyName.TryGetValue(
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

    /// <summary>The plan for the files alone, with no workspace: one compilation and its variants.</summary>
    public static WholeSetReorderPlan BuildFromSingleCompilation(
        CSharpCompilation compilation,
        InactiveCode? inactiveCode = null,
        OutsideCallerHold? outsideCallerHold = null,
        ICollection<UnboundReference>? unboundReferences = null)
    {
        var isGenerated
            = GeneratedTrees.Test(compilation.SyntaxTrees);

        ReorderPlanner planner
            = new(
                compilation: compilation,
                isGenerated: isGenerated);

        planner.CollectCandidates();

        ReorderCandidateNames candidateNames
            = new();

        planner.ContributeCandidateNamesTo(candidateNames);

        var variantPlanners
            = VariantPlanners(
                inactiveCode?.Variants ?? [],
                isGenerated,
                planner.HasCandidates,
                PhaseOptions(sequential: true));

        foreach (var variantPlanner in variantPlanners)
        {
            variantPlanner.PrewarmCandidateSignatures();
        }

        ReorderPlan[] perCompilationPlans
            =
            [
                planner.CompletePlan(
                    candidateNames,
                    planner.HasCandidates),
                ..variantPlanners.Select(
                    variantPlanner => variantPlanner.CompletePlan(
                        candidateNames,
                        planner.HasCandidates)),
            ];

        AddUnboundReferences(
            unboundReferences,
            variantPlanners);

        AddUnreachedReferences(
            unboundReferences,
            inactiveCode?.Unreached ?? [],
            perCompilationPlans,
            compilation.SyntaxTrees);

        return WithoutFamiliesOutsideCodeCanCall(
            outsideCallerHold,
            WithoutFamiliesUncompiledCodeCouldCall(
                perCompilationPlans,
                BuildFromPerCompilationPlans(perCompilationPlans),
                compilation.SyntaxTrees),
            [
                planner,
                ..variantPlanners,
            ]);
    }

    // One planner per variant, its candidates collected only when a real compilation has
    // one: a variant can only add members to families real code roots.
    private static ReorderPlanner[] VariantPlanners(
        IReadOnlyList<InactiveCodeVariant> variants,
        Func<SyntaxTree, bool> isGenerated,
        bool anyCandidate,
        ParallelOptions collectOptions)
    {
        var variantPlanners
            = variants
                .Select(
                    variant => new ReorderPlanner(
                        compilation: variant.Compilation,
                        isGenerated: isGenerated,
                        onlyHere: variant.OnlyHere))
                .ToArray();

        if (anyCandidate)
        {
            Parallel.ForEach(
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

        foreach (var unboundReference in variantPlanners.SelectMany(
            planner => planner.UnboundReferences))
        {
            unboundReferences.Add(unboundReference);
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
            = UncompiledCode.AliasTargets(trees.ToList());

        foreach (var code in unreached)
        {
            var references
                = UncompiledCode.InSpan(
                    code.Tree,
                    code.Span,
                    aliasTargets);

            foreach (var (familyKey, member) in members)
            {
                if (references.CouldReach(member))
                {
                    unboundReferences.Add(
                        new UnboundReference(
                            code.Tree,
                            code
                                .Span
                                .Start,
                            UnboundReferenceKind.CompiledNowhere,
                            member.ToDisplayString(
                                SymbolDisplayFormat
                                    .CSharpShortErrorMessageFormat),
                            [
                                familyKey,
                            ]));
                }
            }
        }
    }

    // The `internal` value of csf_reorder_parameters (OutsideCallerHold): the plan without
    // the families that code outside the repository can call, each named to the hold. Asked
    // of the gated plan, so the hold names families every caller csf sees could be rewritten
    // for, and of every planner, since a family's members can lie in several compilations
    // and one public member holds them all. Sound after the gate: the gate tests each
    // candidate against its siblings as written, so no family's reorder relies on another's,
    // but for the families a type ties together (ReorderPlanner.ContributeTiedFamiliesTo),
    // which therefore leave the plan with the one they are tied to.
    private static WholeSetReorderPlan WithoutFamiliesOutsideCodeCanCall(
        OutsideCallerHold? outsideCallerHold,
        WholeSetReorderPlan plan,
        IReadOnlyList<ReorderPlanner> planners)
    {
        if (outsideCallerHold is null)
        {
            return plan;
        }

        HashSet<string> outsideCallable
            = new(StringComparer.Ordinal);

        HashSet<(string InterfaceMember, string Implementation)> ties
            = [];

        foreach (var planner in planners)
        {
            planner.ContributeOutsideCallableFamilyKeysTo(outsideCallable);

            planner.ContributeTiedFamiliesTo(ties);
        }

        HashSet<string> held
            = new(StringComparer.Ordinal);

        foreach (var familyKey in plan.FamilyKeys)
        {
            if (!outsideCallable.Contains(familyKey))
            {
                continue;
            }

            held.Add(familyKey);

            outsideCallerHold.Keep(familyKey);

            if (ReorderPlanner.DiagMatchesText(familyKey))
            {
                DiagLine(
                    $"family DROPPED (code outside the repository can call it): {familyKey}");
            }
        }

        HoldFamiliesTiedToAHeldOne(
            held,
            ties);

        return PrunePlanBy(
            held,
            plan);
    }

    // To a fixed point: a family tied to a held one is held, and so is one tied to that.
    // A tied family the plan does not hold is passed through, since it keeps its order too.
    private static void HoldFamiliesTiedToAHeldOne(
        HashSet<string> held,
        HashSet<(string InterfaceMember, string Implementation)> ties)
    {
        var grew
            = true;

        while (grew)
        {
            grew
                = false;

            foreach (var (interfaceMember, implementation) in ties)
            {
                foreach (var (heldKey, tiedKey) in new[]
                    {
                        (interfaceMember,
                         implementation),
                        (implementation,
                         interfaceMember),
                    })
                {
                    if (!held.Contains(heldKey)
                        || !held.Add(tiedKey))
                    {
                        continue;
                    }

                    grew
                        = true;

                    if (ReorderPlanner.DiagMatchesText(tiedKey))
                    {
                        DiagLine(
                            $"family DROPPED (tied to {heldKey}, which code outside the repository can call): {tiedKey}");
                    }
                }
            }
        }
    }

    // Drops every family that a file no compilation parses could call (UncompiledCode): the
    // rewriter cannot fix a call there, so reordering the family would leave that call in the
    // old order. A family whose representative no plan names counts as called. Inactive #if
    // code is the variants' to bind and never drops a family.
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
            = UncompiledCode.In(trees);

        HashSet<string> called
            = new(StringComparer.Ordinal);

        foreach (var familyKey in plan.FamilyKeys)
        {
            var representative
                = perCompilationPlans
                    .Select(
                        perCompilationPlan => perCompilationPlan
                            .MemberByFamilyKey
                            .GetValueOrDefault(familyKey))
                    .FirstOrDefault(member => member is not null);

            if (representative is null
                || references.CouldReach(representative))
            {
                called.Add(familyKey);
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
            = new(StringComparer.Ordinal);

        foreach (var familyKey in plan.FamilyKeys)
        {
            if (blockedFamilyKeys.Contains(familyKey))
            {
                continue;
            }

            var permutation
                = plan.PermutationForFamilyKey(familyKey);

            if (permutation is null)
            {
                continue;
            }

            keptPermutations[familyKey]
                = permutation;
        }

        return new WholeSetReorderPlan(keptPermutations);
    }

    private static WholeSetReorderPlan BuildFromPerCompilationPlans(
        IReadOnlyList<ReorderPlan> perCompilationPlans)
    {
        var universalConsidered
            = UniversalConsidered(perCompilationPlans);

        if (universalConsidered.Count == 0)
        {
            return WholeSetReorderPlan.Empty;
        }

        var crossCompilationBlocked
            = CrossCompilationBlocked(
                perCompilationPlans,
                universalConsidered);

        Dictionary<string, int[]> keptPermutations
            = new(StringComparer.Ordinal);

        foreach (string familyKey in universalConsidered)
        {
            AddIfKept(
                crossCompilationBlocked,
                familyKey,
                keptPermutations,
                perCompilationPlans);
        }

        return new WholeSetReorderPlan(keptPermutations);
    }

    private static HashSet<string> UniversalConsidered(
        IReadOnlyList<ReorderPlan> perCompilationPlans)
    {
        HashSet<string> considered
            = new(StringComparer.Ordinal);

        foreach (var plan in perCompilationPlans)
        {
            considered.UnionWith(plan.ConsideredFamilyKeys);
        }

        return considered;
    }

    // A compilation that considers a family blocks it through its own gate; this is the
    // only way a reference in a compilation that does not consider it can.
    private static HashSet<string> CrossCompilationBlocked(
        IReadOnlyList<ReorderPlan> perCompilationPlans,
        HashSet<string> universalConsidered)
    {
        HashSet<string> blocked
            = new(StringComparer.Ordinal);

        foreach (var plan in perCompilationPlans)
        {
            foreach (var familyKey in plan.UnrewritableReferenceFamilyKeys)
            {
                if (!universalConsidered.Contains(familyKey))
                {
                    continue;
                }

                if (plan
                    .ConsideredFamilyKeys
                    .Contains(familyKey))
                {
                    continue;
                }

                blocked.Add(familyKey);
            }
        }

        return blocked;
    }

    private static void AddIfKept(
        HashSet<string> crossCompilationBlocked,
        string familyKey,
        Dictionary<string, int[]> keptPermutations,
        IReadOnlyList<ReorderPlan> perCompilationPlans)
    {
        var diagMatch
            = ReorderPlanner.DiagMatchesText(familyKey);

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
                $"family KEPT perm=[{string.Join(
                    ',',
                    permutation)}]: {familyKey}");
        }

        keptPermutations[familyKey]
            = permutation;
    }

    // ReorderPlanner.Diag's sibling for the intersection, which has no one compilation to
    // prefix with.
    private static void DiagLine(
        string message)
        => Console.Error
            .WriteLine($"[reorder-diag] (intersection): {message}");

    // Every compilation that considered the family must have kept it, with one permutation.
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
                .Contains(familyKey))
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
                = plan.Permutations[member];

            if (agreed is null)
            {
                agreed
                    = planPermutation;

                continue;
            }

            if (!agreed.SequenceEqual(planPermutation))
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
}
