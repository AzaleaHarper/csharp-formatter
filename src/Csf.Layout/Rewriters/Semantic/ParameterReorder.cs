using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Shared parameter-reordering logic: family-root resolution and the canonical
/// permutation of a parameter list. Used by the whole-set parameter-reorder pre-pass
/// (<c>Csf.Workspace.WholeSetParameterReorder</c>) so the declaration-side ordering
/// rules live in exactly one place.
/// </summary>
/// <remarks>
/// <para>
/// CANONICAL ORDER. Every reorderable parameter — every parameter except a leading
/// <c>this</c>-extension receiver and a trailing <c>params</c> array — is sorted into
/// the canonical order: the <em>required</em> parameters alphabetised, then the
/// <em>optional</em> parameters (those with a default value) alphabetised as their own
/// group. A <c>CancellationToken</c> sorts last <em>within its own optionality group</em>
/// — a required token closes the required group, an optional token closes the optional
/// group — never to the absolute end, which would leave an optional parameter ahead of
/// the required token (CS1737).
/// The <c>this</c> receiver stays first and a <c>params</c> array stays syntactically
/// last (both language requirements). Because optional parameters can be reordered
/// among themselves, a call site that omits some optionals — or mixes named and
/// positional arguments — is rewritten by converting the affected arguments to named
/// form (see <c>Csf.Workspace.CallSiteAndDeclarationRewriter</c>); a call that passes
/// every parameter positionally and contiguously is a pure positional permutation.
/// </para>
/// <para>
/// CONSISTENT "SIGNATURE FAMILY" REORDERING. An interface member and all its
/// implementations, a <c>virtual</c>/<c>abstract</c> method and all its
/// <c>override</c>s, and the two halves of a <c>partial</c> method all share one
/// signature. Sorting any member independently would diverge from the rest of the
/// family (the parameter <em>names</em> differ, so an alphabetical sort lands on a
/// different order) and produce uncompilable code (CS0535 / CS0539 / CS0115). The
/// fix is to pick one canonical member — the <em>family root</em>, see
/// <see cref="FamilyRootOf"/> — and apply the same permutation, derived from the
/// root, to every member.
/// </para>
/// </remarks>
public static class ParameterReorder
{
    /// <summary>
    /// Applies <paramref name="permutation"/> to a separated list, keeping every
    /// separator token (and its trivia) in its original slot. <c>permutation[oldIndex]</c>
    /// is the slot the element at <paramref name="oldIndex"/> moves to.
    /// </summary>
    public static SeparatedSyntaxList<T> Apply<T>(
        SeparatedSyntaxList<T> elements,
        int[] permutation)
        where T : SyntaxNode
    {
        if (elements.Count != permutation.Length
            || IsIdentity(permutation))
        {
            return elements;
        }

        var reordered
            = new T[elements.Count];

        for (
            int oldIndex = 0;
            oldIndex < elements.Count;
            oldIndex++)
        {
            reordered[permutation[oldIndex]]
                = elements[oldIndex];
        }

        var syntaxNodeOrTokenList
            = elements
                .GetWithSeparators();

        List<SyntaxNodeOrToken> rebuilt
            = new(
                syntaxNodeOrTokenList
                    .Count);

        for (
            int slot = 0;
            slot < syntaxNodeOrTokenList.Count;
            slot++)
        {
            // Even slots are element nodes, odd slots are separators.
            rebuilt
                .Add(
                    slot % 2
                        == 0
                        ? reordered[slot / 2]
                        : syntaxNodeOrTokenList[slot]);
        }

        return SyntaxFactory.SeparatedList<T>(
            rebuilt);
    }

    /// <summary>
    /// Walks up to the <em>family root</em> of <paramref name="methodSymbol"/> — the
    /// canonical member whose parameter order the whole signature family follows.
    /// A partial method's two halves are distinct Roslyn symbols; both normalise to
    /// the DEFINITION part before the walk, so the halves share one root and one
    /// permutation (independently sorted halves would diverge — CS8795 — or
    /// oscillate between passes).
    /// </summary>
    public static IMethodSymbol FamilyRootOf(
        IMethodSymbol methodSymbol)
    {
        HashSet<IMethodSymbol> visited
            = new(
                SymbolEqualityComparer.Default);

        var root
            = DefinitionPartOf(
                methodSymbol);

        while (visited.Add(root))
        {
            var lifted
                = DefinitionPartOf(
                    InterfaceMemberOf(
                        TopmostOverridden(
                            root)));

            if (SymbolEqualityComparer.Default.Equals(lifted, root))
            {
                return root;
            }

            root
                = lifted;
        }

        return root;
    }

