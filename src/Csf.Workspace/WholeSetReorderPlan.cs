using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// The intersected whole-set reorder plan: for each target framework, the
/// <see cref="ISymbol"/> → permutation map to apply when rewriting that TFM's
/// compilation. A signature family is present only if it survived the safety gate
/// in every TFM in which it appeared (the intersection rule).
/// </summary>
internal sealed class WholeSetReorderPlan
{
    private static readonly IReadOnlyDictionary<ISymbol, int[]> EmptyPlan = new Dictionary<ISymbol, int[]>(
        SymbolEqualityComparer.Default);

    // TFM moniker -> (member symbol -> permutation) for that TFM's compilation.
    private readonly IReadOnlyDictionary<string, IReadOnlyDictionary<ISymbol, int[]>> _byMoniker;

    public WholeSetReorderPlan(
        IReadOnlyDictionary<string, IReadOnlyDictionary<ISymbol, int[]>> byMoniker)
        => _byMoniker = byMoniker;

    /// <summary>True when no family is reordered in any target framework.</summary>
    public bool IsEmpty
        => _byMoniker
            .Values
            .All(plan => plan.Count == 0);

    /// <summary>The member → permutation map for <paramref name="targetFramework"/>.</summary>
    public IReadOnlyDictionary<ISymbol, int[]> ForTfm(
        TargetFramework targetFramework)
        => _byMoniker
            .TryGetValue(
                targetFramework
                .Moniker,
                out var plan)
            ? plan
            : EmptyPlan;
}
