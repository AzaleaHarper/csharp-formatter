using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// The families of a plan whose sorted signatures do not go together (spec § 12). Every family
/// is sorted by the names of its own root, so two that differ as written can end up as one
/// signature, on one type (CS0111) or on a type and its base, where a call silently moves to
/// the other method; and a method can part from the interface member a derived type implements
/// with it (CS0535). The gate tests a candidate against its root's siblings as they are
/// written; here every member of every family is tested, against its siblings as the plan
/// leaves them.
/// </summary>
internal static class ReorderConflicts
{
    /// <summary>
    /// The keys of the families in <paramref name="plan"/> that must keep their order for what
    /// the rest of the plan does to be right; where two moved families clash, both.
    /// </summary>
    public static HashSet<string> In(
        WholeSetReorderPlan plan,
        IReadOnlyList<ReorderPlanner> planners)
    {
        HashSet<string> conflicting
            = new(StringComparer.Ordinal);

        // Only a member that shares its name with a candidate can clash or part.
        var names
            = planners
                .SelectMany(planner => planner.CollectedCandidates)
                .Select(candidate => candidate.Name)
                .ToHashSet(StringComparer.Ordinal);

        foreach (var type in planners.SelectMany(
            planner => planner.InSourceNamedTypes()))
        {
            AddClashingOverloads(
                conflicting,
                names,
                plan,
                type);

            AddPartedImplementations(
                conflicting,
                names,
                plan,
                type);
        }

        return conflicting;
    }

    private static void AddClashingOverloads(
        HashSet<string> conflicting,
        HashSet<string> names,
        WholeSetReorderPlan plan,
        INamedTypeSymbol type)
    {
        var own
            = SignaturesOf(
                names,
                plan,
                type);

        if (own.Count == 0)
        {
            return;
        }

        var inherited
            = ReorderPlanner.SelfAndInheritedScopes(type)
                .Skip(1)
                .SelectMany(
                    scope => SignaturesOf(
                        names,
                        plan,
                        scope))
                .Where(
                    signature => signature
                        .Member
                        .DeclaredAccessibility
                        != Accessibility.Private)
                .ToList();

        for (var index = 0;
             index < own.Count;
             index++)
        {
            foreach (var other in own
                .Skip(
                    index + 1)
                .Concat(inherited))
            {
                if ((own[index].Reorder is not null
                    || other.Reorder is not null)
                    && own[index].Reorder?.FamilyKey
                        != other.Reorder?.FamilyKey
                    && own[index]
                        .Member
                        .Name
                        == other
                            .Member
                            .Name
                    && Clash(
                        own[index],
                        other))
                {
                    AddKey(
                        conflicting,
                        own[index].Reorder);

                    AddKey(
                        conflicting,
                        other.Reorder);
                }
            }
        }
    }

    private static List<Signature> SignaturesOf(
        HashSet<string> names,
        WholeSetReorderPlan plan,
        INamedTypeSymbol type)
        =>
        [
            ..type
                .GetMembers()
                .Where(
                    member => IsSortable(member)
                        && names.Contains(member.Name))
                .Select(
                    member => SignatureOf(
                        member,
                        member,
                        plan)),
            // The members of an extension block are methods of the class around it, the
            // receiver first, and clash there with those of other blocks and with its own.
            ..type
                .GetTypeMembers()
                .Where(nested => nested.IsExtension)
                .SelectMany(block => block.GetMembers())
                .OfType<IMethodSymbol>()
                .Where(
                    member => IsSortable(member)
                        && names.Contains(member.Name))
                .Select(
                    member => SignatureOf(
                        member.AssociatedExtensionImplementation ?? member,
                        member,
                        plan)),
        ];

    // A member of an extension block is compared as the method it becomes (`declared`), whose
    // receiver, where it has one, comes before the parameters the plan speaks of.
    private static Signature SignatureOf(
        ISymbol declared,
        ISymbol member,
        WholeSetReorderPlan plan)
    {
        var written
            = ParametersOf(declared);

        var reorder
            = plan.ReorderFor(member);

        if (reorder is not { } planned)
        {
            return new Signature(
                ArityOf(declared),
                declared,
                null,
                written,
                written);
        }

        var receivers
            = written.Length
            - planned
                .Permutation
                .Length;

        var sorted
            = written.ToArray();

        for (var index = 0;
             index
                 < planned
                     .Permutation
                     .Length;
             index++)
        {
            sorted[
                receivers + planned.Permutation[index]]
                = written[
                    receivers + index];
        }

        return new Signature(
            ArityOf(declared),
            declared,
            reorder,
            sorted,
            written);
    }

    private static int ArityOf(
        ISymbol member)
        => member is IMethodSymbol method
        ? method.Arity
        : 0;

    // Two signatures that were apart and would be one, or that a call could then fit equally
    // well. What was already so before the reorder is not its doing.
    private static bool Clash(
        Signature first,
        Signature second)
        => SameSignature(
            first.Sorted,
            second.Sorted)
        && first.Arity == second.Arity
        && !SameSignature(
            first.Written,
            second.Written)
        || Ambiguous(
            first.Sorted,
            second.Sorted)
            && !Ambiguous(
                first.Written,
                second.Written);

