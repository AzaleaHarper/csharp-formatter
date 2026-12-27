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
    /// therefore serves as well. So do the families one of <paramref name="views"/> could
    /// call, each named in <paramref name="keptForViews"/>.
    /// </summary>
    public static WholeSetReorderPlan Build(
        IReadOnlyList<ProjectCompilation> compilations,
        IReadOnlyList<ProjectLoadOutcome> loadOutcomes,
        InactiveCode? inactiveCode = null,
        ICollection<UnboundReference>? unboundReferences = null,
        ReorderPlanCache? planCache = null,
        OutsideCallerHold? outsideCallerHold = null,
        IReadOnlyList<RazorView>? views = null,
        ICollection<KeptForView>? keptForViews = null)
    {
        // Which trees come from generated files (spec § 15), one test for the whole set:
        // only the safety gate asks, and GeneratedTrees reads nothing until it does.
        var isGenerated
            = GeneratedTrees.Test(
                compilations.SelectMany(
                    projectCompilation => projectCompilation
                        .Compilation
                        .SyntaxTrees));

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

        // Candidates are collected in every compilation before any gate runs: the gate
        // binds every reference, which is the dominant cost, and only ever blocks
        // candidates, so a set with none anywhere (the steady state of a formatted set)
        // skips it altogether.
        var collected
            = CollectCandidates(
                collectOptions,
                compilations,
                isGenerated,
                loadOutcomes,
                planCache);

        var planners
            = collected.Planners;

        WorkspacePhaseTimers.Add(
            WorkspacePhase.ReorderCollect,
            collectTimestamp);

        // A variant can only add the members of families real code roots, so with no
        // candidate anywhere its candidates are never asked for.
        var variantPlanners
            = VariantPlanners(
                inactiveCode?.Variants ?? [],
                isGenerated,
                collected.AnyCandidate,
                collectOptions);

        // Single-threaded, before the parallel gates bind calls against the signatures
        // (ReorderPlanner.PrewarmCandidateSignatures).
        foreach (var planner in planners.Concat(variantPlanners))
        {
            planner.PrewarmCandidateSignatures();
        }

        var gateTimestamp
            = WorkspacePhaseTimers.Now();

        var perCompilationPlans
            = PlansOf(
                collected,
                gateOptions,
                planners,
                collected.Cached);

        var variantPlans
            = PlansOf(
                collected,
                gateOptions,
                variantPlanners,
                cached: null);

        WorkspacePhaseTimers.Add(
            WorkspacePhase.ReorderGate,
            gateTimestamp);

        StorePlans(
            collected.AnyCandidate,
            collected.Cached,
            compilations,
            collected.NamesFingerprint,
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

        IReadOnlyList<ReorderPlanner> everyPlanner
            =
            [
                ..planners,
                ..variantPlanners,
            ];

        return WithoutUnsafeFamilies(
            compilations,
            everyPlan,
            everyPlanner,
            loadOutcomes,
            outsideCallerHold,
            perCompilationPlans,
            views ?? [],
            keptForViews);
    }

    // Collects the candidates of every compilation, or takes the planner the cache holds.
    private static Collected CollectCandidates(
        ParallelOptions collectOptions,
        IReadOnlyList<ProjectCompilation> compilations,
        Func<SyntaxTree, bool> isGenerated,
        IReadOnlyList<ProjectLoadOutcome> loadOutcomes,
        ReorderPlanCache? planCache)
    {
        var planners
            = new ReorderPlanner[compilations.Count];

        var unseenCallerPaths
            = ReorderEligibility.ProjectPathsWithUnseenCallers(loadOutcomes);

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

        return new Collected(
            anyCandidate,
            cached,
            candidateNames,
            namesFingerprint,
            planners);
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

    // Runs the gate of every planner that has no cached plan.
    private static ReorderPlan[] PlansOf(
        Collected collected,
        ParallelOptions gateOptions,
        ReorderPlanner[] planners,
        ReorderPlanCache.Entry?[]? cached)
    {
        var plans
            = new ReorderPlan[planners.Length];

        Parallel.For(
            0,
            planners.Length,
            gateOptions,
            index => plans[index]
                = cached
                    ?[index]
                    ?.Plan
                ?? planners[index].CompletePlan(
                    collected.CandidateNames,
                    collected.AnyCandidate));

        return plans;
    }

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

    // Intersects the plans and takes out every family that is not safe to reorder in the set
    // as a whole.
    private static WholeSetReorderPlan WithoutUnsafeFamilies(
        IReadOnlyList<ProjectCompilation> compilations,
        IReadOnlyList<ReorderPlan> everyPlan,
        IReadOnlyList<ReorderPlanner> everyPlanner,
        IReadOnlyList<ProjectLoadOutcome> loadOutcomes,
        OutsideCallerHold? outsideCallerHold,
        ReorderPlan[] perCompilationPlans,
        IReadOnlyList<RazorView> views,
        ICollection<KeptForView>? keptForViews)
    {
        // Everything that takes families out comes before the verifier, whose shadow then
        // holds the rewrites this run applies and no other.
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
                everyPlanner);

        wholeSetReorderPlan
            = WithoutFamiliesAViewCouldCall(
                keptForViews,
                everyPlan,
                wholeSetReorderPlan,
                compilations
                    .Select(
                        projectCompilation => projectCompilation.Compilation)
                    .ToList(),
                views);

        var reorderSafeProjectPaths
            = ReorderEligibility.ReorderSafeProjectPaths(loadOutcomes);

        // With every project sound, a family is reorderable whichever project declares it,
        // so the family-to-project attribution and its ambiguities are skipped.
        if (reorderSafeProjectPaths.Count != loadOutcomes.Count
            || loadOutcomes.Any(
                outcome => outcome.Soundness != ProjectSoundness.Sound))
        {
            wholeSetReorderPlan
                = ReorderEligibility.PruneToSafeProjects(
                    DeclaringProjectPathByFamilyKey(
                        compilations,
                        perCompilationPlans),
                    wholeSetReorderPlan,
                    reorderSafeProjectPaths);
        }

        wholeSetReorderPlan
            = WithoutFamiliesThatWouldConflict(
                wholeSetReorderPlan,
                everyPlanner);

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
                    = WithoutFamiliesThatWouldConflict(
                        PrunePlanBy(
                            blockedByVerifier,
                            wholeSetReorderPlan),
                        everyPlanner);
            }
        }

        return wholeSetReorderPlan;
    }

    // Drops every family that a Razor view could call (RazorViews), which csf does not rewrite.
    // The views are read only when there is something to reorder.
    private static WholeSetReorderPlan WithoutFamiliesAViewCouldCall(
        ICollection<KeptForView>? keptForViews,
        IReadOnlyList<ReorderPlan> perCompilationPlans,
        WholeSetReorderPlan plan,
        IReadOnlyList<CSharpCompilation> projects,
        IReadOnlyList<RazorView> views)
    {
        if (plan.IsEmpty)
        {
            return plan;
        }

        var viewReferences
            = RazorViews.Read(
                projects,
                views);

        // Every member of a family: a view may see an implementation and not the interface
        // that stands for it.
        var membersOf
            = perCompilationPlans
                .SelectMany(
                    perCompilationPlan => perCompilationPlan.FamilyKeyOf)
                .ToLookup(
                    member => member.Value,
                    member => member.Key,
                    StringComparer.Ordinal);

        HashSet<string> called
            = new(StringComparer.Ordinal);

        foreach (var familyKey in plan
            .FamilyKeys
            .Order(StringComparer.Ordinal))
        {
            // No plan says what the family is, so nothing says that no view calls it.
            if (!membersOf.Contains(familyKey)
                && viewReferences.Count > 0)
            {
                called.Add(familyKey);

                continue;
            }

            foreach (var (path, references) in viewReferences)
            {
                if (membersOf[familyKey].FirstOrDefault(
                    references.CouldReach) is not { } member)
                {
                    continue;
                }

                called.Add(familyKey);

                keptForViews?.Add(
                    new KeptForView(
                        NameOf(member),
                        path));

                break;
            }
        }

        return called.Count == 0
            ? plan
            : PrunePlanBy(
                called,
                plan);
    }

    // `Labels.Between`, a constructor as `new Box`, an indexer as `Grid[]`.
    private static string NameOf(
        ISymbol member)
        => member switch
        {
            IMethodSymbol
            {
                MethodKind: MethodKind.Constructor,
            } => $"new {member.ContainingType.Name}",
            IPropertySymbol
            {
                IsIndexer: true,
            } => $"{member.ContainingType.Name}[]",

            {
                ContainingType: { } type,
            } => $"{type.Name}.{member.Name}",
            _ => member.Name,
        };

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

    private static bool IsPlanVerificationRequested()
        => string.Equals(
            Environment.GetEnvironmentVariable("CSF_VERIFY_PLAN"),
            "1",
            StringComparison.Ordinal);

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

        IReadOnlyList<ReorderPlanner> everyPlanner
            =
            [
                planner,
                ..variantPlanners,
            ];

        return WithoutFamiliesThatWouldConflict(
            WithoutFamiliesOutsideCodeCanCall(
                outsideCallerHold,
                WithoutFamiliesUncompiledCodeCouldCall(
                    perCompilationPlans,
                    BuildFromPerCompilationPlans(perCompilationPlans),
                    compilation.SyntaxTrees),
                everyPlanner),
            everyPlanner);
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

    // The families whose sorted signatures do not go together (ReorderConflicts) keep their
    // order. Asked last, of the plan as it would be applied, and again until nothing is found:
    // a family that stays as written can stand in the way of another.
    private static WholeSetReorderPlan WithoutFamiliesThatWouldConflict(
        WholeSetReorderPlan plan,
        IReadOnlyList<ReorderPlanner> planners)
    {
        while (!plan.IsEmpty)
        {
            var conflicting
                = ReorderConflicts.In(
                    plan,
                    planners);

            if (conflicting.Count == 0)
            {
                break;
            }

            foreach (var familyKey in conflicting.Where(
                ReorderPlanner.DiagMatchesText))
            {
                DiagLine(
                    $"family DROPPED (sorted, it would clash with another member or part from its interface): {familyKey}");
            }

            plan
                = plan.Without(conflicting);
        }

        return plan;
    }

    // The `internal` value of csf_reorder_parameters (OutsideCallerHold): the plan without
    // the families that code outside the repository can call, each named to the hold. Asked
    // of the gated plan, so the hold names families every caller csf sees could be rewritten
    // for, and of every planner, since a family's members can lie in several compilations
    // and one public member holds them all. A family that no longer fits beside a held one
    // leaves the plan in the step after this one (WithoutFamiliesThatWouldConflict).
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

        foreach (var planner in planners)
        {
            planner.ContributeOutsideCallableFamilyKeysTo(outsideCallable);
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

        return PrunePlanBy(
            held,
            plan);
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
                = Representative(
                    familyKey,
                    perCompilationPlans);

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

    // The member that stands for a family in the first plan that names it.
    private static ISymbol? Representative(
        string familyKey,
        IReadOnlyList<ReorderPlan> perCompilationPlans)
        => perCompilationPlans
            .Select(
                perCompilationPlan => perCompilationPlan
                    .MemberByFamilyKey
                    .GetValueOrDefault(familyKey))
            .FirstOrDefault(member => member is not null);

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

    /// <summary>
    /// The candidates of every compilation: its planner, the cache's entry it came from, if
    /// any, and the names of all candidates, with the fingerprint a cached plan is kept under.
    /// </summary>
    private sealed record Collected(
        bool AnyCandidate,
        ReorderPlanCache.Entry?[] Cached,
        ReorderCandidateNames CandidateNames,
        string? NamesFingerprint,
        ReorderPlanner[] Planners);
}
