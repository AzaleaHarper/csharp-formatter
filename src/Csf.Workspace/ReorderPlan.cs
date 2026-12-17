using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// The result of one <see cref="ReorderPlanner"/> run over one
/// <see cref="Microsoft.CodeAnalysis.CSharp.CSharpCompilation"/>.
/// </summary>
/// <param name="ConsideredFamilyKeys">
/// Every family that became a reorder candidate in this compilation, the ones the
/// local safety gate then blocked included: the cross-(project, TFM) intersection
/// must tell "did not appear here" apart from "appeared and was blocked".
/// </param>
/// <param name="MemberByFamilyKey">
/// The inverse of <see cref="FamilyKeyOf"/>, one representative member per surviving
/// family, so the intersection finds a family's permutation without scanning members.
/// </param>
/// <param name="UnrewritableReferenceFamilyKeys">
/// Every family the safety gate saw at a position it cannot rewrite (a method group,
/// <c>nameof</c>, dynamic dispatch, an unresolved call, a collection-initializer
/// <c>Add</c>). A compilation that does not own a family can still reference it this
/// way, and one such reference anywhere blocks the family for the whole universe.
/// </param>
internal sealed record ReorderPlan(
    IReadOnlySet<string> ConsideredFamilyKeys,
    IReadOnlyDictionary<ISymbol, string> FamilyKeyOf,
    IReadOnlyDictionary<string, ISymbol> MemberByFamilyKey,
    IReadOnlyDictionary<ISymbol, int[]> Permutations,
    IReadOnlySet<string> UnrewritableReferenceFamilyKeys);