    // The compiler's own comparison: a value and a reference are apart, two kinds of reference
    // are not (CS0663).
    private static bool SameSignature(
        IReadOnlyList<IParameterSymbol> first,
        IReadOnlyList<IParameterSymbol> second)
        => first.Count == second.Count
        && first
            .Zip(second)
            .All(
                pair => pair
                    .First
                    .RefKind
                    == RefKind.None
                    == (pair
                        .Second
                        .RefKind
                        == RefKind.None)
                    && SameType(
                        pair
                            .First
                            .Type,
                        pair
                            .Second
                            .Type));

    // Type parameters of a method count by position, `dynamic` is `object`, and the names of a
    // tuple's elements do not count.
    private static bool SameType(
        ITypeSymbol first,
        ITypeSymbol second)
        => (first,
            second) switch
        {
            (ITypeParameterSymbol
             {
                 TypeParameterKind: TypeParameterKind.Method,
             } a,
             ITypeParameterSymbol
             {
                 TypeParameterKind: TypeParameterKind.Method,
             } b) => a.Ordinal == b.Ordinal,
            (IArrayTypeSymbol a,
             IArrayTypeSymbol b) => a.Rank == b.Rank
                 && SameType(
                     a.ElementType,
                     b.ElementType),
            (IPointerTypeSymbol a,
             IPointerTypeSymbol b) => SameType(
                 a.PointedAtType,
                 b.PointedAtType),
            (INamedTypeSymbol a,
             INamedTypeSymbol b) => SameNamedType(
                 a.TupleUnderlyingType ?? a,
                 b.TupleUnderlyingType ?? b),
            _ => IsObject(first)
                && IsObject(second)
                || SymbolEqualityComparer.Default
                    .Equals(
                        first,
                        second),
        };

    private static bool SameNamedType(
        INamedTypeSymbol first,
        INamedTypeSymbol second)
        => SymbolEqualityComparer.Default
            .Equals(
                first.OriginalDefinition,
                second.OriginalDefinition)
        && first
            .TypeArguments
            .Zip(second.TypeArguments)
            .All(
                pair => SameType(
                    pair.First,
                    pair.Second))
        && (first.ContainingType is not { } firstOuter
            || second.ContainingType is not { } secondOuter
            || SameNamedType(
                firstOuter,
                secondOuter));

    private static bool IsObject(
        ITypeSymbol type)
        => type.TypeKind == TypeKind.Dynamic
        || type.SpecialType == SpecialType.System_Object;

    private static bool Ambiguous(
        IReadOnlyList<IParameterSymbol> first,
        IReadOnlyList<IParameterSymbol> second)
        => ReorderPlanner.ReorderCausesAmbiguityWith(
            [
                ..first.Select(parameter => parameter.Type),
            ],
            second)
        || ReorderPlanner.PrefixAmbiguous(
            first,
            second);

    // What a type implements an interface member with has to move as the member does: the two
    // are one family unless the type inherits the method from a base that knows nothing of the
    // interface, or that implements the member explicitly beside it.
    private static void AddPartedImplementations(
        HashSet<string> conflicting,
        HashSet<string> names,
        WholeSetReorderPlan plan,
        INamedTypeSymbol type)
    {
        foreach (var interfaceMember in type
            .AllInterfaces
            .SelectMany(interfaceType => interfaceType.GetMembers()))
        {
            if (!IsSortable(interfaceMember)
                || !names.Contains(interfaceMember.Name)
                || type.FindImplementationForInterfaceMember(
                    interfaceMember) is not { } implementation)
            {
                continue;
            }

            var memberReorder
                = plan.ReorderFor(interfaceMember);

            var implementationReorder
                = plan.ReorderFor(implementation);

            if (memberReorder?.FamilyKey == implementationReorder?.FamilyKey
                || memberReorder is { } first
                    && implementationReorder is { } second
                    && first
                        .Permutation
                        .AsSpan()
                        .SequenceEqual(second.Permutation))
            {
                continue;
            }

            AddKey(
                conflicting,
                memberReorder);

            AddKey(
                conflicting,
                implementationReorder);
        }
    }

    // Implicitly declared members are left out: they are the compiler's copies of others. So
    // are explicit implementations: one is always of the family of the interface member it
    // implements, whose own overloads are looked at on the interface.
    private static bool IsSortable(
        ISymbol member)
        => !member.IsImplicitlyDeclared
        && member is IMethodSymbol
        {
            MethodKind: MethodKind.Ordinary or MethodKind.Constructor,
        }
            or IPropertySymbol
            {
                IsIndexer: true,
            }
        && ParametersOf(member).Length
            >= 2;

    private static ImmutableArray<IParameterSymbol> ParametersOf(
        ISymbol member)
        => member switch
        {
            IMethodSymbol method => method.Parameters,
            IPropertySymbol property => property.Parameters,
            _ => [],
        };

    private static void AddKey(
        HashSet<string> conflicting,
        PlannedReorder? reorder)
    {
        if (!(reorder is { } planned))
        {
            return;
        }

        conflicting.Add(planned.FamilyKey);
    }

    /// <summary>A member's parameters as written and as the plan leaves them.</summary>
    private readonly record struct Signature(
        int Arity,
        ISymbol Member,
        PlannedReorder? Reorder,
        IReadOnlyList<IParameterSymbol> Sorted,
        IReadOnlyList<IParameterSymbol> Written);
}
