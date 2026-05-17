using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Shared parameter-reordering logic: family-root resolution and the canonical
/// permutation of a parameter list. Used by the whole-set parameter-reorder pre-pass
/// (<c>Csf.Workspace.WholeSetParameterReorder</c>) so the declaration-side ordering
/// rules live in exactly one place.
/// </summary>
/// <remarks>
/// <para>
/// REQUIRED-BLOCK-ONLY PERMUTATION. Only the contiguous block of <em>required</em>
/// parameters — the parameters after any leading <c>this</c>-extension receiver and
/// before the first optional / <c>params</c> parameter — is reordered. Every call
/// site passes all required arguments positionally before any optional ones, so
/// permuting only the required prefix is always a safe positional permutation at
/// every call site: it never needs named arguments and never breaks on an omitted
/// trailing optional. Optional and <c>params</c> parameters keep their original
/// relative order. Within the required block, alphabetical order applies, but a
/// <c>CancellationToken</c> sorts last (the universal exception).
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
    /// Computes the old-index → new-index permutation for <paramref name="rootMethod"/>'s
    /// parameter list, applying the required-block-only rule. <c>permutation[oldIndex]</c>
    /// is the slot the parameter at <paramref name="oldIndex"/> moves to. The returned
    /// permutation is the identity when nothing moves.
    /// </summary>
    public static int[] PermutationOf(IMethodSymbol rootMethod)
    {
        int count = rootMethod.Parameters.Length;
        var permutation = new int[count];
        for (int index = 0; index < count; index++)
        {
            permutation[index] = index;
        }
        if (count < 2)
        {
            return permutation;
        }

        (int start, int end) = RequiredBlock(rootMethod);
        if (end - start < 2)
        {
            return permutation;
        }

        int[] orderedOldIndices = Enumerable.Range(start, end - start)
            .OrderBy(oldIndex => IsCancellationToken(rootMethod.Parameters[oldIndex]) ? 1 : 0)
            .ThenBy(oldIndex => rootMethod.Parameters[oldIndex].Name, StringComparer.Ordinal)
            .ToArray();

        for (int offset = 0; offset < orderedOldIndices.Length; offset++)
        {
            permutation[orderedOldIndices[offset]] = start + offset;
        }
        return permutation;
    }

    /// <summary>True when <paramref name="permutation"/> moves no element.</summary>
    public static bool IsIdentity(int[] permutation)
    {
        for (int index = 0; index < permutation.Length; index++)
        {
            if (permutation[index] != index)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Walks up to the <em>family root</em> of <paramref name="methodSymbol"/> — the
    /// canonical member whose parameter order the whole signature family follows.
    /// </summary>
    public static IMethodSymbol FamilyRootOf(IMethodSymbol methodSymbol)
    {
        var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        IMethodSymbol root = methodSymbol;
        while (visited.Add(root))
        {
            IMethodSymbol lifted = InterfaceMemberOf(TopmostOverridden(root));
            if (SymbolEqualityComparer.Default.Equals(lifted, root))
            {
                return root;
            }
            root = lifted;
        }
        return root;
    }

    /// <summary>
    /// Reports whether <paramref name="symbol"/> is declared in the compilation's
    /// file set — its symbol has a source <see cref="Location"/>. A metadata-only symbol
    /// (e.g. <see cref="object.Equals(object)"/>) is not in source and cannot be reordered.
    /// </summary>
    public static bool IsInSource(ISymbol symbol)
        => symbol.Locations.Any(location => location.IsInSource);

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
        if (elements.Count != permutation.Length || IsIdentity(permutation))
        {
            return elements;
        }

        var reordered = new T[elements.Count];
        for (int oldIndex = 0; oldIndex < elements.Count; oldIndex++)
        {
            reordered[permutation[oldIndex]] = elements[oldIndex];
        }

        SyntaxNodeOrTokenList withSeparators = elements.GetWithSeparators();
        var rebuilt = new List<SyntaxNodeOrToken>(withSeparators.Count);
        for (int slot = 0; slot < withSeparators.Count; slot++)
        {
            // Even slots are element nodes, odd slots are separators.
            rebuilt.Add(slot % 2 == 0 ? reordered[slot / 2] : withSeparators[slot]);
        }
        return SyntaxFactory.SeparatedList<T>(rebuilt);
    }

    // The required block is the contiguous run of parameters after any leading
    // this-extension receiver and before the first optional / params parameter.
    private static (int Start, int End) RequiredBlock(IMethodSymbol method)
    {
        int start = method.IsExtensionMethod ? 1 : 0;
        int end = start;
        while (end < method.Parameters.Length && IsRequired(method.Parameters[end]))
        {
            end++;
        }
        return (start, end);
    }

    private static bool IsRequired(IParameterSymbol parameter)
        => !parameter.IsParams && !parameter.IsOptional && !parameter.HasExplicitDefaultValue;

    // The file-set compilation has no project references, so a type may fail to bind
    // and arrive as an IErrorTypeSymbol. Match on the simple name only so an
    // unresolved CancellationToken still sorts last.
    private static bool IsCancellationToken(IParameterSymbol parameter)
        => parameter.Type.Name == "CancellationToken";

    private static IMethodSymbol InterfaceMemberOf(IMethodSymbol methodSymbol)
    {
        if (methodSymbol.ContainingType.TypeKind == TypeKind.Interface)
        {
            return methodSymbol;
        }

        for (INamedTypeSymbol? type = methodSymbol.ContainingType;
            type is not null;
            type = type.BaseType)
        {
            IMethodSymbol? interfaceMember = InterfaceMemberImplementedBy(methodSymbol, type);
            if (interfaceMember is not null)
            {
                return interfaceMember;
            }
        }

        return methodSymbol;
    }

    private static IMethodSymbol? InterfaceMemberImplementedBy(
        IMethodSymbol methodSymbol,
        INamedTypeSymbol implementingType)
        => implementingType.AllInterfaces
            .SelectMany(interfaceType => interfaceType.GetMembers().OfType<IMethodSymbol>())
            .FirstOrDefault(interfaceMethod => SymbolEqualityComparer.Default.Equals(
                implementingType.FindImplementationForInterfaceMember(interfaceMethod),
                methodSymbol));

    private static IMethodSymbol TopmostOverridden(IMethodSymbol methodSymbol)
    {
        IMethodSymbol topmost = methodSymbol;
        while (topmost.OverriddenMethod is { } overridden)
        {
            topmost = overridden;
        }
        return topmost;
    }
}
