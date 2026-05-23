using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// The result of one <see cref="ReorderPlanner"/> run over one
/// <see cref="Microsoft.CodeAnalysis.CSharp.CSharpCompilation"/>.
/// </summary>
/// <param name="ConsideredFamilyKeys">
/// Every signature-family <see cref="FamilyKey"/> that became a reorder candidate
/// in THIS compilation, INCLUDING families the local safety gate later blocked.
/// The cross-(project, TFM) intersection needs this to tell "the family did not
/// appear in this compilation" apart from "it appeared and was blocked".
/// </param>
/// <param name="FamilyKeyOf">Each surviving member symbol mapped to its family key.</param>
/// <param name="MemberByFamilyKey">
/// Each surviving family key mapped to one representative surviving member — the
/// inverse of <see cref="FamilyKeyOf"/>. Lets the intersection builder check a
/// family's surviving permutation by O(1) lookup instead of scanning every member.
/// </param>
/// <param name="Permutations">Each surviving member symbol mapped to its permutation.</param>
/// <param name="UnrewritableReferenceFamilyKeys">
/// Every family key the safety gate saw at an UNREWRITABLE reference position in
/// this compilation — a method group, <c>nameof</c>, dynamic dispatch, an
/// unresolved invocation / object-creation, or a collection-initializer
/// <c>Add</c> call. Used by the per-(project, TFM) intersection to gate
/// candidates that THIS compilation does not own but references unrewritably:
/// the family is the union of all considering compilations' candidate keys, and
/// any compilation that records an unrewritable reference to such a family
/// blocks it for the whole universe.
/// </param>
internal sealed record ReorderPlan(
    IReadOnlySet<string> ConsideredFamilyKeys,
    IReadOnlyDictionary<ISymbol, string> FamilyKeyOf,
    IReadOnlyDictionary<string, ISymbol> MemberByFamilyKey,
    IReadOnlyDictionary<ISymbol, int[]> Permutations,
    IReadOnlySet<string> UnrewritableReferenceFamilyKeys);
