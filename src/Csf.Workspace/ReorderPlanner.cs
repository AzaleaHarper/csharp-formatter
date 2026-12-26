using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Workspace;

/// <summary>
/// Builds one compilation's part of the whole-set reorder plan: the permutation of each
/// method, constructor, local function or indexer that <see cref="ParameterReorder"/>
/// would reorder, less every candidate some reference to it blocks. A resolved call is
/// always rewritable (named arguments bind in any order); a method group, a
/// <c>nameof</c>, a dynamic or unresolved call is not, and blocks.
/// </summary>
internal sealed partial class ReorderPlanner
{
    // CSF_REORDER_DIAG, comma-separated substrings: every plan decision on a symbol or
    // family key whose name contains one is written to stderr as a `[reorder-diag]` line,
    // so that two runs' lines diffed show where a verdict flipped.
    internal static readonly string[]? DiagFilter
        = Environment.GetEnvironmentVariable("CSF_REORDER_DIAG") is
        {
            Length: > 0,
        } filter
        ? filter.Split(
            ',',
            StringSplitOptions.RemoveEmptyEntries
                | StringSplitOptions.TrimEntries)
        : null;

    private readonly ArgumentSlots _argumentSlots
        = new();

    private readonly HashSet<ISymbol> _blocked
        = new(SymbolEqualityComparer.Default);

    // False for a project some caller csf never saw could call into
    // (ReorderEligibility.ProjectPathsWithUnseenCallers): every family it takes part in keeps
    // its order, here and in every other compilation.
    private readonly bool _callersSeen;

    // The whole workspace's, set by CompletePlan before any gate walk.
    private ReorderCandidateNames _candidateNames
        = new();

    // Every member of a signature family is recorded, so that its own declaration is
    // rewritten, with the family root's permutation, so that a call to any member reorders
    // the same way.
    private readonly Dictionary<ISymbol, int[]> _candidates
        = new(SymbolEqualityComparer.Default);

    // As collected, before the gate pruned _candidates: a planner kept between runs is asked
    // what it declared after its gate has run.
    private ISymbol[]? _collectedCandidates;

    private readonly CSharpCompilation _compilation;

    // A signature family reorders whole or not at all: a partly reordered family no longer
    // compiles, and a second pass would oscillate its order.
    private readonly Dictionary<ISymbol, ISymbol> _familyRootOf
        = new(SymbolEqualityComparer.Default);

    // Which trees are generated files (spec § 15); null tests by name and header alone.
    private readonly Func<SyntaxTree, bool>? _isGenerated;

    // In a variant compilation, per tree the code that only it compiles; null in a real one.
    // The gate inspects every node of a variant too: a build with other symbols can bind code
    // that every build compiles to another member, as a method group no call rewrites.
    private readonly IReadOnlyDictionary<SyntaxTree, IReadOnlyList<TextSpan>>?
        _onlyHere;

    private readonly List<UnboundReference> _unboundReferences
        = new();

    // Every using alias the compilation's trees declare, read on the first `typeof` that
    // could name one: `typeof(F)` under `using F = Filters;` names Filters.
    private HashSet<string>? _typeAliasNames;

    private HashSet<string>? _typeNamesReachingCandidates;

    // The permutation of each family a call reaches that another compilation owns, by
    // reorder target (PermutationReaching); null where nothing would move.
    private readonly Dictionary<ISymbol, int[]?> _permutationsReached
        = new(SymbolEqualityComparer.Default);

    // The families this compilation references unrewritably, its own and other
    // compilations': WholeSetReorderPlanBuilder blocks the candidates another compilation
    // owns through these keys.
    private readonly HashSet<string> _unrewritableReferenceFamilyKeys
        = new(StringComparer.Ordinal);

    public ReorderPlanner(
        CSharpCompilation compilation,
        bool callersSeen = true,
        Func<SyntaxTree, bool>? isGenerated = null,
        IReadOnlyDictionary<SyntaxTree, IReadOnlyList<TextSpan>>? onlyHere
            = null)
    {
        _compilation
            = compilation;

        _callersSeen
            = callersSeen;

        _isGenerated
            = isGenerated;

        _onlyHere
            = onlyHere;
    }

