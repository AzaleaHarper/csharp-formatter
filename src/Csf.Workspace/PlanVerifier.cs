using System.Collections.Concurrent;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Workspace;

/// <summary>
/// Final safety net: build a shadow compilation with every plan rewrite applied,
/// diff its diagnostics against the unmodified compilation's, and identify any
/// family whose reorder introduces a new compile error. Returns the set of
/// family keys to drop from the plan.
/// </summary>
/// <remarks>
/// <para>
/// The per-compilation safety gate in <see cref="ReorderPlanner"/> + the
/// cross-compilation gate in <see cref="WholeSetReorderPlanBuilder"/> together
/// cover the local correctness checks: unrewritable references (method group,
/// <c>nameof</c>, dynamic dispatch), half-included signature families, exact
/// param-type collisions. They cannot anticipate every subtle interaction —
/// especially with <c>params</c> overloads where alphabetical reorder can
/// silently make a sibling overload applicable at an EXISTING call site
/// (CS0121 ambiguity surfaced in the corpus at <c>ApiControllerBase.IsAuthorizedAsync</c>).
/// </para>
/// <para>
/// This verifier is the catch-all: any new error that compilation diagnostics
/// surface, regardless of root cause, blocks the family that introduced it.
/// The cost is one shadow-compilation diagnostic walk per universe; for the
/// private corpus this is single-digit seconds.
/// </para>
/// </remarks>
internal static class PlanVerifier
{
    private static readonly HashSet<string> HidingWarningIds
        = new(
            StringComparer.Ordinal)
        {
            "CS0108",
            "CS0109",
            "CS0114",
        };

    /// <summary>
    /// Returns every family key whose reorder, when applied to
    /// <paramref name="compilations"/>, introduces a new compile diagnostic of
    /// severity <see cref="DiagnosticSeverity.Error"/> — or one of the hiding
    /// warnings (CS0108 / CS0109 / CS0114) that mark a base/derived rebind
    /// hazard. Callers (<see cref="WholeSetReorderPlanBuilder"/>)
    /// remove these families from the plan and emit a final
    /// <see cref="WholeSetReorderPlan"/> that has been proven not to break the
    /// build.
    /// </summary>
    public static HashSet<string> FamiliesIntroducingNewErrors(
        IReadOnlyList<ProjectCompilation> compilations,
        WholeSetReorderPlan plan)
    {
        if (plan.IsEmpty)
        {
            return [];
        }

        var shadowCompilations
            = ChainedShadowCompilations(
                compilations,
                plan);

        ConcurrentBag<string> blockedFamilyKeys
            = new();

        Parallel
            .For(
                0,
                compilations.Count,
                index =>
                    CollectIntroducedFailures(
                        blockedFamilyKeys,
                        plan,
                        compilations[index],
                        shadowCompilations[index]));

        return blockedFamilyKeys
            .ToHashSet(
                StringComparer.Ordinal);
    }

