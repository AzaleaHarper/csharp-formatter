using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <content>Whether a permutation would collide with an overload or make a call ambiguous.</content>
internal sealed partial class ReorderPlanner
{
    // Some k arguments bind both lists with no winner: k at least each list's required count,
    // k under each list's total (a list needing no default would win the tie-break), and the
    // first k types pairwise identical.
    internal static bool PrefixAmbiguous(
        IReadOnlyList<IParameterSymbol> first,
        IReadOnlyList<IParameterSymbol> second)
    {
        // A params tail is ReorderCausesAmbiguityWith's.
        if (HasParamsTail(first)
            || HasParamsTail(second))
        {
            return false;
        }

        var lowestAmbiguousArgCount
            = Math.Max(
                RequiredCount(first),
                RequiredCount(second));

        var highestAmbiguousArgCount
            = Math.Min(
                first.Count,
                second.Count)
            - 1;

        for (int argCount = lowestAmbiguousArgCount;
             argCount <= highestAmbiguousArgCount;
             argCount++)
        {
            if (FirstTypesIdentical(
                argCount,
                first,
                second))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasParamsTail(
        IReadOnlyList<IParameterSymbol> parameters)
        => parameters.Count > 0
        && parameters[^1].IsParams;

    private static int RequiredCount(
        IReadOnlyList<IParameterSymbol> parameters)
    {
        var required
            = 0;

        foreach (var parameter in parameters)
        {
            if (parameter.IsOptional || parameter.HasExplicitDefaultValue)
            {
                break;
            }

            required++;
        }

        return required;
    }

    private static bool FirstTypesIdentical(
        int count,
        IReadOnlyList<IParameterSymbol> first,
        IReadOnlyList<IParameterSymbol> second)
    {
        for (int index = 0;
             index < count;
             index++)
        {
            if (!TypesIdenticalUnderTypeParameterPositions(
                first[index].Type,
                second[index].Type))
            {
                return false;
            }
        }

        return true;
    }

    // The ambiguity the identity check misses: reordered to `(Policy, object)` next to a
    // sibling `(object, params IRequirement[])`, a call passing `(policy, requirement)`
    // fits both, and neither is better at every position (CS0121). Blocks when the
    // reordered parameters are pairwise applicable against the sibling's, a params
    // expansion included.
    internal static bool ReorderCausesAmbiguityWith(
        IReadOnlyList<ITypeSymbol> reorderedTypes,
        IReadOnlyList<IParameterSymbol> sibling)
    {
        if (sibling.Count == 0
            || reorderedTypes.Count == 0)
        {
            return false;
        }

        var siblingIsParams
            = sibling[^1].IsParams;

        if (sibling.Count != reorderedTypes.Count
            && !siblingIsParams)
        {
            return false;
        }

        // Both applicable is not yet ambiguous: `(string)` beats `(object)` by better
        // conversion. It takes each side more specific at some position.
        var anyMnewStrictlyBetter
            = false;

        var anySiblingStrictlyBetter
            = false;

        for (int index = 0;
             index < reorderedTypes.Count;
             index++)
        {
            var iTypeSymbol
                = SiblingParamTypeAt(
                    index,
                    sibling,
                    siblingIsParams);

            if (iTypeSymbol is null
                || !IsImplicitlyConvertibleOrBaseType(
                    reorderedTypes[index],
                    iTypeSymbol))
            {
                return false;
            }

            if (IsStrictlyMoreSpecific(
                iTypeSymbol,
                reorderedTypes[index]))
            {
                anyMnewStrictlyBetter
                    = true;
            }
            else if (IsStrictlyMoreSpecific(
                reorderedTypes[index],
                iTypeSymbol))
            {
                anySiblingStrictlyBetter
                    = true;
            }
        }

        return anyMnewStrictlyBetter && anySiblingStrictlyBetter;
    }

    private static ITypeSymbol? SiblingParamTypeAt(
        int index,
        IReadOnlyList<IParameterSymbol> sibling,
        bool siblingIsParams)
    {
        if (index
            < sibling.Count - 1
            || !siblingIsParams
                && index < sibling.Count)
        {
            return sibling[index].Type;
        }

        if (!siblingIsParams)
        {
            return null;
        }

        // At or past the sibling's params position either the array or an element fits.
        if (sibling[^1].Type is not IArrayTypeSymbol arrayType)
        {
            return null;
        }

        return arrayType.ElementType;
    }

    // Whether one argument type could fit both `a` and `b`: identical, either `object`, or
    // one a base or interface of the other. Symmetric, unlike assignability: the question
    // is whether a call could bind either overload, not which way the conversion runs.
    private static bool IsImplicitlyConvertibleOrBaseType(
        ITypeSymbol a,
        ITypeSymbol b)
    {
        if (TypesIdenticalUnderTypeParameterPositions(
            a,
            b))
        {
            return true;
        }

        if (a.SpecialType == SpecialType.System_Object
            || b.SpecialType == SpecialType.System_Object)
        {
            return true;
        }

        return IsBaseOrInterfaceOf(
            a,
            b)
            || IsBaseOrInterfaceOf(
                b,
                a);
    }

    // Better conversion's sense: a proper subtype, or anything against `object`.
    private static bool IsStrictlyMoreSpecific(
        ITypeSymbol baseline,
        ITypeSymbol candidate)
    {
        if (TypesIdenticalUnderTypeParameterPositions(
            candidate,
            baseline))
        {
            return false;
        }

        if (baseline.SpecialType == SpecialType.System_Object
            && candidate.SpecialType != SpecialType.System_Object)
        {
            return true;
        }

        return IsBaseOrInterfaceOf(
            candidate,
            baseline);
    }

    // Two generic methods declare distinct type-parameter symbols, so by symbol identity
    // `M<T>(T)` and a sibling `M<T>(T)` differ. The compiler compares them by position, as
    // here, through constructed generics and arrays. Across arities a positional match
    // over-approximates, which only over-blocks.
    private static bool TypesIdenticalUnderTypeParameterPositions(
        ITypeSymbol first,
        ITypeSymbol second)
    {
        if (first is ITypeParameterSymbol
            {
                TypeParameterKind: TypeParameterKind.Method,
            } firstTypeParameter
            && second is ITypeParameterSymbol
            {
                TypeParameterKind: TypeParameterKind.Method,
            } secondTypeParameter)
        {
            return firstTypeParameter.Ordinal == secondTypeParameter.Ordinal;
        }

        if (first is INamedTypeSymbol
            {
                IsGenericType: true,
            } firstNamed
            && second is INamedTypeSymbol
            {
                IsGenericType: true,
            } secondNamed)
        {
            return SymbolEqualityComparer.Default
                .Equals(
                    firstNamed.OriginalDefinition,
                    secondNamed.OriginalDefinition)
                && firstNamed
                    .TypeArguments
                    .Length
                    == secondNamed
                        .TypeArguments
                        .Length
                && firstNamed
                    .TypeArguments
                    .Zip(secondNamed.TypeArguments)
                    .All(
                        pair => TypesIdenticalUnderTypeParameterPositions(
                            pair.First,
                            pair.Second));
        }

        if (first is IArrayTypeSymbol firstArray
            && second is IArrayTypeSymbol secondArray)
        {
            return firstArray.Rank == secondArray.Rank
                && TypesIdenticalUnderTypeParameterPositions(
                    firstArray.ElementType,
                    secondArray.ElementType);
        }

        return SymbolEqualityComparer.Default
            .Equals(
                first,
                second);
    }

    private static bool IsBaseOrInterfaceOf(
        ITypeSymbol child,
        ITypeSymbol parent)
    {
        for (INamedTypeSymbol? baseType = child.BaseType;
             baseType is not null;
             baseType = baseType.BaseType)
        {
            if (SymbolEqualityComparer.Default
                .Equals(
                    baseType,
                    parent))
            {
                return true;
            }
        }

        foreach (var iInterface in child.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default
                .Equals(
                    iInterface,
                    parent))
            {
                return true;
            }
        }

        return false;
    }

    // Only the family root's type reaches this walk, so a same-family override is never a
    // false collision: the root's ancestors are outside the family.
    internal static IEnumerable<INamedTypeSymbol> SelfAndInheritedScopes(
        INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type;
             current is not null;
             current = current.BaseType)
        {
            yield return current;
        }

        if (type.TypeKind != TypeKind.Interface)
        {
            yield break;
        }

        foreach (var inheritedInterface in type.AllInterfaces)
        {
            yield return inheritedInterface;
        }
    }