    internal IReadOnlyCollection<ISymbol> CollectedCandidates
        => _collectedCandidates
        ?? (IReadOnlyCollection<ISymbol>)_candidates.Keys;

    public bool HasCandidates
        => CollectedCandidates.Count > 0;

    private HashSet<string> TypeAliasNames
        => _typeAliasNames
            ??= _compilation
                .SyntaxTrees
                .SelectMany(
                    tree => tree
                        .GetRoot()
                        .DescendantNodes(
                            node => node is CompilationUnitSyntax
                                or BaseNamespaceDeclarationSyntax)
                        .OfType<UsingDirectiveSyntax>())
                .Select(
                    usingDirective => usingDirective.Alias
                        ?.Name
                        .Identifier
                        .ValueText)
                .OfType<string>()
                .ToHashSet(StringComparer.Ordinal);

    // Each type that declares a candidate, and each type of this compilation that inherits
    // from one (reflection over a type's public members sees what it inherits).
    private HashSet<string> TypeNamesReachingCandidates
    {
        get
        {
            if (_typeNamesReachingCandidates is { } names)
            {
                return names;
            }

            names
                = new(
                    _candidateNames.DeclaringTypeNames,
                    StringComparer.Ordinal);

            Stack<INamespaceOrTypeSymbol> pending
                = new();

            pending.Push(
                _compilation
                    .Assembly
                    .GlobalNamespace);

            while (pending.TryPop(out var container))
            {
                foreach (var member in container.GetMembers())
                {
                    if (member is not INamespaceOrTypeSymbol nested)
                    {
                        continue;
                    }

                    pending.Push(nested);

                    if (nested is INamedTypeSymbol type
                        && InheritsFromTypeNamed(
                            names,
                            type))
                    {
                        names.Add(type.Name);
                    }
                }
            }

            return _typeNamesReachingCandidates = names;
        }
    }

    /// <summary>
    /// The references in code only this variant compiles that bind to nothing even here. A
    /// name there never blocks; each is reported if a family it could reach is reordered.
    /// </summary>
    public IReadOnlyList<UnboundReference> UnboundReferences
        => _unboundReferences;

    /// <summary>
    /// The plan for one compilation on its own. The whole-set builder instead drives
    /// <see cref="CollectCandidates()"/> and <see cref="CompletePlan"/> separately, so
    /// that it can skip every gate when the whole set has no candidate.
    /// </summary>
    public ReorderPlan BuildPlan()
    {
        CollectCandidates();

        ReorderCandidateNames candidateNames
            = new();

        ContributeCandidateNamesTo(candidateNames);

        return CompletePlan(
            candidateNames,
            HasCandidates);
    }