    // The whole set's shadow compilations, CHAINED across projects the same way
    // the post-reorder fold chains real output (#288): an in-set project
    // reference is a CompilationReference snapshotted at load time, so a
    // referrer's shadow must be re-pointed at its peers' SHADOWS — otherwise it
    // keeps binding against pre-reorder declarations and a regression whose
    // error surfaces in the referrer (a method group over a reordered peer
    // method, a rewriter miss) is invisible to the diff (#252). A project whose
    // own trees AND reference cone are untouched keeps its ORIGINAL compilation
    // instance; callers skip those by reference identity.
    private static CSharpCompilation[] ChainedShadowCompilations(
        IReadOnlyList<ProjectCompilation> compilations,
        WholeSetReorderPlan plan)
    {
        // Phase 1 — per-project tree shadows, in parallel (the rewriter binds
        // every tree; this is the expensive half). An untouched project yields
        // its original compilation instance.
        var treeShadows
            = new CSharpCompilation[compilations.Count];

        Parallel
            .For(
                0,
                compilations.Count,
                index =>
                    treeShadows[index]
                        = WithReorderedTrees(
                            plan,
                            compilations[index]));

        // Phase 2 — memoised bottom-up re-pointing over the acyclic in-set
        // reference graph, mirroring WorkspaceModel's ReverseConeFold: in-set
        // references are recognised by REFERENCE identity of their snapshotted
        // peer compilation object.
        Dictionary<Compilation, int> indexByOriginal
            = new(
                ReferenceEqualityComparer.Instance);

        for (
            int index = 0;
            index < compilations.Count;
            index++)
        {
            indexByOriginal[compilations[index].Compilation]
                = index;
        }

        var chained
            = new CSharpCompilation?[compilations.Count];

        CSharpCompilation Chained(
            int index)
        {
            if (chained[index] is { } memoised)
            {
                return memoised;
            }

            var shadow
                = treeShadows[index];

            // Enumerate the ORIGINAL reference objects: tree replacement never
            // changes them, and the in-set map is keyed by the pre-shadow peer
            // compilation objects they snapshot.
            foreach (var metadataReference in compilations[index]
                    .Compilation
                    .References)
            {
                if (metadataReference is not CompilationReference compilationReference
                    || !indexByOriginal
                        .TryGetValue(
                            compilationReference.Compilation,
                            out var peerIndex))
                {
                    continue;
                }

                var chainedPeer
                    = Chained(
                        peerIndex);

                if (ReferenceEquals(
                    chainedPeer,
                    compilations[peerIndex].Compilation))
                {
                    continue;
                }

                shadow
                    = shadow
                        .ReplaceReference(
                            compilationReference,
                            chainedPeer
                                .ToMetadataReference(
                                    compilationReference
                                        .Properties
                                        .Aliases,
                                    compilationReference
                                        .Properties
                                        .EmbedInteropTypes));
            }

            chained[index]
                = shadow;

            return shadow;
        }

        for (
            int index = 0;
            index < compilations.Count;
            index++)
        {
            Chained(
                index);
        }

        return chained!;
    }

    // One project's tree-level shadow: every tree rewritten with the plan's
    // reorders. Returns the ORIGINAL compilation instance when no tree changed,
    // so callers can detect an untouched project by reference identity.
    private static CSharpCompilation WithReorderedTrees(
        WholeSetReorderPlan plan,
        ProjectCompilation projectCompilation)
    {
        var cSharpCompilation
            = projectCompilation
                .Compilation;

        foreach (var originalTree in projectCompilation
                .Compilation
                .SyntaxTrees)
        {
            if (SyntaxTreeErrors.HasError(originalTree))
            {
                continue;
            }

            CallSiteAndDeclarationRewriter callSiteAndDeclarationRewriter
                = new(
                    projectCompilation
                        .Compilation
                        .GetSemanticModel(
                            originalTree),
                    plan);

            var syntaxNode
                = callSiteAndDeclarationRewriter
                    .Visit(
                        originalTree.GetRoot());

            if (syntaxNode is null
                || ReferenceEquals(syntaxNode, originalTree.GetRoot()))
            {
                continue;
            }

            cSharpCompilation
                = cSharpCompilation
                    .ReplaceSyntaxTree(
                        originalTree,
                        originalTree
                            .WithRootAndOptions(
                                syntaxNode,
                                originalTree.Options));
        }

        return cSharpCompilation;
    }

    // Diff one project's chained shadow against its original. Compare error
    // fingerprints (location-stable: file, code, message — line/col stripped
    // because the rewrites shift positions). Every error in the shadow that
    // did not exist in the original is a regression; trace each back to the
    // family it names and block that family.
    private static void CollectIntroducedFailures(
        ConcurrentBag<string> blockedFamilyKeys,
        WholeSetReorderPlan plan,
        ProjectCompilation projectCompilation,
        CSharpCompilation shadowCompilation)
    {
        if (ReferenceEquals(shadowCompilation, projectCompilation.Compilation))
        {
            return;
        }

        var baselineErrors
            = ErrorFingerprints(
                projectCompilation.Compilation);

        var introducedErrors
            = shadowCompilation
                .GetDiagnostics()
                .Where(
                    IsError)
                .Where(
                    diagnostic =>
                        !baselineErrors
                            .Contains(
                                Fingerprint(
                                    diagnostic)))
                .ToList();

        if (introducedErrors.Count == 0)
        {
            return;
        }

        var planKeysByInsensitiveKey
            = PlanKeysByPermutationInsensitiveKey(
                plan);

        foreach (var diagnostic in introducedErrors)
        {
            foreach (var familyKey in CulpritFamilyKeys(
                    diagnostic,
                    planKeysByInsensitiveKey,
                    shadowCompilation))
            {
                blockedFamilyKeys
                    .Add(
                        familyKey);
            }
        }
    }

