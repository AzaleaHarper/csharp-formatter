using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// The intersected whole-set reorder plan: each surviving signature family's
/// canonical permutation, keyed by <see cref="FamilyKey"/>. A signature family is
/// present only if it survived the safety gate in every project / TFM in which it
/// appeared and every surviving permutation agreed (the intersection rule).
/// </summary>
/// <remarks>
/// <para>
/// The plan is keyed by <em>family key</em> (the cross-compilation-stable
/// documentation-comment ID), NOT by <see cref="ISymbol"/>. This is the only key
/// type that survives crossing compilation boundaries: a method's
/// <c>IMethodSymbol</c> instance in its declaring project's
/// <see cref="Microsoft.CodeAnalysis.CSharp.CSharpCompilation"/> is a different
/// reference from the same logical method's metadata symbol in a referencing
/// project's compilation, so an <c>ISymbol</c>-keyed map cannot serve both.
/// </para>
/// <para>
/// <see cref="CallSiteAndDeclarationRewriter"/> looks up each method symbol it
/// encounters by computing its family key on demand.
/// </para>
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

    /// <summary>The number of signature families this plan would reorder.</summary>
    public int Count
        => _byFamilyKey
            .Count;

    /// <summary>Every family key the plan reorders, in plan-storage order.</summary>
    public IEnumerable<string> FamilyKeys
        => _byFamilyKey
            .Keys;

    /// <summary>True when no family is reordered.</summary>
    public bool IsEmpty
        => _byFamilyKey.Count == 0;

    /// <summary>
    /// The permutation to apply to the family rooted at <paramref name="symbol"/>,
    /// or <c>null</c> when the family is not in the plan. <paramref name="symbol"/>
    /// is the symbol the rewriter sees at the call / declaration site; the lookup
    /// resolves it to its family root before consulting the plan, so an
    /// implementer / override / interface-declared member all hit the same entry.
    /// </summary>
    public int[]? PermutationFor(
        ISymbol symbol)
        => ReorderFor(
            symbol)
            ?.Permutation;

    /// <summary>
    /// The permutation associated with <paramref name="familyKey"/>, or
    /// <c>null</c> when the family is not in the plan. Used by the verifier
    /// and tests; the rewriter uses <see cref="PermutationFor(ISymbol)"/>.
    /// </summary>
    public int[]? PermutationForFamilyKey(
        string familyKey)
        => _byFamilyKey
            .TryGetValue(
                familyKey,
                out var permutation)
            ? permutation
            : null;

    /// <summary>
    /// The family <paramref name="symbol"/> belongs to and its permutation, or <c>null</c>
    /// when the plan does not reorder it; the lookup of <see cref="PermutationFor"/>.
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

    // A method's reorder family root walks through every base / interface
    // implementation; an indexer routes through its accessor's family root (the same
    // key ConsiderIndexer files the candidate under, so an implementing/overriding
    // indexer resolves to the interface/base root rather than missing the plan). Other
    // symbols have no family-root walk and stay as themselves.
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
/// <param name="FamilyKey">The family's key.</param>
/// <param name="Permutation">Where each parameter moves: old index to new index.</param>
internal readonly record struct PlannedReorder(
    string FamilyKey,
    int[] Permutation);
