using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// The result of one <see cref="ReorderPlanner"/> run over one compilation.
/// </summary>
/// <param name="ConsideredFamilyKeys">
/// Every signature-family <see cref="FamilyKey"/> that became a reorder candidate,
/// INCLUDING families the safety gate later blocked. The per-TFM intersection needs
/// this to tell "the family did not appear in this TFM" apart from "it appeared and
/// was blocked".
/// </param>
/// <param name="FamilyKeyOf">Each surviving member symbol mapped to its family key.</param>
/// <param name="MemberByFamilyKey">
/// Each surviving family key mapped to one representative surviving member — the
/// inverse of <see cref="FamilyKeyOf"/>. Lets the intersection builder check a
/// family's surviving permutation by O(1) lookup instead of scanning every member.
/// </param>
/// <param name="Permutations">Each surviving member symbol mapped to its permutation.</param>
internal sealed record ReorderPlan(
    IReadOnlyCollection<string> ConsideredFamilyKeys,
    IReadOnlyDictionary<ISymbol, string> FamilyKeyOf,
    IReadOnlyDictionary<string, ISymbol> MemberByFamilyKey,
    IReadOnlyDictionary<ISymbol, int[]> Permutations);