    private static HashSet<string> ErrorFingerprints(
        Compilation compilation)
        => compilation
            .GetDiagnostics()
            .Where(
                IsError)
            .Select(
                Fingerprint)
            .ToHashSet(
                StringComparer.Ordinal);

    // Errors always block. Three WARNINGS block too: CS0108 / CS0109 / CS0114
    // fire exactly when a reorder CHANGES a hiding relationship between a base
    // and a derived member — the compile still succeeds, but existing call
    // sites can silently rebind across the hierarchy (#276). A pre-existing
    // occurrence is in the baseline fingerprint set and never blocks; a
    // suppressed one (#pragma / NoWarn) never surfaces on either side.
    private static bool IsError(
        Diagnostic diagnostic)
        => diagnostic.Severity == DiagnosticSeverity.Error
            || HidingWarningIds
                .Contains(
                    diagnostic.Id);

    // A position-stable fingerprint: file + error code + message. Line/col are
    // stripped because the rewrites shift them — the SAME logical error
    // (e.g. a pre-existing CS0103 in the corpus) appears at different
    // coordinates in the original vs the shadow.
    private static string Fingerprint(
        Diagnostic diagnostic)
        => $"{diagnostic.Location.SourceTree?.FilePath ?? "<no-tree>"}|{diagnostic.Id}|{diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}";

    // Plan family keys grouped by their permutation-insensitive form. The shadow
    // compilation's symbols carry REORDERED signatures, so their doc-comment IDs
    // no longer equal the plan's keys; matching the permutation-insensitive
    // forms re-links a shadow symbol to the plan family that produced it.
    private static ILookup<string, string> PlanKeysByPermutationInsensitiveKey(
        WholeSetReorderPlan plan)
        => plan
            .FamilyKeys
            .ToLookup(
                PermutationInsensitive,
                StringComparer.Ordinal);

    // The set of family keys (from the plan) that the diagnostic's
    // surrounding syntax names. For an invocation / object-creation the
    // candidate symbols ARE the culprits; one of them is always in the plan
    // (otherwise the diagnostic could not be a reorder regression). For a
    // member-access / identifier reference, fall through to GetSymbolInfo
    // which still surfaces the related symbol via CandidateSymbols.
    private static IEnumerable<string> CulpritFamilyKeys(
        Diagnostic diagnostic,
        ILookup<string, string> planKeysByInsensitiveKey,
        CSharpCompilation shadowCompilation)
    {
        var location
            = diagnostic
                .Location;

        if (location
                .SourceTree is not { } tree)
        {
            yield break;
        }

        var syntaxNode
            = tree
                .GetRoot()
                .FindNode(
                    location.SourceSpan,
                    getInnermostNodeForTie: true);

        // Walk UP to the outermost bindable enclosing node — for a CS0121 the
        // diagnostic span lands on the called identifier ("IsAuthorizedAsync"),
        // but the SymbolInfo we want is on the surrounding InvocationExpression
        // (which carries the candidate-overload list).
        var bindingNode
            = OutermostBindable(
                syntaxNode);

        if (bindingNode is null)
        {
            // No bindable expression wraps the location — the diagnostic sits on
            // a DECLARATION, not a use site. The hiding warnings land there: a
            // CS0108/CS0114 names the derived member the reorder collided into a
            // base signature; a CS0109 names a `new` member whose hidden BASE
            // member the reorder changed — reachable only through the containing
            // type's inherited-members walk.
            foreach (var familyKey in DeclarationCulpritFamilyKeys(
                    planKeysByInsensitiveKey,
                    shadowCompilation,
                    syntaxNode,
                    tree))
            {
                yield return familyKey;
            }

            yield break;
        }

        var symbolInfo
            = shadowCompilation
                .GetSemanticModel(
                    tree)
                .GetSymbolInfo(
                    bindingNode);

        foreach (var familyKey in FamilyKeysIn(
                planKeysByInsensitiveKey,
                symbolInfo))
        {
            yield return familyKey;
        }
    }