    /// <summary>
    /// Completes the plan after <see cref="CollectCandidates()"/>. <paramref name="runGate"/>
    /// says whether any compilation of the set has a candidate: the gate only ever blocks,
    /// so with none the plan is empty without the walk that binds every reference. With
    /// one, every compilation walks, a candidate-less one too, since its references can
    /// block a candidate another owns.
    /// </summary>
    public ReorderPlan CompletePlan(
        ReorderCandidateNames candidateNames,
        bool runGate)
    {
        _candidateNames
            = candidateNames;

        var consideredFamilyKeys
            = ConsideredFamilyKeys();

        // Its own candidates drop below with every blocked root; a family another compilation
        // owns drops there, as one an unrewritable reference reaches does.
        if (!_callersSeen)
        {
            _blocked.UnionWith(_familyRootOf.Values);

            _unrewritableReferenceFamilyKeys.UnionWith(consideredFamilyKeys);
        }

        if (_candidates.Count == 0)
        {
            // No candidate here, yet a reference here can block one owned elsewhere, and so
            // can a member declared here that was excluded per member (a [Theory] override
            // of a root another project owns), which the owning compilation cannot see.
            if (runGate)
            {
                BlockHalfIncludedFamilies();

                foreach (SyntaxTree tree in _compilation.SyntaxTrees)
                {
                    if (TreeSkippedByTextPrefilter(tree))
                    {
                        continue;
                    }

                    ApplySafetyGate(tree);
                }
            }

            return new ReorderPlan(
                consideredFamilyKeys,
                FamilyKeyOf: new Dictionary<ISymbol, string>(
                    SymbolEqualityComparer.Default),
                MemberByFamilyKey: new Dictionary<string, ISymbol>(
                    StringComparer.Ordinal),
                Permutations: _candidates,
                UnrewritableReferenceFamilyKeys: _unrewritableReferenceFamilyKeys);
        }

        BlockFamiliesRootedInOwnCode();

        BlockHalfIncludedFamilies();

        foreach (SyntaxTree tree in _compilation.SyntaxTrees)
        {
            if (TreeSkippedByTextPrefilter(tree))
            {
                continue;
            }

            ApplySafetyGate(tree);
        }

        // A reference that binds to nothing blocks by name: it records the keys of every
        // candidate it could reach, and WholeSetReorderPlanBuilder drops a recorded family
        // only where another compilation owns it. A family this compilation owns drops here,
        // or its declaration is reordered next to a call in its own project that passes the
        // old order once it binds.
        foreach (ISymbol member in _candidates.Keys)
        {
            if (_unrewritableReferenceFamilyKeys.Contains(
                FamilyKey.Of(member)))
            {
                _blocked.Add(_familyRootOf[member]);
            }
        }

        var blockedMembers
            = _candidates
                .Keys
                .Where(
                    member => _blocked.Contains(_familyRootOf[member]))
                .ToList();

        foreach (ISymbol member in blockedMembers)
        {
            _candidates.Remove(member);
        }

        var (familyKeyOf,
             memberByFamilyKey)
            = SurvivorFamilyMaps();

        return new ReorderPlan(
            consideredFamilyKeys,
            FamilyKeyOf: familyKeyOf,
            MemberByFamilyKey: memberByFamilyKey,
            Permutations: _candidates,
            UnrewritableReferenceFamilyKeys: _unrewritableReferenceFamilyKeys);
    }

    // Blocked families included: `_familyRootOf` is never pruned.
    private HashSet<string> ConsideredFamilyKeys()
    {
        HashSet<string> keys
            = new(StringComparer.Ordinal);

        foreach (ISymbol familyRoot in _familyRootOf.Values)
        {
            keys.Add(
                FamilyKey.Of(familyRoot));
        }

        return keys;
    }

    // A method that is no candidate but shares a candidate's family root was excluded per
    // member (a [Theory] implementation of an interface member, say); reordered without it,
    // the interface declaration would no longer be implemented. The whole family blocks.
    private void BlockHalfIncludedFamilies()
    {
        // No early-out on an empty `_familyRootOf`: the member may belong to a family another
        // compilation owns, and BlockCandidateFamiliesLinkedTo records the key that blocks it
        // there whether or not this compilation has a candidate of its own.
        HashSet<ISymbol> candidateFamilyRoots
            = new(
                _familyRootOf.Values,
                SymbolEqualityComparer.Default);

        foreach (var namedTypeSymbol in InSourceNamedTypes())
        {
            foreach (var iMethodSymbol in namedTypeSymbol
                .GetMembers()
                .OfType<IMethodSymbol>())
            {
                if (_candidates.ContainsKey(iMethodSymbol.OriginalDefinition))
                {
                    continue;
                }

                BlockCandidateFamiliesLinkedTo(
                    candidateFamilyRoots,
                    iMethodSymbol);
            }
        }
    }