    // A partial method's canonical symbol: the definition part when `method` is an
    // implementation part, otherwise the method itself.
    private static IMethodSymbol DefinitionPartOf(
        IMethodSymbol method)
        => method
            .PartialDefinitionPart
            ?? method;

    private static IMethodSymbol InterfaceMemberOf(
        IMethodSymbol methodSymbol)
    {
        if (methodSymbol
                .ExplicitInterfaceImplementations is [
                { } explicitTarget
            ])
        {
            // An explicit implementation names its target directly — `void I1.M(…)`.
            // This also roots a default-interface-method explicit REimplementation in
            // a derived interface (`interface I2 : I1 { void I1.M(…) { } }`), which
            // the interface-container early-return below would otherwise self-root,
            // desyncing it from I1.M (CS0539).
            return explicitTarget;
        }

        if (methodSymbol.ContainingType.TypeKind == TypeKind.Interface)
        {
            return methodSymbol;
        }

        for (
            INamedTypeSymbol? type
                = methodSymbol
                    .ContainingType;
            type is not null;
            type = type
                .BaseType)
        {
            var iMethodSymbol
                = InterfaceMemberImplementedBy(
                    type,
                    methodSymbol);

            if (iMethodSymbol is not null)
            {
                return iMethodSymbol;
            }
        }

        return methodSymbol;
    }

    private static IMethodSymbol? InterfaceMemberImplementedBy(
        INamedTypeSymbol implementingType,
        IMethodSymbol methodSymbol)
        => implementingType
            .AllInterfaces
            .SelectMany(
                interfaceType =>
                    interfaceType
                        .GetMembers()
                        .OfType<IMethodSymbol>())
            .FirstOrDefault(
                interfaceMethod =>
                    SymbolEqualityComparer
                        .Default
                        .Equals(
                            implementingType
                                .FindImplementationForInterfaceMember(
                                    interfaceMethod),
                            methodSymbol));

    private static IMethodSymbol TopmostOverridden(
        IMethodSymbol methodSymbol)
    {
        var iMethodSymbol
            = DefinitionPartOf(
                methodSymbol);

        while (iMethodSymbol
                .OverriddenMethod is { } overridden)
        {
            iMethodSymbol
                = DefinitionPartOf(
                    overridden);
        }

        return iMethodSymbol;
    }

    /// <summary>
    /// Walks up to the <em>family root</em> of an indexer — the canonical indexer whose
    /// parameter order the whole signature family (an interface indexer + all its
    /// implementations, a <c>virtual</c>/<c>abstract</c> indexer + all its overrides)
    /// follows. Indexers carry no family-root walk of their own; their get/set accessor
    /// methods do, so resolution routes through <see cref="FamilyRootOf"/> on the accessor
    /// and back to that root accessor's owning indexer. Falls back to the indexer itself
    /// when it has no accessor or the accessor root is not an indexer property.
    /// </summary>
    public static IPropertySymbol IndexerFamilyRootOf(
        IPropertySymbol indexer)
    {
        // A partial indexer's two halves are distinct symbols (same problem as
        // partial methods) — normalise to the definition part so both halves
        // resolve to one root and one permutation.
        var canonicalIndexer
            = indexer
                .PartialDefinitionPart
                ?? indexer;

        var iMethodSymbol
            = canonicalIndexer
                .GetMethod
                ?? canonicalIndexer
                    .SetMethod;

        if (iMethodSymbol is null)
        {
            return canonicalIndexer;
        }

        return FamilyRootOf(iMethodSymbol).AssociatedSymbol as IPropertySymbol
            ?? canonicalIndexer;
    }

    /// <summary>
    /// True when every base type and interface of <paramref name="type"/> resolved
    /// to a real symbol. The file-set compilation carries no project references, so a
    /// type from a NuGet package or framework assembly arrives as an unresolved
    /// <see cref="TypeKind.Error"/> symbol. A method on a type with an unresolved base
    /// or interface might override or implement an external member csf cannot see;
    /// reordering such a method standalone would desync that invisible signature
    /// family (CS0115 / CS0534 / CS0535). Those methods must not be reordered.
    /// </summary>
    public static bool InheritanceIsResolved(
        INamedTypeSymbol type)
    {
        for (
            INamedTypeSymbol? baseType
                = type
                    .BaseType;
            baseType is not null;
            baseType = baseType
                .BaseType)
        {
            if (baseType.TypeKind == TypeKind.Error)
            {
                return false;
            }
        }

        return type
            .AllInterfaces
            .All(interfaceType => interfaceType.TypeKind != TypeKind.Error);
    }