    // Walks up from `node` collecting all bindable ancestors; returns the
    // OUTERMOST one that wraps the original location (typically the
    // InvocationExpression or ObjectCreationExpression that owns the
    // candidate-overload list a CS0121/CS1503/etc diagnostic refers to).
    // Stops at any statement/declaration boundary.
    private static SyntaxNode? OutermostBindable(
        SyntaxNode node)
    {
        SyntaxNode? syntaxNode
            = null;

        for (
            SyntaxNode? cursor = node;
            cursor is not null;
            cursor = cursor.Parent)
        {
            if (IsBindable(cursor))
            {
                syntaxNode
                    = cursor;
            }

            if (cursor is StatementSyntax
                or MemberDeclarationSyntax)
            {
                break;
            }
        }

        return syntaxNode;
    }

    private static bool IsBindable(
        SyntaxNode node)
        => node is InvocationExpressionSyntax
            or ObjectCreationExpressionSyntax
            or ImplicitObjectCreationExpressionSyntax
            or ConstructorInitializerSyntax
            or PrimaryConstructorBaseTypeSyntax
            or MemberAccessExpressionSyntax
            or IdentifierNameSyntax
            or ElementAccessExpressionSyntax
            or WithElementSyntax;

    // Attribution for a declaration-located diagnostic: the declared member's
    // own family, plus every plan family reachable through its containing
    // type's declared and inherited members (the FamilyKeysOf named-type walk).
    private static IEnumerable<string> DeclarationCulpritFamilyKeys(
        ILookup<string, string> planKeysByInsensitiveKey,
        CSharpCompilation shadowCompilation,
        SyntaxNode syntaxNode,
        SyntaxTree tree)
    {
        if (syntaxNode
                .AncestorsAndSelf()
                .OfType<MemberDeclarationSyntax>()
                .FirstOrDefault() is not { } memberDeclaration)
        {
            yield break;
        }

        if (shadowCompilation
                .GetSemanticModel(
                    tree)
                .GetDeclaredSymbol(
                    memberDeclaration) is not { } declaredSymbol)
        {
            yield break;
        }

        foreach (var familyKey in FamilyKeysOf(
                planKeysByInsensitiveKey,
                declaredSymbol))
        {
            yield return familyKey;
        }

        if (declaredSymbol
                .ContainingType is not { } containingType)
        {
            yield break;
        }

        foreach (var familyKey in FamilyKeysOf(
                planKeysByInsensitiveKey,
                containingType))
        {
            yield return familyKey;
        }
    }

    // Every plan family key the Symbol or CandidateSymbols of this binding
    // could name. Both the resolved symbol and the unresolved candidates count
    // because Roslyn lists the candidate overloads when an ambiguity arises;
    // one of those candidates is always the reordered method.
    private static IEnumerable<string> FamilyKeysIn(
        ILookup<string, string> planKeysByInsensitiveKey,
        SymbolInfo symbolInfo)
    {
        if (symbolInfo
                .Symbol is { } resolvedSymbol)
        {
            foreach (var familyKey in FamilyKeysOf(
                    planKeysByInsensitiveKey,
                    resolvedSymbol))
            {
                yield return familyKey;
            }
        }

        foreach (var candidate in symbolInfo
                .CandidateSymbols)
        {
            foreach (var familyKey in FamilyKeysOf(
                    planKeysByInsensitiveKey,
                    candidate))
            {
                yield return familyKey;
            }
        }
    }