    // A fused method half-includes every family it links. The key is recorded whether or
    // not the root is local: the owning compilation cannot see this member.
    private void BlockCandidateFamiliesLinkedTo(
        HashSet<ISymbol> candidateFamilyRoots,
        IMethodSymbol method)
    {
        if (method
            .Parameters
            .Length
            < 2)
        {
            // A family shares one arity, so this member can belong to no candidate family.
            return;
        }

        if (IsAccessorOfACandidateIndexer(method))
        {
            // The indexer is the candidate, never its accessors, which would otherwise
            // half-include their own family.
            return;
        }

        if (!ParameterReorder.IsInSource(method))
        {
            return;
        }

        foreach (var familyRoot in ParameterReorder.LinkedFamilyRootsOf(method))
        {
            var rootDefinition
                = OwningIndexerOrSelf(familyRoot);

            if (DiagMatches(rootDefinition)
                || DiagMatches(method))
            {
                Diag(
                    $"half-included: non-candidate {method.Name} links root {rootDefinition.Name}; locally-blocked={candidateFamilyRoots
                        .Contains(rootDefinition)}");
            }

            if (candidateFamilyRoots.Contains(rootDefinition))
            {
                _blocked.Add(rootDefinition);
            }

            _unrewritableReferenceFamilyKeys.Add(
                FamilyKey.Of(rootDefinition));
        }
    }

    private bool IsAccessorOfACandidateIndexer(
        IMethodSymbol method)
        => method.AssociatedSymbol is IPropertySymbol
        {
            IsIndexer: true,
        } owningIndexer
        && _candidates.ContainsKey(owningIndexer.OriginalDefinition);

    private static ISymbol OwningIndexerOrSelf(
        IMethodSymbol accessorRoot)
        => accessorRoot.AssociatedSymbol is IPropertySymbol owningIndexer
        ? owningIndexer.OriginalDefinition
        : accessorRoot.OriginalDefinition;

    // The symbol's own or its containing type's name, against DiagFilter.
    private static bool DiagMatches(
        ISymbol? symbol)
        => symbol is not null
        && (DiagMatchesText(symbol.Name)
            || symbol.ContainingType is { } containingType
                && DiagMatchesText(containingType.Name));

    private void Diag(
        string message)
        => Console.Error
            .WriteLine(
                $"[reorder-diag] {_compilation.AssemblyName}: {message}");

    // A family whose root only this variant compiles is not reordered: its callers may sit
    // in another project's inactive code, which no variant of this project binds. Its
    // members are held back in every compilation, where each may root a family of its own.
    private void BlockFamiliesRootedInOwnCode()
    {
        if (_onlyHere is null)
        {
            return;
        }

        foreach (var (member, familyRoot) in _familyRootOf)
        {
            if (!IsDeclaredOnlyHere(familyRoot))
            {
                continue;
            }

            _blocked.Add(familyRoot);

            _unrewritableReferenceFamilyKeys.Add(
                FamilyKey.Of(member));
        }
    }

    private bool IsDeclaredOnlyHere(
        ISymbol symbol)
        => symbol
            .DeclaringSyntaxReferences
            .Any(
                reference => IsOnlyHere(
                    reference.SyntaxTree,
                    reference.Span));

    // In a variant compilation, whether `span` of `tree` is code only it compiles.
    private bool IsOnlyHere(
        SyntaxTree tree,
        TextSpan span)
        => _onlyHere is not null
        && _onlyHere.TryGetValue(
            tree,
            out var spans)
        && spans.Any(
            onlyHere => onlyHere.Contains(span));

    private (Dictionary<ISymbol, string> FamilyKeyOf, Dictionary<string, ISymbol> MemberByFamilyKey) SurvivorFamilyMaps()
    {
        Dictionary<ISymbol, string> familyKeyOf
            = new(SymbolEqualityComparer.Default);

        Dictionary<string, ISymbol> memberByFamilyKey
            = new(StringComparer.Ordinal);

        foreach (ISymbol member in _candidates.Keys)
        {
            var familyKey
                = FamilyKey.Of(_familyRootOf[member]);

            familyKeyOf[member]
                = familyKey;

            // Any member stands for the family.
            memberByFamilyKey.TryAdd(
                familyKey,
                member);
        }

        return (familyKeyOf,
                memberByFamilyKey);
    }

    /// <summary>Adds this compilation's candidate names to the whole set's gate pre-filter.</summary>
    public void ContributeCandidateNamesTo(
        ReorderCandidateNames candidateNames)
    {
        foreach (ISymbol candidate in CollectedCandidates)
        {
            candidateNames.Add(candidate);
        }
    }

