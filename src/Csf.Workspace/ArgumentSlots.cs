using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Workspace;

/// <summary>
/// Where a parameter reorder puts each argument of a call.
/// <see cref="CallSiteAndDeclarationRewriter"/> moves the arguments to these slots, and
/// <see cref="ReorderPlanner"/> checks the same slots with <see cref="Csf.Layout.Rewriters.Semantic.ArgumentEvaluationOrder"/>,
/// so the plan and the rewrite agree on where every argument goes.
/// </summary>
internal sealed class ArgumentSlots
{
    // Per-callee parameter-name -> parameter-index map, built once and reused for every named
    // argument bound to that callee. A reordered method is typically called from many call
    // sites; without the cache each named argument re-scans the parameter list linearly.
    private readonly Dictionary<IMethodSymbol, Dictionary<string, int>>
        _parameterIndexByName
            = new(
                SymbolEqualityComparer.Default);

    /// <summary>
    /// Maps every written argument to its parameter index. A named argument binds by name; a
    /// positional argument binds to the parameter at its own ordinal position (C#'s
    /// non-trailing-named-argument rule guarantees this). Returns <c>null</c> if any argument
    /// cannot be mapped.
    /// </summary>
    public ArgumentBinding[]? Bind(
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        IMethodSymbol callee,
        int indexShift)
    {
        var bindings
            = new ArgumentBinding[arguments.Count];

        for (
            int argIndex = 0;
            argIndex < arguments.Count;
            argIndex++)
        {
            var argumentSyntax
                = arguments[argIndex];

            int parameterIndex;

            if (argumentSyntax
                    .NameColon is { } nameColon)
            {
                parameterIndex
                    = ParameterIndexOfName(
                        callee,
                        nameColon
                            .Name
                            .Identifier
                            .ValueText);

                if (parameterIndex < 0)
                {
                    return null;
                }
            }
            else
            {
                parameterIndex
                    = argIndex + indexShift;
            }

            bindings[argIndex]
                = new ArgumentBinding(
                    argumentSyntax,
                    parameterIndex);
        }

        return bindings;
    }

    /// <summary>True when <paramref name="candidate"/> holds every index below its length once.</summary>
    public static bool IsPermutation(
        int[] candidate)
    {
        var seen
            = new bool[candidate.Length];

        foreach (int value in candidate)
        {
            if (value < 0
                || value >= candidate.Length
                || seen[value])
            {
                return false;
            }

            seen[value]
                = true;
        }

        return true;
    }

    /// <summary>
    /// The slots of the named form: every argument ahead of a trailing <c>params</c> tail, in
    /// the new order of the parameters it binds to, then the tail where it was. Named binding
    /// is order-independent, so the call stays correct whatever the new declaration order is.
    /// </summary>
    public static int[] Named(
        ArgumentBinding[] bindings,
        IMethodSymbol callee,
        int[] permutation)
    {
        var paramsBoundary
            = ParamsBoundary(
                bindings,
                callee);

        var slots
            = new int[bindings.Length];

        var byNewParameterIndex
            = Enumerable
                .Range(
                    0,
                    paramsBoundary)
                .OrderBy(
                    argIndex =>
                        NewParameterIndex(
                            bindings[argIndex].ParameterIndex,
                            permutation));

        var slot
            = 0;

        foreach (var argIndex in byNewParameterIndex)
        {
            slots[argIndex]
                = slot++;
        }

        for (
            int argIndex = paramsBoundary;
            argIndex < bindings.Length;
            argIndex++)
        {
            slots[argIndex]
                = argIndex;
        }

        return slots;
    }

    /// <summary>
    /// The slot each argument takes, by written position, once the parameters of
    /// <paramref name="callee"/> move by <paramref name="permutation"/>; <c>null</c> when an
    /// argument binds to no parameter, which leaves the call as written. The arguments are
    /// permuted in place when <see cref="Positional"/> allows it and named otherwise
    /// (<see cref="Named"/>).
    /// </summary>
    public int[]? Of(
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        IMethodSymbol callee,
        int indexShift,
        int[] permutation)
        => Bind(
            arguments,
            callee,
            indexShift) is { } bindings
            ? Positional(
                bindings,
                indexShift,
                permutation)
                ?? Named(
                    bindings,
                    callee,
                    permutation)
            : null;

    /// <summary>The index of the parameter of <paramref name="callee"/> named <paramref name="name"/>, or -1.</summary>
    public int ParameterIndexOfName(
        IMethodSymbol callee,
        string name)
    {
        if (!_parameterIndexByName
            .TryGetValue(
                callee,
                out var byName))
        {
            byName
                = new(
                    callee
                        .Parameters
                        .Length,
                    StringComparer.Ordinal);

            for (
                int index = 0;
                index < callee.Parameters.Length;
                index++)
            {
                byName[callee.Parameters[index].Name]
                    = index;
            }

            _parameterIndexByName[callee]
                = byName;
        }

        return byName
            .TryGetValue(
                name,
                out int parameterIndex)
            ? parameterIndex
            : -1;
    }

    /// <summary>
    /// The written position of the first argument that feeds the trailing <c>params</c> array;
    /// the argument count when none does. Those arguments cannot be named individually and
    /// never move (<c>params</c> is pinned), so they stay positional at the tail. A binding's
    /// parameter index counts a reduced call's receiver (<see cref="Bind"/>), as the
    /// parameters of <paramref name="callee"/> do.
    /// </summary>
    public static int ParamsBoundary(
        ArgumentBinding[] bindings,
        IMethodSymbol callee)
    {
        var paramsBoundary
            = bindings
                .Length;

        if (callee.Parameters.Length > 0
            && callee
                .Parameters[^1]
                .IsParams)
        {
            var paramsParameterIndex
                = callee.Parameters.Length - 1;

            while (paramsBoundary > 0
                && bindings[paramsBoundary - 1]
                    .ParameterIndex
                    >= paramsParameterIndex)
            {
                paramsBoundary--;
            }
        }

        return paramsBoundary;
    }

    /// <summary>
    /// When every argument is positional and the reorder keeps them a contiguous run starting
    /// at the same slot, returns the slot permutation to apply directly to the argument list.
    /// Returns <c>null</c> when a positional re-emit would not bind correctly: the call is then
    /// named (<see cref="Named"/>).
    /// </summary>
    public static int[]? Positional(
        ArgumentBinding[] bindings,
        int indexShift,
        int[] permutation)
    {
        var argumentPermutation
            = new int[bindings.Length];

        for (
            int argIndex = 0;
            argIndex < bindings.Length;
            argIndex++)
        {
            if (bindings[argIndex]
                    .Argument
                    .NameColon is not null)
            {
                return null;
            }

            var newArgIndex
                = NewParameterIndex(
                    bindings[argIndex].ParameterIndex,
                    permutation)
                    - indexShift;

            if (newArgIndex < 0
                || newArgIndex >= bindings.Length)
            {
                return null;
            }

            argumentPermutation[argIndex]
                = newArgIndex;
        }

        return IsPermutation(
            argumentPermutation)
            ? argumentPermutation
            : null;
    }

    private static int NewParameterIndex(
        int parameterIndex,
        int[] permutation)
        => parameterIndex < permutation.Length
            ? permutation[parameterIndex]
            : parameterIndex;
}

/// <summary>One written argument paired with the index of the parameter it binds to.</summary>
internal readonly record struct ArgumentBinding(
    ArgumentSyntax Argument,
    int ParameterIndex);
