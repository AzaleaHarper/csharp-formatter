using System.Collections.Concurrent;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Workspace;

/// <summary>
/// The last safety net of the parameter reorder: a shadow compilation with every plan
/// rewrite applied is diffed against the original, and a family whose reorder introduces
/// a compile error is dropped from the plan. The gates in <see cref="ReorderPlanner"/> and
/// <see cref="WholeSetReorderPlanBuilder"/> check what they can see locally; they cannot
/// anticipate, say, a <c>params</c> overload that the new order makes applicable at an
/// existing call (CS0121), so whatever the compiler finds blocks the family that caused it.
/// </summary>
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
    /// Every family whose reorder introduces an error, or one of the hiding warnings
    /// (CS0108, CS0109, CS0114), in some compilation.
    /// </summary>
    public static HashSet<string> FamiliesIntroducingNewErrors(
        IReadOnlyList<ProjectCompilation> compilations,
        WholeSetReorderPlan plan)
    {
        if (plan
            .IsEmpty)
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
                compilations
                    .Count,
                index => CollectIntroducedFailures(
                    blockedFamilyKeys,
                    plan,
                    compilations[index],
                    shadowCompilations[index]));

        return blockedFamilyKeys
            .ToHashSet(
                StringComparer.Ordinal);
    }

    // An in-set project reference is a CompilationReference snapshotted at load time, so
    // a referrer's shadow must point at its peers' shadows, as the post-reorder fold
    // chains the real output: against the pre-reorder declarations, an error the reorder
    // causes in the referrer would be invisible to the diff. A project whose trees and
    // reference cone are untouched keeps its original compilation instance, which callers
    // recognise by reference.
    private static CSharpCompilation[] ChainedShadowCompilations(
        IReadOnlyList<ProjectCompilation> compilations,
        WholeSetReorderPlan plan)
    {
        var treeShadows
            = new CSharpCompilation[compilations.Count];

        Parallel
            .For(
                0,
                compilations
                    .Count,
                index => treeShadows[index]
                    = WithReorderedTrees(
                        plan,
                        compilations[index]));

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

            // The original compilation's references: tree replacement never changes them,
            // and the map is keyed by the peer compilations they snapshot.
            foreach (var metadataReference in compilations[index]
                .Compilation
                .References)
            {
                if (metadataReference is not CompilationReference compilationReference
                    || !indexByOriginal
                        .TryGetValue(
                            compilationReference
                                .Compilation,
                            out var peerIndex))
                {
                    continue;
                }

                var chainedPeer
                    = Chained(
                        peerIndex);

                if (ReferenceEquals(
                    chainedPeer,
                    compilations[peerIndex]
                        .Compilation))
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

    // The original compilation instance when no tree changed, so an untouched project is
    // recognised by reference.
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
            if (SyntaxTreeErrors
                .HasError(
                    originalTree))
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
                        originalTree
                            .GetRoot());

            if (syntaxNode is null
                || ReferenceEquals(
                    syntaxNode,
                    originalTree
                        .GetRoot()))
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
                                originalTree
                                    .Options));
        }

        return cSharpCompilation;
    }

    private static void CollectIntroducedFailures(
        ConcurrentBag<string> blockedFamilyKeys,
        WholeSetReorderPlan plan,
        ProjectCompilation projectCompilation,
        CSharpCompilation shadowCompilation)
    {
        if (ReferenceEquals(
            shadowCompilation,
            projectCompilation
                .Compilation))
        {
            return;
        }

        var baselineErrors
            = ErrorFingerprints(
                projectCompilation
                    .Compilation);

        var introducedErrors
            = shadowCompilation
                .GetDiagnostics()
                .Where(
                    IsError)
                .Where(
                    diagnostic => !baselineErrors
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

    // The hiding warnings block too: they fire when a reorder changes a hiding relationship
    // between a base and a derived member, under which the build succeeds but existing
    // calls can rebind across the hierarchy.
    private static bool IsError(
        Diagnostic diagnostic)
        => diagnostic.Severity == DiagnosticSeverity.Error
            || HidingWarningIds
                .Contains(
                    diagnostic
                        .Id);

    // No line or column: the rewrites shift them, and a pre-existing error must match
    // itself across the original and the shadow.
    private static string Fingerprint(
        Diagnostic diagnostic)
        => $"{diagnostic.Location.SourceTree?.FilePath ?? "<no-tree>"}|{diagnostic.Id}|{diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}";

    // The shadow's symbols carry the reordered signatures, so their doc-comment IDs no
    // longer equal the plan's keys; the permutation-insensitive form links them back.
    private static ILookup<string, string> PlanKeysByPermutationInsensitiveKey(
        WholeSetReorderPlan plan)
        => plan
            .FamilyKeys
            .ToLookup(
                PermutationInsensitive,
                StringComparer.Ordinal);

    // The plan families the syntax around a diagnostic names; one of them is always in the
    // plan, or the diagnostic could not be a reorder regression.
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
                    location
                        .SourceSpan,
                    getInnermostNodeForTie: true);

        // A CS0121's span lands on the called identifier, but the candidate overloads are
        // on the invocation around it.
        var bindingNode
            = OutermostBindable(
                syntaxNode);

        if (bindingNode is null)
        {
            // The diagnostic sits on a declaration: the hiding warnings land there, and a
            // CS0109 names a `new` member whose hidden base member the reorder changed,
            // reachable only through the containing type's inherited members.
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
            if (IsBindable(
                cursor))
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

    // The candidates count too: on an ambiguity Roslyn lists the overloads, and one of
    // them is the reordered method.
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

    // A named type implicates every plan family among its own, its interfaces' and its
    // base types' members: a CS0535, CS0534 or CS0738 is reported on the type name in a
    // base list, not on any call, so the culprit is reachable only through the members.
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
                member => PlanKeysMatching(
                    planKeysByInsensitiveKey,
                    member));
    }

    private static IEnumerable<string> PlanKeysMatching(
        ILookup<string, string> planKeysByInsensitiveKey,
        ISymbol symbol)
        => planKeysByInsensitiveKey[PermutationInsensitive(FamilyKey.Of(FamilyRootOrSelf(symbol)))];

    // The key with its parameter types sorted. Overloads that are permutations of each
    // other collapse to one form and are blocked together, which is sound.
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

    // A comma inside a generic instantiation (`{}`), an array shape or parentheses stays in
    // its segment.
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