    // On the same type the collision is CS0111 (`M(A, B)` and `M(B, A)` both reorder to
    // `M(A, B)`); on an inherited one it compiles, with at most a CS0108 hiding warning, and
    // every call that bound the base method rebinds to the reordered one.
    private static bool ReorderCreatesOverloadCollision(
        IMethodSymbol method,
        int[] permutation)
    {
        var iNamedTypeSymbol
            = method.ContainingType;

        if (iNamedTypeSymbol is null)
        {
            return false;
        }

        var reorderedTypes
            = PermutedParameterTypes(
                method,
                permutation);

        foreach (var scope in SelfAndInheritedScopes(iNamedTypeSymbol))
        {
            foreach (ISymbol member in scope.GetMembers(method.Name))
            {
                if (member is not IMethodSymbol sibling
                    || SymbolEqualityComparer.Default
                        .Equals(
                            sibling.OriginalDefinition,
                            method.OriginalDefinition))
                {
                    continue;
                }

                if (HasSameParameterTypes(
                    reorderedTypes,
                    sibling))
                {
                    return true;
                }

                if (ReorderCausesAmbiguityWith(
                    reorderedTypes,
                    sibling.Parameters))
                {
                    return true;
                }

                if (ReorderCreatesOptionalPrefixAmbiguityWith(
                    method,
                    permutation,
                    sibling))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static ITypeSymbol[] PermutedParameterTypes(
        IMethodSymbol method,
        int[] permutation)
    {
        var iTypeSymbols
            = new ITypeSymbol[method.Parameters.Length];

        for (int index = 0;
             index
                 < method
                     .Parameters
                     .Length;
             index++)
        {
            var newIndex
                = index < permutation.Length
                ? permutation[index]
                : index;

            iTypeSymbols[newIndex]
                = method
                    .Parameters[index]
                    .Type;
        }

        return iTypeSymbols;
    }

    private static bool HasSameParameterTypes(
        ITypeSymbol[] reorderedTypes,
        IMethodSymbol sibling)
    {
        if (sibling
            .Parameters
            .Length
            != reorderedTypes.Length)
        {
            return false;
        }

        for (int index = 0;
             index < reorderedTypes.Length;
             index++)
        {
            if (!TypesIdenticalUnderTypeParameterPositions(
                reorderedTypes[index],
                sibling
                    .Parameters[index]
                    .Type))
            {
                return false;
            }
        }

        return true;
    }

    // The ambiguity with optionals: reordered, the method's leading parameter types can
    // equal a sibling overload's, and a call passing that many arguments binds both
    // (CS0121). Decided on the declarations, so a caller in another project, which a
    // per-compilation verify cannot see, is covered too.
    private static bool ReorderCreatesOptionalPrefixAmbiguityWith(
        IMethodSymbol method,
        int[] permutation,
        IMethodSymbol sibling)
    {
        var reorderedParameters
            = PermutedParameters(
                method,
                permutation);

        if (!PrefixAmbiguous(
            reorderedParameters,
            sibling.Parameters))
        {
            return false;
        }

        // An input already ambiguous never compiled; the reorder changes nothing about it.
        return !PrefixAmbiguous(
            method.Parameters,
            sibling.Parameters);
    }

    private static IParameterSymbol[] PermutedParameters(
        IMethodSymbol method,
        int[] permutation)
    {
        var reordered
            = new IParameterSymbol[method.Parameters.Length];

        for (int index = 0;
             index
                 < method
                     .Parameters
                     .Length;
             index++)
        {
            var newIndex
                = index < permutation.Length
                ? permutation[index]
                : index;

            reordered[newIndex]
                = method.Parameters[index];
        }

        return reordered;
    }
}
