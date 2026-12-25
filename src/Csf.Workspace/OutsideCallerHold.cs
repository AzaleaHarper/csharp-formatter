using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// What <c>csf_reorder_parameters = internal</c> asks of the parameter reorder (spec § 12). A
/// signature that code outside the repository can call has callers in no project csf loads,
/// so no rewrite reaches them: its family keeps its order. A run handed one of these leaves
/// such a family as written, and records here each one its plan held until then.
/// </summary>
public sealed class OutsideCallerHold
{
    private readonly SortedSet<string> _keptFamilyKeys
        = new(StringComparer.Ordinal);

    /// <summary>
    /// The families the hold took out of the plan, by family key (<see cref="FamilyKey"/>),
    /// in ordinal order. A family tied to one of them leaves the plan too and is not named.
    /// </summary>
    public IReadOnlyCollection<string> KeptFamilyKeys
        => _keptFamilyKeys;

    /// <summary>
    /// Whether code outside the assembly can call <paramref name="member"/>: neither it nor
    /// a type around it is private, internal or private protected. A protected member counts,
    /// since a class outside can derive from its type and call it. A local function and an
    /// explicit interface implementation are private, so neither counts; the interface
    /// member an explicit implementation serves is of the same family and is asked itself.
    /// </summary>
    internal static bool CanBeCalledFromOutside(
        ISymbol member)
    {
        for (ISymbol? symbol = member;
             symbol is not null;
             symbol = symbol.ContainingType)
        {
            if (symbol.DeclaredAccessibility is Accessibility.Private
                or Accessibility.Internal
                or Accessibility.ProtectedAndInternal)
            {
                return false;
            }
        }

        return true;
    }

    internal void Keep(
        string familyKey)
        => _keptFamilyKeys.Add(familyKey);
}
