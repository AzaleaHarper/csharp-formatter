using System;
using System.Collections.Generic;
using System.Linq;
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
                    slot % 2 == 0
                        ? reordered[slot / 2]
                        : syntaxNodeOrTokenList[slot]);
        }

        return SyntaxFactory.SeparatedList<T>(
            rebuilt);
    }

    /// <summary>
    /// Walks up to the <em>family root</em> of <paramref name="methodSymbol"/> — the
    /// canonical member whose parameter order the whole signature family follows.
    /// </summary>
    public static IMethodSymbol FamilyRootOf(
        IMethodSymbol methodSymbol)
    {
        HashSet<IMethodSymbol> visited
            = new(
                SymbolEqualityComparer.Default);

        var root
            = methodSymbol;

        while (visited.Add(root))
        {
            var lifted
                = InterfaceMemberOf(
                    TopmostOverridden(
                        root));

            if (SymbolEqualityComparer.Default.Equals(lifted, root))
            {
                return root;
            }

            root
                = lifted;
        }

        return root;
    }

    private static IMethodSymbol InterfaceMemberOf(
        IMethodSymbol methodSymbol)
    {
        if (methodSymbol.ContainingType.TypeKind == TypeKind.Interface)
        {
            return methodSymbol;
        }

        for (
            INamedTypeSymbol? type = methodSymbol.ContainingType;
            type is not null;
            type = type.BaseType)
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
            = methodSymbol;

        while (iMethodSymbol
                .OverriddenMethod is { } overridden)
        {
            iMethodSymbol
                = overridden;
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
        var iMethodSymbol
            = indexer.GetMethod ?? indexer.SetMethod;

        if (iMethodSymbol is null)
        {
            return indexer;
        }

        return FamilyRootOf(iMethodSymbol).AssociatedSymbol as IPropertySymbol
            ?? indexer;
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
            INamedTypeSymbol? baseType = type.BaseType;
            baseType is not null;
            baseType = baseType.BaseType)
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
            && method.Parameters[end - 1].IsParams)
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
            = parameter.IsOptional || parameter.HasExplicitDefaultValue;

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