    /// <summary>
    /// Adds the key of each family this compilation declares a member of that code outside
    /// the repository can call (<see cref="OutsideCallerHold.CanBeCalledFromOutside"/>). Every
    /// member is asked, not the root alone: a public method that implements an internal
    /// interface's member is called from outside under its own name, and the family reorders
    /// whole or not at all. A family that reorders has every member of its own code here or
    /// in another compilation's planner (a half-included family is blocked), its root too.
    /// </summary>
    public void ContributeOutsideCallableFamilyKeysTo(
        ISet<string> familyKeys)
    {
        foreach (var (member, familyRoot) in _familyRootOf)
        {
            if (OutsideCallerHold.CanBeCalledFromOutside(member))
            {
                familyKeys.Add(
                    FamilyKey.Of(familyRoot));
            }
        }
    }

    /// <summary>Whether <paramref name="text"/> contains a <see cref="DiagFilter"/> substring.</summary>
    internal static bool DiagMatchesText(
        string text)
    {
        if (DiagFilter is not { } filters)
        {
            return false;
        }

        foreach (var filter in filters)
        {
            if (text.Contains(
                filter,
                StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    // From the source assembly's namespace, not the compilation's merged one: a referenced
    // project's types are in source too, and a root that is a candidate there would pass
    // here for a half-included non-candidate. Each declaration is scanned by its own
    // compilation.
    internal IEnumerable<INamedTypeSymbol> InSourceNamedTypes()
        => InSourceNamedTypesUnder(
            _compilation
                .Assembly
                .GlobalNamespace);

    private static IEnumerable<INamedTypeSymbol> InSourceNamedTypesUnder(
        INamespaceOrTypeSymbol container)
    {
        foreach (var namedTypeSymbol in container.GetTypeMembers())
        {
            if (ParameterReorder.IsInSource(namedTypeSymbol))
            {
                yield return namedTypeSymbol;
            }

            foreach (var nestedType in InSourceNamedTypesUnder(namedTypeSymbol))
            {
                yield return nestedType;
            }
        }

        if (container is INamespaceSymbol namespaceSymbol)
        {
            foreach (var nestedNamespace in namespaceSymbol
                .GetNamespaceMembers())
            {
                foreach (var nestedType in InSourceNamedTypesUnder(
                    nestedNamespace))
                {
                    yield return nestedType;
                }
            }
        }
    }

    /// <summary>
    /// Materialises every candidate's signature (parameter types, return type, defaults,
    /// constraints) on the caller's thread before the parallel gate reads them from every
    /// referring compilation at once. <see cref="WholeSetReorderPlanBuilder"/> serialises
    /// the collect phase against concurrent first touches; this closes the gate's own
    /// first-touch window for a few dozen property reads per candidate.
    /// </summary>
    public void PrewarmCandidateSignatures()
    {
        foreach (ISymbol candidate in _candidates.Keys)
        {
            PrewarmSignature(candidate);

            PrewarmSignature(_familyRootOf[candidate]);
        }
    }

    private static void PrewarmSignature(
        ISymbol symbol)
    {
        switch (symbol)
        {
            case IMethodSymbol method:
            {
                _
                    = method.ReturnType;

                PrewarmParameters(method.Parameters);

                foreach (var typeParameter in method.TypeParameters)
                {
                    _
                        = typeParameter.ConstraintTypes;
                }

                return;
            }
            case IPropertySymbol property:
            {
                _
                    = property.Type;

                PrewarmParameters(property.Parameters);

                return;
            }
        }
    }

    private static void PrewarmParameters(
        System.Collections.Immutable.ImmutableArray<IParameterSymbol> parameters)
    {
        foreach (var parameter in parameters)
        {
            _
                = parameter.Type;

            if (parameter.HasExplicitDefaultValue)
            {
                _
                    = parameter.ExplicitDefaultValue;
            }
        }
    }

    private static bool InheritsFromTypeNamed(
        HashSet<string> names,
        INamedTypeSymbol type)
    {
        for (var baseType = type.BaseType;
             baseType is not null;
             baseType = baseType.BaseType)
        {
            if (names.Contains(baseType.Name))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsOnlyHere(
        SyntaxNode node)
        => IsOnlyHere(
            node.SyntaxTree,
            node.Span);
}