    // The plan families `symbol` implicates. A method / indexer implicates its
    // own family. A NAMED TYPE implicates every plan family declared by the
    // type, its interfaces, or its base types: a declaration-level regression
    // (CS0535 "does not implement interface member", CS0534, CS0738) is
    // reported on a type NAME — the interface in a class's base list — not on
    // any call site, so the culprit family is only reachable through the
    // type's members (#272).
    private static IEnumerable<string> FamilyKeysOf(
        ILookup<string, string> planKeysByInsensitiveKey,
        ISymbol symbol)
    {
        if (symbol is not INamedTypeSymbol namedType)
        {
            return PlanKeysMatching(
                planKeysByInsensitiveKey,
                symbol);
        }

        return DeclaredAndInheritedMembersOf(
            namedType)
            .SelectMany(
                member => PlanKeysMatching(planKeysByInsensitiveKey, member));
    }

    // Every plan family key whose permutation-insensitive form matches the
    // symbol's family key — the shadow symbol's signature is reordered, so the
    // raw keys differ while the insensitive forms agree.
    private static IEnumerable<string> PlanKeysMatching(
        ILookup<string, string> planKeysByInsensitiveKey,
        ISymbol symbol)
        => planKeysByInsensitiveKey[PermutationInsensitive(FamilyKey.Of(FamilyRootOrSelf(symbol)))];

    // A family key with its parameter-type list sorted — stable under any
    // parameter permutation the plan applies. Overloads that are permutations
    // of each other collapse to one form; attribution then blocks both, which
    // is conservative and sound.
    private static string PermutationInsensitive(
        string familyKey)
    {
        var open
            = familyKey
                .IndexOf(
                    '(');

        if (open < 0
            || !familyKey
                .EndsWith(
                    ')'))
        {
            return familyKey;
        }

        var segments
            = SplitTopLevel(
                familyKey[(open + 1)..^1]);

        segments
            .Sort(
                StringComparer.Ordinal);

        return $"{familyKey[..open]}({string
            .Join(
                ",",
                segments)})";
    }

    // Splits a doc-comment-ID parameter list on its TOP-LEVEL commas only —
    // commas nested in generic instantiations (`{}`), array shapes (`[]`) or
    // parens stay inside their segment.
    private static List<string> SplitTopLevel(
        string parameterList)
    {
        List<string> segments
            = new();

        var depth
            = 0;

        var start
            = 0;

        for (
            int index = 0;
            index < parameterList.Length;
            index++)
        {
            var character
                = parameterList[index];

            if (character is '{'
                or '['
                or '(')
            {
                depth++;
            }
            else if (character is '}'
                or ']'
                or ')')
            {
                depth--;
            }
            else if (character == ','
                && depth == 0)
            {
                segments
                    .Add(
                        parameterList[start..index]);

                start
                    = index + 1;
            }
        }

        segments
            .Add(
                parameterList[start..]);

        return segments;
    }

    private static ISymbol FamilyRootOrSelf(
        ISymbol symbol)
        => symbol is IMethodSymbol method
            ? Csf
                .Layout
                .Rewriters
                .Semantic
                .ParameterReorder
                .FamilyRootOf(
                    method)
            : symbol;

    // The type's own members plus every member of its interfaces and base
    // types — the declaration surface a type-level diagnostic can implicate.
    private static IEnumerable<ISymbol> DeclaredAndInheritedMembersOf(
        INamedTypeSymbol type)
    {
        foreach (var member in type
                .GetMembers())
        {
            yield return member;
        }

        foreach (var interfaceType in type
                .AllInterfaces)
        {
            foreach (var member in interfaceType
                    .GetMembers())
            {
                yield return member;
            }
        }

        for (
            INamedTypeSymbol? baseType
                = type
                    .BaseType;
            baseType is not null;
            baseType = baseType.BaseType)
        {
            foreach (var member in baseType
                    .GetMembers())
            {
                yield return member;
            }
        }
    }
}
