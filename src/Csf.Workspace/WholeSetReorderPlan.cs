using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// The intersected whole-set reorder plan: each surviving signature family's
/// canonical permutation, keyed by <see cref="FamilyKey"/>. A signature family is
/// present only if it survived the safety gate in every project / TFM in which it
/// appeared and every surviving permutation agreed (the intersection rule).
/// </summary>
/// <remarks>
/// Keyed by <see cref="FamilyKey"/> rather than <see cref="ISymbol"/>: a method's symbol
/// in its declaring project's compilation is a different reference from the same method's
/// metadata symbol in a referencing project's compilation, so a symbol-keyed map could
/// not serve both.
/// </remarks>
internal sealed class WholeSetReorderPlan
{
    public static readonly WholeSetReorderPlan Empty
        = new(
            new Dictionary<string, int[]>(
                StringComparer.Ordinal));

    private readonly IReadOnlyDictionary<string, int[]> _byFamilyKey;

    public WholeSetReorderPlan(
        IReadOnlyDictionary<string, int[]> byFamilyKey)
        => _byFamilyKey = byFamilyKey;

    public int Count
        => _byFamilyKey
            .Count;

    public IEnumerable<string> FamilyKeys
        => _byFamilyKey
            .Keys;

    public bool IsEmpty
        => _byFamilyKey.Count == 0;

    /// <summary>
    /// The permutation for the family of <paramref name="symbol"/>, or <c>null</c> when the
    /// plan does not reorder it. The symbol is resolved to its family root first, so an
    /// implementer, an override and the interface member all hit the same entry.
    /// </summary>
    public int[]? PermutationFor(
        ISymbol symbol)
        => ReorderFor(
            symbol)
            ?.Permutation;

    public int[]? PermutationForFamilyKey(
        string familyKey)
        => _byFamilyKey
            .TryGetValue(
                familyKey,
                out var permutation)
            ? permutation
            : null;

    /// <summary>
    /// The family of <paramref name="symbol"/> and its permutation, or <c>null</c> when the
    /// plan does not reorder it.
    /// </summary>
    public PlannedReorder? ReorderFor(
        ISymbol symbol)
    {
        var familyKey
            = FamilyKey
                .Of(
                    FamilyRootOrSelf(
                        symbol));

        return _byFamilyKey
            .TryGetValue(
                familyKey,
                out var permutation)
            ? new PlannedReorder(
                familyKey,
                permutation)
            : null;
    }

    // An indexer resolves through its accessor's family root, the key ConsiderIndexer
    // files the candidate under, so an implementing or overriding indexer finds the
    // interface or base entry rather than missing the plan.
    private static ISymbol FamilyRootOrSelf(
        ISymbol symbol)
        => symbol switch
        {
            IMethodSymbol method =>
                Csf
                    .Layout
                    .Rewriters
                    .Semantic
                    .ParameterReorder
                    .FamilyRootOf(
                        method),
            IPropertySymbol
            {
                IsIndexer: true
            } indexer =>
                Csf
                    .Layout
                    .Rewriters
                    .Semantic
                    .ParameterReorder
                    .IndexerFamilyRootOf(
                        indexer),
            _ => symbol,
        };

    /// <summary>This plan without the families of <paramref name="familyKeys"/>.</summary>
    public WholeSetReorderPlan Without(
        IReadOnlySet<string> familyKeys)
        => new(
            _byFamilyKey
                .Where(
                    entry =>
                        !familyKeys
                            .Contains(
                                entry.Key))
                .ToDictionary(
                    entry => entry.Key,
                    entry => entry.Value,
                    StringComparer.Ordinal));
}

/// <summary>A family the plan reorders and its permutation.</summary>
/// <param name="Permutation">Where each parameter moves: old index to new index.</param>
internal readonly record struct PlannedReorder(
    string FamilyKey,
    int[] Permutation);
