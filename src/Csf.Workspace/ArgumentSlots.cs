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
    // A reordered method is called from many sites, each named argument of which would
    // otherwise scan the parameter list.
    private readonly Dictionary<IMethodSymbol, Dictionary<string, int>>
        _parameterIndexByName
            = new(
                SymbolEqualityComparer.Default);

    /// <summary>
    /// Maps every written argument to its parameter index, or <c>null</c> when one cannot be
    /// mapped. A positional argument binds to the parameter at its own position even after
    /// a named one, by C#'s non-trailing named argument rule.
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

            if (argumentSyntax.NameColon is { } nameColon)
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
            = Enumerable.Range(
                0,
                paramsBoundary)
                .OrderBy(
                    argIndex => NewParameterIndex(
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
                index
                    < callee
                        .Parameters
                        .Length;
                index++)
            {
                byName[
                    callee
                        .Parameters[index]
                        .Name]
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
            = bindings.Length;

        if (callee
            .Parameters
            .Length
            > 0
            && callee
                .Parameters[^1]
                .IsParams)
        {
            var paramsParameterIndex
                = callee
                    .Parameters
                    .Length
                - 1;

            while (paramsBoundary > 0
                && bindings[
                    paramsBoundary - 1]
                    .ParameterIndex
                    >= paramsParameterIndex)
            {
                paramsBoundary--;
            }
        }

        return paramsBoundary;
    }

    /// <summary>
    /// The slot permutation to apply to the argument list as written, when every argument is
    /// positional and the reorder keeps them a contiguous run from the same slot; <c>null</c>
    /// when a positional call would bind wrongly, so the call must be named instead.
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

internal readonly record struct ArgumentBinding(
    ArgumentSyntax Argument,
    int ParameterIndex);
