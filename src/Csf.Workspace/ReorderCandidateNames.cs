using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// The set of simple names by which a reorder candidate can be NAMED at a reference site,
/// collected across the whole workspace after candidate collection. The safety gate
/// (<see cref="ReorderPlanner"/> phase 2) consults it to SKIP binding any reference whose
/// syntactic name cannot match a candidate. Binding each reference (<c>GetSymbolInfo</c>)
/// is the gate's dominant cost, and on a typical set the candidate names are a tiny
/// fraction of all identifiers — so most references are skipped without ever binding.
/// </summary>
/// <remarks>
/// A reference can only BLOCK a candidate if it NAMES that candidate, so a reference whose
/// identifier text is in none of these sets is provably irrelevant to the gate. Three name
/// kinds, matching the three reference shapes the gate inspects that carry a name:
/// <list type="bullet">
/// <item>method / local-function candidates → the method's own name (invocation callee,
/// bare method-group / <c>nameof</c>);</item>
/// <item>constructor candidates → the CONSTRUCTED TYPE's name (<c>new T(...)</c>), because a
/// constructor reference names its type, not <c>.ctor</c>;</item>
/// <item>a candidate named <c>Add</c> → <see cref="HasAddCandidate"/>, because a collection
/// initializer calls <c>Add</c> IMPLICITLY (no <c>Add</c> token appears in syntax), so the
/// gate must inspect every collection initializer whenever an <c>Add</c> candidate exists.</item>
/// <item>an indexer candidate → <see cref="HasIndexerCandidate"/>, because an element access
/// (<c>x[a, b]</c>) references it IMPLICITLY (no name token appears in syntax), so the gate
/// must inspect every element access whenever an indexer candidate exists — this is where the
/// positional-accessor veto (#285) catches a mocked multi-parameter indexer.</item>
/// </list>
/// Target-typed <c>new(...)</c> names no type syntactically, so the gate always inspects it
/// regardless of this set.
/// </remarks>
internal sealed class ReorderCandidateNames
{
    private readonly HashSet<string> _constructedTypeNames
        = new(
            StringComparer.Ordinal);

    private readonly HashSet<string> _methodNames
        = new(
            StringComparer.Ordinal);

    /// <summary>
    /// True when any candidate is an <c>Add</c> method — a collection initializer then calls
    /// it implicitly, so the gate cannot name-filter collection initializers away.
    /// </summary>
    public bool HasAddCandidate { get; private set; }

    /// <summary>
    /// True when any candidate is an indexer — an element access then references it
    /// implicitly, so the gate cannot name-filter element accesses away (the #285 veto).
    /// </summary>
    public bool HasIndexerCandidate { get; private set; }

    /// <summary>Records the gate-relevant name(s) of one reorder candidate symbol.</summary>
    public void Add(
        ISymbol candidate)
    {
        if (candidate is not IMethodSymbol method)
        {
            // Indexer (IPropertySymbol): referenced via element access, which carries no
            // name token — flag its presence so the gate inspects every element access.
            if (candidate is IPropertySymbol
                {
                    IsIndexer: true
                })
            {
                HasIndexerCandidate
                    = true;
            }

            return;
        }

        if (method.MethodKind == MethodKind.Constructor)
        {
            AddConstructedTypeName(
                method);

            return;
        }

        _methodNames
            .Add(
                method
                    .Name);

        if (!(method.Name == "Add"))
        {
            return;
        }

        HasAddCandidate
            = true;
    }

    private void AddConstructedTypeName(
        IMethodSymbol constructor)
    {
        if (!(constructor
            .ContainingType is { } containingType))
        {
            return;
        }

        _constructedTypeNames
            .Add(
                containingType
                    .Name);
    }

    /// <summary>True when a constructor candidate constructs a type with this simple name.</summary>
    public bool MatchesConstructedTypeName(
        string name)
        => _constructedTypeNames
            .Contains(
                name);

    /// <summary>True when a method / local-function candidate has this name.</summary>
    public bool MatchesMethodName(
        string name)
        => _methodNames
            .Contains(
                name);
}