    /// <summary>True when <paramref name="permutation"/> moves no element.</summary>
    public static bool IsIdentity(
        int[] permutation)
    {
        for (
            int index = 0;
            index < permutation.Length;
            index++)
        {
            if (permutation[index] != index)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Reports whether <paramref name="symbol"/> is declared in the compilation's
    /// file set — its symbol has a source <see cref="Location"/>. A metadata-only symbol
    /// (e.g. <see cref="object.Equals(object)"/>) is not in source and cannot be reordered.
    /// </summary>
    public static bool IsInSource(
        ISymbol symbol)
        => symbol
            .Locations
            .Any(location => location.IsInSource);

    /// <summary>
    /// Every distinct family root <paramref name="methodSymbol"/> is linked to: the root
    /// of its override / interface walk (<see cref="FamilyRootOf"/>), EVERY interface
    /// member its override chain implements, and the root of every base method it
    /// <c>new</c>-hides. A single-element result is the normal case and its element
    /// equals <see cref="FamilyRootOf"/>. More than one element means the method
    /// <em>fuses</em> several signature families — one implicit implementation
    /// satisfying same-signature members of two interfaces, an override that also
    /// implements an interface member its base does not, or a hider whose hidden base
    /// member must stay positionally aligned with it. Fused families can only reorder
    /// as one unit, which the per-root reorder plan cannot express, so callers must
    /// block every linked family.
    /// </summary>
    public static IReadOnlyList<IMethodSymbol> LinkedFamilyRootsOf(
        IMethodSymbol methodSymbol)
    {
        List<IMethodSymbol> linkedRoots
            = new(
                1);

        AddDistinctRoot(
            FamilyRootOf(
                methodSymbol),
            linkedRoots);

        foreach (var interfaceMember in ImplementedInterfaceMembersOf(methodSymbol))
        {
            AddDistinctRoot(
                FamilyRootOf(
                    interfaceMember),
                linkedRoots);
        }

        foreach (var hiddenBaseMethod in HiddenBaseMethodsOf(methodSymbol))
        {
            AddDistinctRoot(
                FamilyRootOf(
                    hiddenBaseMethod),
                linkedRoots);
        }

        return linkedRoots;
    }

    private static void AddDistinctRoot(
        IMethodSymbol root,
        List<IMethodSymbol> roots)
    {
        if (roots.Any(existing => SymbolEqualityComparer.Default.Equals(existing.OriginalDefinition, root.OriginalDefinition)))
        {
            return;
        }

        roots
            .Add(
                root);
    }

    // Every interface method any member of `method`'s override chain implements,
    // resolved on the method's own declaring type (the most specific type whose
    // interface mapping can involve the chain). Unlike the FirstOrDefault walk in
    // InterfaceMemberOf, this collects ALL implemented members — a method
    // implementing members of two interfaces links two family roots.
    private static IEnumerable<IMethodSymbol> ImplementedInterfaceMembersOf(
        IMethodSymbol method)
    {
        // Explicit targets are named on the declaration itself and cover the
        // interface-container case too (a DIM explicit reimplementation).
        foreach (var explicitTarget in method
                .ExplicitInterfaceImplementations)
        {
            yield return explicitTarget;
        }

        var containingType
            = method
                .ContainingType;

        if (containingType is null
            || containingType.TypeKind == TypeKind.Interface)
        {
            yield break;
        }

        var overrideChain
            = OverrideChainOf(
                method);

        foreach (var interfaceMethod in containingType
                .AllInterfaces
                .SelectMany(
                    interfaceType =>
                        interfaceType
                            .GetMembers()
                            .OfType<IMethodSymbol>()))
        {
            if (containingType.FindImplementationForInterfaceMember(interfaceMethod)is IMethodSymbol implementation
                && overrideChain
                    .Contains(
                        implementation
                            .OriginalDefinition))
            {
                yield return interfaceMethod;
            }
        }
    }

    // The method's override chain as original definitions, including BOTH halves
    // of any partial member on the chain — FindImplementationForInterfaceMember
    // returns the definition part, while the walk may start from the
    // implementation part.
    private static HashSet<ISymbol> OverrideChainOf(
        IMethodSymbol method)
    {
        HashSet<ISymbol> overrideChain
            = new(
                SymbolEqualityComparer.Default);

        var chainMember
            = DefinitionPartOf(
                method);

        while (true)
        {
            overrideChain
                .Add(
                    chainMember
                        .OriginalDefinition);

            if (chainMember
                    .PartialImplementationPart is { } implementationPart)
            {
                overrideChain
                    .Add(
                        implementationPart
                            .OriginalDefinition);
            }

            if (chainMember
                    .OverriddenMethod is not { } overridden)
            {
                return overrideChain;
            }

            chainMember
                = DefinitionPartOf(
                    overridden);
        }
    }

    // Every base-type method `method` HIDES: same name, same generic arity,
    // identical positional parameter types, and not overridden by `method`. A
    // hider and the member it hides must stay positionally aligned — when one
    // reorders alone the hide relationship silently changes (CS0109 is only a
    // warning, and base-typed call sites can silently rebind). A generic hider
    // whose parameter types involve its own type parameters is not matched
    // (conservative miss — its family may still reorder).
    private static IEnumerable<IMethodSymbol> HiddenBaseMethodsOf(
        IMethodSymbol method)
    {
        if (method
                .IsOverride
            || method.MethodKind != MethodKind.Ordinary)
        {
            yield break;
        }

        for (
            INamedTypeSymbol? baseType
                = method
                    .ContainingType
                    ?.BaseType;
            baseType is not null;
            baseType = baseType
                .BaseType)
        {
            foreach (var baseMethod in baseType
                    .GetMembers(
                        method
                            .Name)
                    .OfType<IMethodSymbol>())
            {
                if (HidesBaseMethod(baseMethod, method))
                {
                    yield return baseMethod;
                }
            }
        }
    }

    private static bool HidesBaseMethod(
        IMethodSymbol baseMethod,
        IMethodSymbol method)
    {
        if (baseMethod.Arity != method.Arity
            || baseMethod.Parameters.Length != method.Parameters.Length)
        {
            return false;
        }

        for (
            int index = 0;
            index < method.Parameters.Length;
            index++)
        {
            if (!SymbolEqualityComparer
                .Default
                .Equals(
                    method
                        .Parameters[index]
                        .Type,
                    baseMethod
                        .Parameters[index]
                        .Type))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Computes the old-index → new-index permutation for <paramref name="rootMethod"/>'s
    /// parameter list, applying the canonical-order rule (required group alphabetised,
    /// optional group alphabetised, a <c>CancellationToken</c> last within its optionality
    /// group; the <c>this</c> receiver and a <c>params</c> array are pinned).
    /// <c>permutation[oldIndex]</c> is
    /// the slot the parameter at <paramref name="oldIndex"/> moves to. The returned
    /// permutation is the identity when nothing moves.
    /// </summary>
    public static int[] PermutationOf(
        IMethodSymbol rootMethod)
    {
        var count
            = rootMethod
                .Parameters
                .Length;

        var permutation
            = new int[count];

        for (
            int index = 0;
            index < count;
            index++)
        {
            permutation[index]
                = index;
        }

        if (count < 2)
        {
            return permutation;
        }

        (
            int start,
            int end)
            = ReorderableBlock(
                rootMethod);

        if (end - start < 2)
        {
            return permutation;
        }

        var orderedOldIndices
            = Enumerable
                .Range(
                    start,
                    end - start)
                .OrderBy(oldIndex => GroupRank(rootMethod.Parameters[oldIndex]))
                .ThenBy(
                    oldIndex => rootMethod.Parameters[oldIndex].Name,
                    StringComparer.Ordinal)
                .ToArray();

        for (
            int offset = 0;
            offset < orderedOldIndices.Length;
            offset++)
        {
            permutation[orderedOldIndices[offset]]
                = start + offset;
        }

        return permutation;
    }

    // The reorderable block is every parameter after any leading this-extension
    // receiver and before a trailing params array. Both endpoints are language
    // requirements that pin those parameters in place; everything between is sorted.
    private static (int Start, int End) ReorderableBlock(
        IMethodSymbol method)
    {
        var start
            = method
                .IsExtensionMethod
                ? 1
                : 0;

        var end
            = method
                .Parameters
                .Length;

        if (end > start
            && method
                .Parameters[end - 1]
                .IsParams)
        {
            end--;
        }

        return (
            start,
            end);
    }

    // The canonical-order group of a parameter. A CancellationToken sorts last WITHIN its
    // optionality group, never to the absolute end: a required CancellationToken (rank 1)
    // closes the required group — placing it after an optional parameter would leave that
    // optional ahead of a required parameter (CS1737) — while an optional CancellationToken
    // (rank 3) closes the optional group. Required non-token params are rank 0, optional
    // non-token params rank 2. A `params` array never reaches here (it is pinned outside
    // the reorderable block).
    private static int GroupRank(
        IParameterSymbol parameter)
    {
        var isOptional
            = parameter
                .IsOptional
                || parameter
                    .HasExplicitDefaultValue;

        if (IsCancellationToken(parameter))
        {
            return isOptional
                ? 3
                : 1;
        }

        return isOptional
            ? 2
            : 0;
    }

    // The file-set compilation has no project references, so a type may fail to bind
    // and arrive as an IErrorTypeSymbol. Match on the simple name only so an
    // unresolved CancellationToken still sorts last.
    private static bool IsCancellationToken(
        IParameterSymbol parameter)
        => parameter.Type.Name == "CancellationToken";
}
