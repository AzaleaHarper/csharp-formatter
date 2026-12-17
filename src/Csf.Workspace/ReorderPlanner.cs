using Csf.Domain;
using Csf.Layout;
using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Workspace;

/// <summary>
/// Builds one compilation's part of the whole-set reorder plan: the permutation of each
/// method, constructor, local function or indexer that <see cref="ParameterReorder"/>
/// would reorder, less every candidate some reference to it blocks. A resolved call is
/// always rewritable (named arguments bind in any order); a method group, a
/// <c>nameof</c>, a dynamic or unresolved call is not, and blocks.
/// </summary>
internal sealed class ReorderPlanner
{
    // The DynamicallyAccessedMemberTypes bits that reach methods, constructors with parameters
    // and properties (indexers among them). All (-1) sets every bit.
    private const int EveryMemberKind
        = -1;

    private const int ReflectedConstructorKinds
        = 0x104006;

    private const int ReflectedMethodKinds
        = 0x8018;

    private const int ReflectedPropertyKinds
        = 0x40600;

    // How many fresh-model re-binds an empty symbol answer gets before it is trusted. An
    // empty answer on the gate's paths would skip a block, the direction that de-syncs a
    // reordered declaration from a call site. The measured run-to-run flip was sticky
    // shared-compilation state that a fresh model does not clear (the sequential collect
    // phase in WholeSetReorderPlanBuilder.Build is what fixed it); the retries cover a
    // transient and cost nothing on a resolved path.
    private const int TransientBindRetryCount
        = 2;

    // CSF_REORDER_DIAG, comma-separated substrings: every plan decision on a symbol or
    // family key whose name contains one is written to stderr as a `[reorder-diag]` line,
    // so that two runs' lines diffed show where a verdict flipped.
    internal static readonly string[]? DiagFilter
        = Environment
            .GetEnvironmentVariable(
                "CSF_REORDER_DIAG") is
        {
            Length: > 0
        } filter
            ? filter
                .Split(
                    ',',
                    StringSplitOptions.RemoveEmptyEntries
                        | StringSplitOptions.TrimEntries)
            : null;

    // Methods the compiler calls by name from syntax that names no method (see
    // IsCalledByLanguagePattern): range and list-pattern slicing, the query-expression
    // operators, and an async method builder's await hooks.
    private static readonly HashSet<string> LanguagePatternMethodNames
        = new(
            StringComparer.Ordinal)
        {
            "AwaitOnCompleted",
            "AwaitUnsafeOnCompleted",
            "Cast",
            "GroupBy",
            "GroupJoin",
            "Join",
            "OrderBy",
            "OrderByDescending",
            "Select",
            "SelectMany",
            "Slice",
            "ThenBy",
            "ThenByDescending",
            "Where",
        };

    // Interop attributes that make the parameter order a native ABI, which no rewriter can
    // touch. Matched by name: a same-named user attribute only costs a reorder.
    private static readonly HashSet<string> MethodInteropAttributeNames
        = new(
            StringComparer.Ordinal)
        {
            "DllImportAttribute",
            "LibraryImportAttribute",
            "UnmanagedCallersOnlyAttribute",
        };

    // Mocking-library methods that read a mocked call's argument by index (NSubstitute's
    // CallInfo.ArgAt<T>(int), FakeItEasy's GetArgument<T>(int)). The index is the mocked
    // member's slot order, which no call-site rewrite follows, so a candidate call near one
    // would build clean and corrupt at runtime. Element-access reads (`ci[0]`,
    // `call.Arguments[0]`) are IsPositionalElementAccess's. Matched case-insensitively:
    // over-blocking a mock-heavy file costs a reorder, under-blocking corrupts.
    private static readonly HashSet<string> PositionalAccessorNames
        = new(
            StringComparer.OrdinalIgnoreCase)
        {
            "ArgAt",
            "GetArgument",
        };

    // Test-data attributes bind their rows to the parameters by position, and an attribute
    // row is no call site the rewriter can permute.
    private static readonly HashSet<string> PositionalDataAttributeNames
        = new(
            StringComparer.Ordinal)
        {
            // xUnit.
            "ClassData",
            "InlineData",
            "MemberData",
            "Theory",
            // MSTest.
            "DataRow",
            "DynamicData",
            // NUnit.
            "Combinatorial",
            "Sequential",
            "TestCase",
            "TestCaseSource",
            "ValueSource",
            "Values",
        };

    // Every member of a COM-shaped type dispatches positionally through a native vtable.
    private static readonly HashSet<string> TypeInteropAttributeNames
        = new(
            StringComparer.Ordinal)
        {
            "ComImportAttribute",
            "GeneratedComClassAttribute",
            "GeneratedComInterfaceAttribute",
        };

    private readonly ArgumentSlots _argumentSlots
        = new();

    private readonly HashSet<ISymbol> _blocked
        = new(
            SymbolEqualityComparer.Default);

    // The whole workspace's, set by CompletePlan before any gate walk.
    private ReorderCandidateNames _candidateNames
        = new();

    // Every member of a signature family is recorded, so that its own declaration is
    // rewritten, with the family root's permutation, so that a call to any member reorders
    // the same way.
    private readonly Dictionary<ISymbol, int[]> _candidates
        = new(
            SymbolEqualityComparer.Default);

    // As collected, before the gate pruned _candidates: a planner kept between runs is asked
    // what it declared after its gate has run.
    private ISymbol[]? _collectedCandidates;

    private readonly CSharpCompilation _compilation;

    // A signature family reorders whole or not at all: a partly reordered family no longer
    // compiles, and a second pass would oscillate its order.
    private readonly Dictionary<ISymbol, ISymbol> _familyRootOf
        = new(
            SymbolEqualityComparer.Default);

    // Which trees are generated files (spec § 15); null tests by name and header alone.
    private readonly Func<SyntaxTree, bool>? _isGenerated;

    // In a variant compilation, per tree the code that only it compiles; null in a real one.
    // The gate inspects every node of a variant too: a build with other symbols can bind code
    // that every build compiles to another member, as a method group no call rewrites.
    private readonly IReadOnlyDictionary<SyntaxTree, IReadOnlyList<TextSpan>>?
        _onlyHere;

    private readonly List<UnboundReference> _unboundReferences
        = new();

    // Every using alias the compilation's trees declare, read on the first `typeof` that
    // could name one: `typeof(F)` under `using F = Filters;` names Filters.
    private HashSet<string>? _typeAliasNames;

    private HashSet<string>? _typeNamesReachingCandidates;

    // The permutation of each family a call reaches that another compilation owns, by
    // reorder target (PermutationReaching); null where nothing would move.
    private readonly Dictionary<ISymbol, int[]?> _permutationsReached
        = new(
            SymbolEqualityComparer.Default);

    // The families this compilation references unrewritably, its own and other
    // compilations': WholeSetReorderPlanBuilder blocks the candidates another compilation
    // owns through these keys.
    private readonly HashSet<string> _unrewritableReferenceFamilyKeys
        = new(
            StringComparer.Ordinal);

    public ReorderPlanner(
        CSharpCompilation compilation,
        Func<SyntaxTree, bool>? isGenerated = null,
        IReadOnlyDictionary<SyntaxTree, IReadOnlyList<TextSpan>>? onlyHere = null)
    {
        _compilation
            = compilation;

        _isGenerated
            = isGenerated;

        _onlyHere
            = onlyHere;
    }

    private IReadOnlyCollection<ISymbol> CollectedCandidates
        => _collectedCandidates
            ?? (IReadOnlyCollection<ISymbol>)_candidates
                .Keys;

    public bool HasCandidates
        => CollectedCandidates.Count > 0;

    private HashSet<string> TypeAliasNames
        => _typeAliasNames
            ??= _compilation
                .SyntaxTrees
                .SelectMany(
                    tree => tree
                        .GetRoot()
                        .DescendantNodes(
                            node => node is CompilationUnitSyntax
                                or BaseNamespaceDeclarationSyntax)
                        .OfType<UsingDirectiveSyntax>())
                .Select(
                    usingDirective => usingDirective
                        .Alias
                        ?.Name
                        .Identifier
                        .ValueText)
                .OfType<string>()
                .ToHashSet(
                    StringComparer.Ordinal);

    // Each type that declares a candidate, and each type of this compilation that inherits
    // from one (reflection over a type's public members sees what it inherits).
    private HashSet<string> TypeNamesReachingCandidates
    {
        get
        {
            if (_typeNamesReachingCandidates is { } names)
            {
                return names;
            }

            names
                = new(
                    _candidateNames
                        .DeclaringTypeNames,
                    StringComparer.Ordinal);

            Stack<INamespaceOrTypeSymbol> pending
                = new();

            pending
                .Push(
                    _compilation
                        .Assembly
                        .GlobalNamespace);

            while (pending
                .TryPop(
                    out var container))
            {
                foreach (var member in container
                    .GetMembers())
                {
                    if (member is not INamespaceOrTypeSymbol nested)
                    {
                        continue;
                    }

                    pending
                        .Push(
                            nested);

                    if (nested is INamedTypeSymbol type
                        && InheritsFromTypeNamed(
                            names,
                            type))
                    {
                        names
                            .Add(
                                type
                                    .Name);
                    }
                }
            }

            return _typeNamesReachingCandidates = names;
        }
    }

    /// <summary>
    /// The references in code only this variant compiles that bind to nothing even here. A
    /// name there never blocks; each is reported if a family it could reach is reordered.
    /// </summary>
    public IReadOnlyList<UnboundReference> UnboundReferences
        => _unboundReferences;

    /// <summary>
    /// The plan for one compilation on its own. The whole-set builder instead drives
    /// <see cref="CollectCandidates()"/> and <see cref="CompletePlan"/> separately, so
    /// that it can skip every gate when the whole set has no candidate.
    /// </summary>
    public ReorderPlan BuildPlan()
    {
        CollectCandidates();

        ReorderCandidateNames candidateNames
            = new();

        ContributeCandidateNamesTo(
            candidateNames);

        return CompletePlan(
            candidateNames,
            HasCandidates);
    }

    /// <summary>
    /// Collects the reorder candidates this compilation declares. Binds declarations only,
    /// so it is cheap next to the gate, which binds every reference.
    /// </summary>
    public void CollectCandidates()
    {
        foreach (SyntaxTree tree in _compilation
            .SyntaxTrees)
        {
            CollectCandidatesIn(
                tree);
        }

        _collectedCandidates
            = _candidates
                .Keys
                .ToArray();
    }

    private void CollectCandidatesIn(
        SyntaxTree tree)
    {
        var semanticModel
            = _compilation
                .GetSemanticModel(
                    tree);

        foreach (SyntaxNode node in tree
            .GetRoot()
            .DescendantNodes())
        {
            ConsiderDeclaration(
                semanticModel,
                node);
        }
    }

    private void ConsiderDeclaration(
        SemanticModel model,
        SyntaxNode node)
    {
        if (node is BaseMethodDeclarationSyntax
            or LocalFunctionStatementSyntax)
        {
            // Tested on syntax before the GetDeclaredSymbol bind, the collection phase's
            // dominant cost: most methods have under two parameters.
            if (DeclaredParameterCount(node) < 2)
            {
                return;
            }

            ConsiderMethodLike(
                node,
                model);

            return;
        }

        if (!(node is IndexerDeclarationSyntax indexerDeclaration))
        {
            return;
        }

        ConsiderIndexer(
            indexerDeclaration,
            model);
    }

    // Equal to the symbol's Parameters.Length for every shape ConsiderMethodLike accepts.
    private static int DeclaredParameterCount(
        SyntaxNode declaration)
        => declaration switch
        {
            BaseMethodDeclarationSyntax baseMethodDeclaration => baseMethodDeclaration
                .ParameterList
                .Parameters
                .Count,
            LocalFunctionStatementSyntax localFunction => localFunction
                .ParameterList
                .Parameters
                .Count,
            _ => 0,
        };

    private void ConsiderMethodLike(
        SyntaxNode declaration,
        SemanticModel model)
    {
        if (model
                .GetDeclaredSymbol(
                    declaration) is not IMethodSymbol methodSymbol)
        {
            return;
        }

        if (methodSymbol.Parameters.Length < 2)
        {
            return;
        }

        if (IsPositionalContract(
            methodSymbol))
        {
            return;
        }

        if (HasPositionalDataAttribute(
            declaration))
        {
            return;
        }

        if (OtherPartialHalfHasPositionalDataAttribute(
            methodSymbol))
        {
            return;
        }

        if (CouldImplementOrOverrideAnExternalMember(
            methodSymbol))
        {
            DiagReject(
                "could implement/override an external member",
                methodSymbol);

            return;
        }

        if (IsOverrideWithUnresolvedBase(
            methodSymbol))
        {
            DiagReject(
                "override with unresolved base",
                methodSymbol);

            return;
        }

        var linkedFamilyRoots
            = ParameterReorder
                .LinkedFamilyRootsOf(
                    methodSymbol);

        if (linkedFamilyRoots.Count > 1)
        {
            // The method fuses several signature families (one implementation satisfies
            // same-signature members of two interfaces, or an override also implements an
            // interface member its base does not). Fused families could only reorder as one,
            // which the per-root plan cannot express.
            if (DiagMatches(
                methodSymbol))
            {
                Diag(
                    $"collect REJECT {methodSymbol
                        .Name}: fuses {linkedFamilyRoots
                        .Count} families (all blocked)");
            }

            BlockFamilies(
                linkedFamilyRoots);

            return;
        }

        if (HandsArgumentsToAnInterpolatedStringHandler(
            methodSymbol)
            || linkedFamilyRoots
                .Any(
                    HandsArgumentsToAnInterpolatedStringHandler))
        {
            // C# requires each argument a handler reads to be written before the handler's
            // own (CS8950), so moving the handler's parameter ahead of one breaks every
            // positional call. A call binds the parameters of the member it names, so a mark
            // on any member of the family keeps the whole family.
            DiagReject(
                "hands arguments to an interpolated string handler",
                methodSymbol);

            BlockFamilies(
                linkedFamilyRoots);

            return;
        }

        var iMethodSymbol
            = linkedFamilyRoots[0];

        if (!ParameterReorder
            .IsInSource(
                iMethodSymbol))
        {
            if (DiagMatches(
                methodSymbol))
            {
                Diag(
                    $"collect REJECT {methodSymbol
                        .Name}: family root {iMethodSymbol
                        .Name} not in source");
            }

            return;
        }

        var permutation
            = ParameterReorder
                .PermutationOf(
                    iMethodSymbol);

        if (ParameterReorder
            .IsIdentity(
                permutation))
        {
            return;
        }

        if (ReorderCreatesOverloadCollision(
            iMethodSymbol,
            permutation))
        {
            DiagReject(
                "reorder creates overload collision",
                methodSymbol);

            return;
        }

        if (DiagMatches(
            methodSymbol))
        {
            Diag(
                $"collect ADD {methodSymbol
                    .Name} root={iMethodSymbol
                    .Name} perm=[{string
                    .Join(
                        ',',
                        permutation)}]");
        }

        _candidates[methodSymbol.OriginalDefinition]
            = permutation;

        _familyRootOf[methodSymbol.OriginalDefinition]
            = iMethodSymbol
                .OriginalDefinition;
    }

    private static bool IsPositionalContract(
        IMethodSymbol method)
        => method
            .MethodKind is MethodKind.UserDefinedOperator
                or MethodKind.Conversion
                or MethodKind.BuiltinOperator
                or MethodKind.DelegateInvoke
            || method.Name == "Deconstruct"
            || method.Name == "Main"
                && method
                    .IsStatic
            || IsNativeInteropContract(
                method)
            || IsCalledByLanguagePattern(
                method);

    // A reorder across the native boundary compiles and verifies clean, and the native side
    // still reads the old slot order. IsExtern also catches [MethodImpl(InternalCall)].
    private static bool IsNativeInteropContract(
        IMethodSymbol method)
        => method
            .IsExtern
            || HasInteropAttribute(
                MethodInteropAttributeNames,
                method)
            || OtherPartialHalfHasMethodInteropAttribute(
                method)
            || method
                .ContainingType is { } containingType
                && IsComShapedType(
                    containingType);

    // A partial method's halves share their attributes; [LibraryImport] in particular sits
    // on the definition half.
    private static bool OtherPartialHalfHasMethodInteropAttribute(
        IMethodSymbol method)
    {
        var otherHalf
            = method
                .PartialImplementationPart
                ?? method
                    .PartialDefinitionPart;

        return otherHalf is not null
            && HasInteropAttribute(
                MethodInteropAttributeNames,
                otherHalf);
    }

    // The compiler calls these from syntax that names no method, passing the arguments
    // in the order the language fixes, so no call site exists for the rewriter to fix:
    // `items[1..3]` and the `..` of a list pattern call Slice(start, length); a query's
    // `join … on … equals …` calls Join(inner, outerKeySelector, innerKeySelector,
    // resultSelector), and its other clauses call the other query operators; an
    // interpolated string passed as an [InterpolatedStringHandler] type calls that
    // type's constructor with (literalLength, formattedCount, …) and its Append
    // methods; an `await` in an async method with a custom builder calls the builder's
    // AwaitOnCompleted(ref awaiter, ref stateMachine). An explicit interface
    // implementation goes by the member it implements.
    private static bool IsCalledByLanguagePattern(
        IMethodSymbol method)
        => LanguagePatternMethodNames
            .Contains(
                method
                    .ExplicitInterfaceImplementations
                    .FirstOrDefault()
                    ?.Name
                    ?? method
                        .Name)
            || method
                .ContainingType is { } containingType
                && containingType
                    .GetAttributes()
                    .Any(
                        attribute => attribute
                            .AttributeClass
                            ?.Name
                            == "InterpolatedStringHandlerAttribute");

    // A partial method's halves share their attributes.
    private static bool OtherPartialHalfHasPositionalDataAttribute(
        IMethodSymbol method)
    {
        var otherHalf
            = method
                .PartialImplementationPart
                ?? method
                    .PartialDefinitionPart;

        if (otherHalf is null)
        {
            return false;
        }

        return otherHalf
            .DeclaringSyntaxReferences
            .Select(
                syntaxReference => syntaxReference
                    .GetSyntax())
            .Any(
                HasPositionalDataAttribute);
    }

    private static bool HasPositionalDataAttribute(
        SyntaxNode declaration)
        => AttributeListsOf(
            declaration)
            .SelectMany(
                attributeList => attributeList
                    .Attributes)
            .Any(
                attribute => PositionalDataAttributeNames
                    .Contains(
                        SimpleAttributeName(
                            attribute)));

    private static SyntaxList<AttributeListSyntax> AttributeListsOf(
        SyntaxNode declaration)
        => declaration switch
        {
            BaseMethodDeclarationSyntax baseMethodDeclaration => baseMethodDeclaration
                .AttributeLists,
            LocalFunctionStatementSyntax localFunctionStatement => localFunctionStatement
                .AttributeLists,
            _ => default,
        };

    // `Xunit.TheoryAttribute` -> `Theory`.
    private static string SimpleAttributeName(
        AttributeSyntax attribute)
    {
        var name
            = attribute
                .Name switch
            {
                QualifiedNameSyntax qualifiedName => qualifiedName
                    .Right
                    .Identifier
                    .ValueText,
                SimpleNameSyntax simpleName => simpleName
                    .Identifier
                    .ValueText,
                _ => attribute
                    .Name
                    .ToString(),
            };

        const string AttributeSuffix
            = "Attribute";

        if (name.Length > AttributeSuffix.Length
            && name
                .EndsWith(
                    AttributeSuffix,
                    StringComparison.Ordinal))
        {
            return name[..^AttributeSuffix.Length];
        }

        return name;
    }

    // An unresolved base type or interface may declare the member this one overrides or
    // implements, and a family csf cannot see cannot reorder whole.
    private static bool CouldImplementOrOverrideAnExternalMember(
        IMethodSymbol method)
        => method
            .MethodKind is MethodKind.Ordinary
                or MethodKind.ExplicitInterfaceImplementation
            && !ParameterReorder
                .InheritanceIsResolved(
                    method
                        .ContainingType);

    // A reason that interpolates detail stays behind its own DiagMatches test, so that the
    // string is only built when it will be written.
    private void DiagReject(
        string reason,
        ISymbol symbol)
    {
        if (DiagMatches(
            symbol))
        {
            Diag(
                $"collect REJECT {symbol
                    .Name}: {reason}");
        }
    }

    // An `override` whose OverriddenMethod is null: a netstandard facade colliding with the
    // ref pack leaves the base unbound, and the family it roots cannot reorder whole.
    private static bool IsOverrideWithUnresolvedBase(
        IMethodSymbol method)
        => method
            .IsOverride
            && method
                .OverriddenMethod is null;

    // On the same type the collision is CS0111 (`M(A, B)` and `M(B, A)` both reorder to
    // `M(A, B)`); on an inherited one it compiles, with at most a CS0108 hiding warning, and
    // every call that bound the base method rebinds to the reordered one.
    private static bool ReorderCreatesOverloadCollision(
        IMethodSymbol method,
        int[] permutation)
    {
        var iNamedTypeSymbol
            = method
                .ContainingType;

        if (iNamedTypeSymbol is null)
        {
            return false;
        }

        var reorderedTypes
            = PermutedParameterTypes(
                method,
                permutation);

        foreach (var scope in SelfAndInheritedScopes(
            iNamedTypeSymbol))
        {
            foreach (ISymbol member in scope
                .GetMembers(
                    method
                        .Name))
            {
                if (member is not IMethodSymbol sibling
                    || SymbolEqualityComparer
                        .Default
                        .Equals(
                            sibling
                                .OriginalDefinition,
                            method
                                .OriginalDefinition))
                {
                    continue;
                }

                if (HasSameParameterTypes(
                    reorderedTypes,
                    sibling))
                {
                    return true;
                }

                if (ReorderCausesAmbiguityWith(
                    reorderedTypes,
                    sibling))
                {
                    return true;
                }

                if (ReorderCreatesOptionalPrefixAmbiguityWith(
                    method,
                    permutation,
                    sibling))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static ITypeSymbol[] PermutedParameterTypes(
        IMethodSymbol method,
        int[] permutation)
    {
        var iTypeSymbols
            = new ITypeSymbol[method.Parameters.Length];

        for (
            int index = 0;
            index < method.Parameters.Length;
            index++)
        {
            var newIndex
                = index < permutation.Length
                    ? permutation[index]
                    : index;

            iTypeSymbols[newIndex]
                = method
                    .Parameters[index]
                    .Type;
        }

        return iTypeSymbols;
    }

    // Only the family root's type reaches this walk, so a same-family override is never a
    // false collision: the root's ancestors are outside the family.
    private static IEnumerable<INamedTypeSymbol> SelfAndInheritedScopes(
        INamedTypeSymbol type)
    {
        for (
            INamedTypeSymbol? current = type;
            current is not null;
            current = current.BaseType)
        {
            yield return current;
        }

        if (type.TypeKind != TypeKind.Interface)
        {
            yield break;
        }

        foreach (var inheritedInterface in type
            .AllInterfaces)
        {
            yield return inheritedInterface;
        }
    }

    private static bool HasSameParameterTypes(
        ITypeSymbol[] reorderedTypes,
        IMethodSymbol sibling)
    {
        if (sibling.Parameters.Length != reorderedTypes.Length)
        {
            return false;
        }

        for (
            int index = 0;
            index < reorderedTypes.Length;
            index++)
        {
            if (!TypesIdenticalUnderTypeParameterPositions(
                reorderedTypes[index],
                sibling
                    .Parameters[index]
                    .Type))
            {
                return false;
            }
        }

        return true;
    }

    // The ambiguity the identity check misses: reordered to `(Policy, object)` next to a
    // sibling `(object, params IRequirement[])`, a call passing `(policy, requirement)`
    // fits both, and neither is better at every position (CS0121). Blocks when the
    // reordered parameters are pairwise applicable against the sibling's, a params
    // expansion included.
    private static bool ReorderCausesAmbiguityWith(
        ITypeSymbol[] reorderedTypes,
        IMethodSymbol sibling)
    {
        if (sibling.Parameters.Length == 0
            || reorderedTypes.Length == 0)
        {
            return false;
        }

        var siblingIsParams
            = sibling
                .Parameters[^1]
                .IsParams;

        if (sibling.Parameters.Length != reorderedTypes.Length
            && !siblingIsParams)
        {
            return false;
        }

        // Both applicable is not yet ambiguous: `(string)` beats `(object)` by better
        // conversion. It takes each side more specific at some position.
        var anyMnewStrictlyBetter
            = false;

        var anySiblingStrictlyBetter
            = false;

        for (
            int index = 0;
            index < reorderedTypes.Length;
            index++)
        {
            var iTypeSymbol
                = SiblingParamTypeAt(
                    index,
                    sibling,
                    siblingIsParams);

            if (iTypeSymbol is null
                || !IsImplicitlyConvertibleOrBaseType(
                    reorderedTypes[index],
                    iTypeSymbol))
            {
                return false;
            }

            if (IsStrictlyMoreSpecific(
                iTypeSymbol,
                reorderedTypes[index]))
            {
                anyMnewStrictlyBetter
                    = true;
            }
            else if (IsStrictlyMoreSpecific(
                reorderedTypes[index],
                iTypeSymbol))
            {
                anySiblingStrictlyBetter
                    = true;
            }
        }

        return anyMnewStrictlyBetter
            && anySiblingStrictlyBetter;
    }

    private static ITypeSymbol? SiblingParamTypeAt(
        int index,
        IMethodSymbol sibling,
        bool siblingIsParams)
    {
        if (index
            < sibling.Parameters.Length - 1
            || !siblingIsParams
                && index < sibling.Parameters.Length)
        {
            return sibling
                .Parameters[index]
                .Type;
        }

        if (!siblingIsParams)
        {
            return null;
        }

        // At or past the sibling's params position either the array or an element fits.
        if (sibling
                .Parameters[^1]
                .Type is not IArrayTypeSymbol arrayType)
        {
            return null;
        }

        return arrayType
            .ElementType;
    }

    // Whether one argument type could fit both `a` and `b`: identical, either `object`, or
    // one a base or interface of the other. Symmetric, unlike assignability: the question
    // is whether a call could bind either overload, not which way the conversion runs.
    private static bool IsImplicitlyConvertibleOrBaseType(
        ITypeSymbol a,
        ITypeSymbol b)
    {
        if (TypesIdenticalUnderTypeParameterPositions(
            a,
            b))
        {
            return true;
        }

        if (a.SpecialType == SpecialType.System_Object
            || b.SpecialType == SpecialType.System_Object)
        {
            return true;
        }

        return IsBaseOrInterfaceOf(
            a,
            b)
            || IsBaseOrInterfaceOf(
                b,
                a);
    }

    // Better conversion's sense: a proper subtype, or anything against `object`.
    private static bool IsStrictlyMoreSpecific(
        ITypeSymbol baseline,
        ITypeSymbol candidate)
    {
        if (TypesIdenticalUnderTypeParameterPositions(
            candidate,
            baseline))
        {
            return false;
        }

        if (baseline.SpecialType == SpecialType.System_Object
            && candidate.SpecialType != SpecialType.System_Object)
        {
            return true;
        }

        return IsBaseOrInterfaceOf(
            candidate,
            baseline);
    }

    private static bool IsBaseOrInterfaceOf(
        ITypeSymbol child,
        ITypeSymbol parent)
    {
        for (
            INamedTypeSymbol? baseType
                = child
                    .BaseType;
            baseType is not null;
            baseType = baseType.BaseType)
        {
            if (SymbolEqualityComparer
                .Default
                .Equals(
                    baseType,
                    parent))
            {
                return true;
            }
        }

        foreach (var iInterface in child
            .AllInterfaces)
        {
            if (SymbolEqualityComparer
                .Default
                .Equals(
                    iInterface,
                    parent))
            {
                return true;
            }
        }

        return false;
    }

    // The ambiguity with optionals: reordered, the method's leading parameter types can
    // equal a sibling overload's, and a call passing that many arguments binds both
    // (CS0121). Decided on the declarations, so a caller in another project, which a
    // per-compilation verify cannot see, is covered too.
    private static bool ReorderCreatesOptionalPrefixAmbiguityWith(
        IMethodSymbol method,
        int[] permutation,
        IMethodSymbol sibling)
    {
        var reorderedParameters
            = PermutedParameters(
                method,
                permutation);

        if (!PrefixAmbiguous(
            reorderedParameters,
            sibling
                .Parameters))
        {
            return false;
        }

        // An input already ambiguous never compiled; the reorder changes nothing about it.
        return !PrefixAmbiguous(
            method
                .Parameters,
            sibling
                .Parameters);
    }

    private static IParameterSymbol[] PermutedParameters(
        IMethodSymbol method,
        int[] permutation)
    {
        var reordered
            = new IParameterSymbol[method.Parameters.Length];

        for (
            int index = 0;
            index < method.Parameters.Length;
            index++)
        {
            var newIndex
                = index < permutation.Length
                    ? permutation[index]
                    : index;

            reordered[newIndex]
                = method
                    .Parameters[index];
        }

        return reordered;
    }

    // Some k arguments bind both lists with no winner: k at least each list's required count,
    // k under each list's total (a list needing no default would win the tie-break), and the
    // first k types pairwise identical.
    private static bool PrefixAmbiguous(
        IReadOnlyList<IParameterSymbol> first,
        IReadOnlyList<IParameterSymbol> second)
    {
        // A params tail is ReorderCausesAmbiguityWith's.
        if (HasParamsTail(
            first)
            || HasParamsTail(
                second))
        {
            return false;
        }

        var lowestAmbiguousArgCount
            = Math
                .Max(
                    RequiredCount(
                        first),
                    RequiredCount(
                        second));

        var highestAmbiguousArgCount
            = Math.Min(first.Count, second.Count) - 1;

        for (
            int argCount = lowestAmbiguousArgCount;
            argCount <= highestAmbiguousArgCount;
            argCount++)
        {
            if (FirstTypesIdentical(
                argCount,
                first,
                second))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasParamsTail(
        IReadOnlyList<IParameterSymbol> parameters)
        => parameters.Count > 0
            && parameters[^1]
                .IsParams;

    private static int RequiredCount(
        IReadOnlyList<IParameterSymbol> parameters)
    {
        var required
            = 0;

        foreach (var parameter in parameters)
        {
            if (parameter
                .IsOptional
                || parameter
                    .HasExplicitDefaultValue)
            {
                break;
            }

            required++;
        }

        return required;
    }

    private static bool FirstTypesIdentical(
        int count,
        IReadOnlyList<IParameterSymbol> first,
        IReadOnlyList<IParameterSymbol> second)
    {
        for (
            int index = 0;
            index < count;
            index++)
        {
            if (!TypesIdenticalUnderTypeParameterPositions(
                first[index]
                    .Type,
                second[index]
                    .Type))
            {
                return false;
            }
        }

        return true;
    }

    // Two generic methods declare distinct type-parameter symbols, so by symbol identity
    // `M<T>(T)` and a sibling `M<T>(T)` differ. The compiler compares them by position, as
    // here, through constructed generics and arrays. Across arities a positional match
    // over-approximates, which only over-blocks.
    private static bool TypesIdenticalUnderTypeParameterPositions(
        ITypeSymbol first,
        ITypeSymbol second)
    {
        if (first is ITypeParameterSymbol
            {
                TypeParameterKind: TypeParameterKind.Method
            } firstTypeParameter
                && second is ITypeParameterSymbol
                {
                    TypeParameterKind: TypeParameterKind.Method
                } secondTypeParameter)
        {
            return firstTypeParameter.Ordinal == secondTypeParameter.Ordinal;
        }

        if (first is INamedTypeSymbol
            {
                IsGenericType: true
            } firstNamed
                && second is INamedTypeSymbol
                {
                    IsGenericType: true
                } secondNamed)
        {
            return SymbolEqualityComparer
                .Default
                .Equals(
                    firstNamed
                        .OriginalDefinition,
                    secondNamed
                        .OriginalDefinition)
                && firstNamed
                    .TypeArguments
                    .Length
                    == secondNamed
                        .TypeArguments
                        .Length
                && firstNamed
                    .TypeArguments
                    .Zip(
                        secondNamed
                            .TypeArguments)
                    .All(
                        pair => TypesIdenticalUnderTypeParameterPositions(
                            pair
                                .First,
                            pair
                                .Second));
        }

        if (first is IArrayTypeSymbol firstArray
            && second is IArrayTypeSymbol secondArray)
        {
            return firstArray.Rank == secondArray.Rank
                && TypesIdenticalUnderTypeParameterPositions(
                    firstArray
                        .ElementType,
                    secondArray
                        .ElementType);
        }

        return SymbolEqualityComparer
            .Default
            .Equals(
                first,
                second);
    }

    private void ConsiderIndexer(
        IndexerDeclarationSyntax indexer,
        SemanticModel model)
    {
        // Tested on syntax before the bind, as in ConsiderDeclaration.
        if (indexer.ParameterList.Parameters.Count < 2)
        {
            return;
        }

        if (model
                .GetDeclaredSymbol(
                    indexer) is not IPropertySymbol indexerSymbol)
        {
            return;
        }

        if (indexerSymbol.Parameters.Length < 2)
        {
            return;
        }

        if (!ParameterReorder
            .InheritanceIsResolved(
                indexerSymbol
                    .ContainingType))
        {
            return;
        }

        if (indexerSymbol
            .ContainingType is { } indexerOwner
            && IsComShapedType(
                indexerOwner))
        {
            return;
        }

        // The family root is found through an accessor, as for a method. A partial indexer's
        // halves are distinct symbols, so the definition part's accessor stands for both.
        var canonicalIndexer
            = indexerSymbol
                .PartialDefinitionPart
                ?? indexerSymbol;

        var accessor
            = canonicalIndexer
                .GetMethod
                ?? canonicalIndexer
                    .SetMethod;

        if (accessor is null)
        {
            return;
        }

        var linkedAccessorRoots
            = ParameterReorder
                .LinkedFamilyRootsOf(
                    accessor);

        if (linkedAccessorRoots.Count > 1)
        {
            // Fused families, as for a method.
            BlockFamilies(
                linkedAccessorRoots
                    .Select(
                        OwningIndexerOrSelf)
                    .ToList());

            return;
        }

        var owningRoots
            = linkedAccessorRoots
                .Select(
                    OwningIndexerOrSelf)
                .ToList();

        if (HandsArgumentsToAnInterpolatedStringHandler(
            indexerSymbol)
            || owningRoots
                .Any(
                    HandsArgumentsToAnInterpolatedStringHandler))
        {
            // As for a method: the arguments the handler reads come before it (CS8950).
            BlockFamilies(
                owningRoots);

            return;
        }

        var accessorRoot
            = linkedAccessorRoots[0];

        if (!ParameterReorder
            .IsInSource(
                accessorRoot))
        {
            return;
        }

        var permutation
            = ParameterReorder
                .PermutationOf(
                    accessorRoot);

        if (ParameterReorder
            .IsIdentity(
                permutation))
        {
            return;
        }

        _candidates[indexerSymbol.OriginalDefinition]
            = permutation;

        _familyRootOf[indexerSymbol.OriginalDefinition]
            = ParameterReorder
                .IndexerFamilyRootOf(
                    indexerSymbol)
                .OriginalDefinition;
    }

    private static bool IsComShapedType(
        INamedTypeSymbol type)
        => HasInteropAttribute(
            TypeInteropAttributeNames,
            type);

    private static bool HasInteropAttribute(
        HashSet<string> names,
        ISymbol symbol)
        => symbol
            .GetAttributes()
            .Any(
                attributeData => attributeData
                    .AttributeClass
                    ?.Name is { } name
                    && names
                        .Contains(
                            name));

    // Through the unrewritable-reference keys as well as `_blocked`: a linked root may be
    // another compilation's, and the fusion is visible only from the implementing class's.
    private void BlockFamilies(
        IReadOnlyList<ISymbol> linkedFamilyRoots)
    {
        foreach (var familyRoot in linkedFamilyRoots)
        {
            _blocked
                .Add(
                    familyRoot
                        .OriginalDefinition);

            _unrewritableReferenceFamilyKeys
                .Add(
                    FamilyKey
                        .Of(
                            familyRoot));
        }
    }

    // A method or indexer one of whose parameters an interpolated string handler reads
    // arguments for: `Write(int zone, [InterpolatedStringHandlerArgument("zone")] ZoneHandler
    // message)` passes `zone` to the handler's constructor when the call converts an
    // interpolated string to `message`.
    private static bool HandsArgumentsToAnInterpolatedStringHandler(
        ISymbol member)
    {
        IEnumerable<IParameterSymbol> parameters
            = member switch
            {
                IMethodSymbol method => method
                    .Parameters,
                IPropertySymbol indexer => indexer
                    .Parameters,
                _ => [],
            };

        return parameters
            .Any(
                parameter => parameter
                    .GetAttributes()
                    .Any(
                        attribute => attribute
                            .AttributeClass
                            ?.Name
                            == "InterpolatedStringHandlerArgumentAttribute"));
    }

    /// <summary>
    /// Completes the plan after <see cref="CollectCandidates()"/>. <paramref name="runGate"/>
    /// says whether any compilation of the set has a candidate: the gate only ever blocks,
    /// so with none the plan is empty without the walk that binds every reference. With
    /// one, every compilation walks, a candidate-less one too, since its references can
    /// block a candidate another owns.
    /// </summary>
    public ReorderPlan CompletePlan(
        ReorderCandidateNames candidateNames,
        bool runGate)
    {
        _candidateNames
            = candidateNames;

        var consideredFamilyKeys
            = ConsideredFamilyKeys();

        if (_candidates.Count == 0)
        {
            // No candidate here, yet a reference here can block one owned elsewhere, and so
            // can a member declared here that was excluded per member (a [Theory] override
            // of a root another project owns), which the owning compilation cannot see.
            if (runGate)
            {
                BlockHalfIncludedFamilies();

                foreach (SyntaxTree tree in _compilation
                    .SyntaxTrees)
                {
                    if (TreeSkippedByTextPrefilter(
                        tree))
                    {
                        continue;
                    }

                    ApplySafetyGate(
                        tree);
                }
            }

            return new ReorderPlan(
                consideredFamilyKeys,
                FamilyKeyOf: new Dictionary<ISymbol, string>(
                    SymbolEqualityComparer.Default),
                MemberByFamilyKey: new Dictionary<string, ISymbol>(
                    StringComparer.Ordinal),
                Permutations: _candidates,
                UnrewritableReferenceFamilyKeys: _unrewritableReferenceFamilyKeys);
        }

        BlockFamiliesRootedInOwnCode();

        BlockHalfIncludedFamilies();

        foreach (SyntaxTree tree in _compilation
            .SyntaxTrees)
        {
            if (TreeSkippedByTextPrefilter(
                tree))
            {
                continue;
            }

            ApplySafetyGate(
                tree);
        }

        // A reference that binds to nothing blocks by name: it records the keys of every
        // candidate it could reach, and WholeSetReorderPlanBuilder drops a recorded family
        // only where another compilation owns it. A family this compilation owns drops here,
        // or its declaration is reordered next to a call in its own project that passes the
        // old order once it binds.
        foreach (ISymbol member in _candidates
            .Keys)
        {
            if (_unrewritableReferenceFamilyKeys
                .Contains(
                    FamilyKey
                        .Of(
                            member)))
            {
                _blocked
                    .Add(
                        _familyRootOf[member]);
            }
        }

        var blockedMembers
            = _candidates
                .Keys
                .Where(
                    member => _blocked
                        .Contains(
                            _familyRootOf[member]))
                .ToList();

        foreach (ISymbol member in blockedMembers)
        {
            _candidates
                .Remove(
                    member);
        }

        var (
            familyKeyOf,
            memberByFamilyKey)
            = SurvivorFamilyMaps();

        return new ReorderPlan(
            consideredFamilyKeys,
            FamilyKeyOf: familyKeyOf,
            MemberByFamilyKey: memberByFamilyKey,
            Permutations: _candidates,
            UnrewritableReferenceFamilyKeys: _unrewritableReferenceFamilyKeys);
    }

    // Blocked families included: `_familyRootOf` is never pruned.
    private HashSet<string> ConsideredFamilyKeys()
    {
        HashSet<string> keys
            = new(
                StringComparer.Ordinal);

        foreach (ISymbol familyRoot in _familyRootOf
            .Values)
        {
            keys
                .Add(
                    FamilyKey
                        .Of(
                            familyRoot));
        }

        return keys;
    }

    // A method that is no candidate but shares a candidate's family root was excluded per
    // member (a [Theory] implementation of an interface member, say); reordered without it,
    // the interface declaration would no longer be implemented. The whole family blocks.
    private void BlockHalfIncludedFamilies()
    {
        // No early-out on an empty `_familyRootOf`: the member may belong to a family another
        // compilation owns, and BlockCandidateFamiliesLinkedTo records the key that blocks it
        // there whether or not this compilation has a candidate of its own.
        HashSet<ISymbol> candidateFamilyRoots
            = new(
                _familyRootOf
                    .Values,
                SymbolEqualityComparer.Default);

        foreach (var namedTypeSymbol in InSourceNamedTypes())
        {
            foreach (var iMethodSymbol in namedTypeSymbol
                .GetMembers()
                .OfType<IMethodSymbol>())
            {
                if (_candidates
                    .ContainsKey(
                        iMethodSymbol
                            .OriginalDefinition))
                {
                    continue;
                }

                BlockCandidateFamiliesLinkedTo(
                    candidateFamilyRoots,
                    iMethodSymbol);
            }
        }
    }

    // From the source assembly's namespace, not the compilation's merged one: a referenced
    // project's types are in source too, and a root that is a candidate there would pass
    // here for a half-included non-candidate. Each declaration is scanned by its own
    // compilation.
    private IEnumerable<INamedTypeSymbol> InSourceNamedTypes()
        => InSourceNamedTypesUnder(
            _compilation
                .Assembly
                .GlobalNamespace);

    private static IEnumerable<INamedTypeSymbol> InSourceNamedTypesUnder(
        INamespaceOrTypeSymbol container)
    {
        foreach (var namedTypeSymbol in container
            .GetTypeMembers())
        {
            if (ParameterReorder
                .IsInSource(
                    namedTypeSymbol))
            {
                yield return namedTypeSymbol;
            }

            foreach (var nestedType in InSourceNamedTypesUnder(
                namedTypeSymbol))
            {
                yield return nestedType;
            }
        }

        if (container is INamespaceSymbol namespaceSymbol)
        {
            foreach (var nestedNamespace in namespaceSymbol
                .GetNamespaceMembers())
            {
                foreach (var nestedType in InSourceNamedTypesUnder(
                    nestedNamespace))
                {
                    yield return nestedType;
                }
            }
        }
    }

    // A fused method half-includes every family it links. The key is recorded whether or
    // not the root is local: the owning compilation cannot see this member.
    private void BlockCandidateFamiliesLinkedTo(
        HashSet<ISymbol> candidateFamilyRoots,
        IMethodSymbol method)
    {
        if (method.Parameters.Length < 2)
        {
            // A family shares one arity, so this member can belong to no candidate family.
            return;
        }

        if (IsAccessorOfACandidateIndexer(
            method))
        {
            // The indexer is the candidate, never its accessors, which would otherwise
            // half-include their own family.
            return;
        }

        if (!ParameterReorder
            .IsInSource(
                method))
        {
            return;
        }

        foreach (var familyRoot in ParameterReorder
            .LinkedFamilyRootsOf(
                method))
        {
            var rootDefinition
                = OwningIndexerOrSelf(
                    familyRoot);

            if (DiagMatches(
                rootDefinition)
                || DiagMatches(
                    method))
            {
                Diag(
                    $"half-included: non-candidate {method
                        .Name} links root {rootDefinition
                        .Name}; locally-blocked={candidateFamilyRoots
                        .Contains(
                            rootDefinition)}");
            }

            if (candidateFamilyRoots
                .Contains(
                    rootDefinition))
            {
                _blocked
                    .Add(
                        rootDefinition);
            }

            _unrewritableReferenceFamilyKeys
                .Add(
                    FamilyKey
                        .Of(
                            rootDefinition));
        }
    }

    private bool IsAccessorOfACandidateIndexer(
        IMethodSymbol method)
        => method
            .AssociatedSymbol is IPropertySymbol
        {
            IsIndexer: true
        } owningIndexer
            && _candidates
                .ContainsKey(
                    owningIndexer
                        .OriginalDefinition);

    // A tree whose text holds no candidate's name references no candidate, so its walk and
    // its semantic model are skipped. Sound only on the conditions of
    // ReorderCandidateNames.TreeTextPrefilterNames: every candidate a named method, whose
    // every reference shape spells the name. A nameless shape (a collection-initializer Add,
    // an element access, a target-typed new) disables the prefilter through a null list.
    private bool TreeSkippedByTextPrefilter(
        SyntaxTree tree)
    {
        if (_candidateNames
                .TreeTextPrefilterNames is not { } prefilterNames)
        {
            return false;
        }

        if (!tree
            .TryGetText(
                out var sourceText))
        {
            return false;
        }

        var text
            = sourceText
                .ToString();

        foreach (var name in prefilterNames)
        {
            if (text
                .Contains(
                    name,
                    StringComparison.Ordinal))
            {
                return false;
            }
        }

        // A `typeof` or a type argument names the type that declares a candidate, not the
        // candidate (InspectTypeOf, InspectReflectedTypeArguments).
        foreach (var name in TypeNamesReachingCandidates
            .Concat(
                TypeAliasNames))
        {
            if (text
                .Contains(
                    name,
                    StringComparison.Ordinal))
            {
                return false;
            }
        }

        return !text
            .Contains(
                "typeof",
                StringComparison.Ordinal);
    }

    private void ApplySafetyGate(
        SyntaxTree tree)
    {
        var semanticModel
            = _compilation
                .GetSemanticModel(
                    tree);

        foreach (SyntaxNode node in tree
            .GetRoot()
            .DescendantNodes())
        {
            InspectReference(
                semanticModel,
                node);
        }

        // A file csf is switched off for (`// @csformat-skip`), that is generated (spec
        // § 15) or that mixes line endings is never rewritten, so nothing it declares or
        // reaches may be reordered, or its declarations would be left behind and its calls
        // would bind to the wrong parameters. (Code compiled nowhere, an inactive #if branch
        // or a file that does not parse, cannot be bound; WholeSetReorderPlanBuilder reads
        // it by name, through UncompiledCode.)
        if (FormatSkipMarker
            .IsPresent(
                tree)
            || IsGenerated(
                tree)
            || MixesLineEndings(
                tree))
        {
            BlockEverythingIn(
                semanticModel,
                tree);
        }
    }

    // Each case tests the reference's name against the candidates before binding, the
    // gate's dominant cost: a reference blocks a candidate only by naming it. A nameless
    // shape (a collection-initializer Add, a target-typed new) is always inspected.
    private void InspectReference(
        SemanticModel model,
        SyntaxNode node)
    {
        switch (node)
        {
            case BaseObjectCreationExpressionSyntax objectCreation
                when CouldNameCandidateConstructor(
                    objectCreation):
            {
                InspectObjectCreation(
                    model,
                    objectCreation);

                break;
            }
            case ElementAccessExpressionSyntax elementAccess when _candidateNames.HasIndexerCandidate:
            {
                InspectIndexerReference(
                    elementAccess,
                    model);

                break;
            }
            case ElementBindingExpressionSyntax elementBinding when _candidateNames.HasIndexerCandidate:
            {
                // `g?[1, "x"]`: the element access of a conditional-access chain.
                InspectIndexerReference(
                    elementBinding,
                    model);

                break;
            }
            case ImplicitElementAccessSyntax implicitElementAccess when _candidateNames.HasIndexerCandidate:
            {
                // `new T { [1, "x"] = 5 }`: an indexer assignment in an object initializer.
                InspectIndexerReference(
                    implicitElementAccess,
                    model);

                break;
            }
            case ConstructorInitializerSyntax constructorInitializer
                when constructorInitializer.ArgumentList.Arguments.Count > 1
                    && _candidateNames.AllConstructorFamilyKeys.Count > 0:
            {
                // `: base(a, b)` and `: this(a, b)` name no type: any candidate
                // constructor could be the one they call.
                InspectConstructorCallArguments(
                    constructorInitializer
                        .ArgumentList
                        .Arguments,
                    constructorInitializer,
                    model);

                break;
            }
            case PrimaryConstructorBaseTypeSyntax primaryConstructorBaseType
                when primaryConstructorBaseType.ArgumentList.Arguments.Count > 1
                    && _candidateNames.AllConstructorFamilyKeys.Count > 0:
            {
                InspectConstructorCallArguments(
                    primaryConstructorBaseType
                        .ArgumentList
                        .Arguments,
                    primaryConstructorBaseType,
                    model);

                break;
            }
            case InitializerExpressionSyntax initializer when _candidateNames.HasAddCandidate:
            {
                InspectCollectionInitializerElements(
                    initializer,
                    model);

                break;
            }
            case InvocationExpressionSyntax invocation
                when CouldNameCandidateMethod(
                    invocation
                        .Expression):
            {
                InspectInvocation(
                    invocation,
                    model);

                break;
            }
            case TypeOfExpressionSyntax typeOf
                when TypeSimpleName(
                    typeOf
                        .Type) is { } typeName
                    && IsCandidateTypeOrAliasName(
                        typeName):
            {
                InspectTypeOf(
                    model,
                    typeOf);

                break;
            }
            case TypeArgumentListSyntax typeArgumentList
                when NamesCandidateTypeOrAlias(
                    typeArgumentList):
            {
                InspectReflectedTypeArguments(
                    model,
                    typeArgumentList);

                break;
            }
            case SimpleNameSyntax simpleName
                when _candidateNames
                    .MatchesMethodName(
                        simpleName
                            .Identifier
                            .ValueText):
            {
                // SimpleNameSyntax covers `Run<string>` as well as `Run`: a generic method
                // group is as unrewritable as a bare one.
                InspectBareName(
                    simpleName,
                    model);

                break;
            }
            case WithElementSyntax withElement:
            {
                InspectWithElement(
                    model,
                    withElement);

                break;
            }
        }
    }

    private void InspectObjectCreation(
        SemanticModel model,
        BaseObjectCreationExpressionSyntax objectCreation)
    {
        // An unresolved creation blocks every constructor it could name, or the declaration
        // is reordered and this call left behind.
        if (model
                .GetSymbolInfo(
                    objectCreation)
                .Symbol is IMethodSymbol constructor)
        {
            ApprovedUnlessPositionalAccessorNearby(
                objectCreation,
                constructor);

            if (objectCreation
                    .ArgumentList is { } argumentList)
            {
                BlockIfArgumentOrderChanges(
                    argumentList
                        .Arguments,
                    constructor,
                    indexShift: 0,
                    model,
                    constructor);
            }

            return;
        }

        BlockIfNamesCandidate(
            model,
            objectCreation);
    }

    // `x[a, b]`, the `?[a, b]` of a conditional-access chain and the `[a, b] = v` of an
    // object initializer. An element access spells no name to pre-filter on, so every one
    // in a workspace with a multi-parameter indexer candidate reaches here; the syntactic
    // tests come before the bind, which only a positional accessor nearby or two arguments
    // that could swap can turn into a block. An unresolved element access names nothing
    // the gate could block.
    private void InspectIndexerReference(
        ExpressionSyntax indexerReference,
        SemanticModel model)
    {
        var positionalAccessorNearby
            = HasPositionalAccessorNearby(
                indexerReference);

        var arguments
            = indexerReference switch
            {
                ElementAccessExpressionSyntax elementAccess => elementAccess
                    .ArgumentList
                    .Arguments,
                ElementBindingExpressionSyntax elementBinding => elementBinding
                    .ArgumentList
                    .Arguments,
                ImplicitElementAccessSyntax implicitElementAccess => implicitElementAccess
                    .ArgumentList
                    .Arguments,
                _ => default,
            };

        if (!positionalAccessorNearby
            && arguments.Count < 2)
        {
            return;
        }

        // A resolved indexer is what blocks here, so an empty answer is confirmed first.
        var symbolInfo
            = SymbolInfoConfirmingEmpty(
                ref model,
                indexerReference);

        if (symbolInfo
                .Symbol is not IPropertySymbol
            {
                IsIndexer: true
            } indexer)
        {
            return;
        }

        if (positionalAccessorNearby)
        {
            BlockIfCandidate(
                indexer);

            return;
        }

        // The rewriter binds the arguments to the accessor's parameters.
        if (!((indexer
            .GetMethod
            ?? indexer
                .SetMethod) is { } accessor))
        {
            return;
        }

        BlockIfArgumentOrderChanges(
            arguments,
            accessor,
            indexShift: 0,
            model,
            indexer);
    }

    // `: base(a, b)`, `: this(a, b)` and a primary constructor's `: Base(a, b)`.
    private void InspectConstructorCallArguments(
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        SyntaxNode call,
        SemanticModel model)
    {
        if (model
                .GetSymbolInfo(
                    call)
                .Symbol is IMethodSymbol constructor)
        {
            BlockIfArgumentOrderChanges(
                arguments,
                constructor,
                indexShift: 0,
                model,
                constructor);
        }
    }

    // A collection initializer's elements are positional calls to Add that the rewriter
    // does not rewrite.
    private void InspectCollectionInitializerElements(
        InitializerExpressionSyntax initializer,
        SemanticModel model)
    {
        if (!initializer
            .IsKind(
                SyntaxKind.CollectionInitializerExpression))
        {
            return;
        }

        foreach (var expressionSyntax in initializer
            .Expressions)
        {
            var symbolInfo
                = model
                    .GetCollectionInitializerSymbolInfo(
                        expressionSyntax);

            // A resolved Add is what blocks here, so an empty answer is confirmed first.
            for (
                var retry = 0;
                symbolInfo
                    .Symbol is null
                    && symbolInfo
                        .CandidateSymbols
                        .IsEmpty
                    && retry < TransientBindRetryCount;
                retry++)
            {
                model
                    = _compilation
                        .GetSemanticModel(
                            expressionSyntax
                                .SyntaxTree);

                symbolInfo
                    = model
                        .GetCollectionInitializerSymbolInfo(
                            expressionSyntax);
            }

            BlockIfCandidate(
                symbolInfo
                    .Symbol);
        }
    }

    // A callee with no simple name (a delegate-valued expression invoked directly) is
    // inspected; it binds to a delegate Invoke and the gate moves on.
    private bool CouldNameCandidateMethod(
        ExpressionSyntax callee)
        => CalleeSimpleName(
            callee) is not { } calleeSimpleName
            || _candidateNames
                .MatchesMethodName(
                    calleeSimpleName);

    private void InspectInvocation(
        InvocationExpressionSyntax invocation,
        SemanticModel model)
    {
        // A null symbol with candidates (overload resolution failed, dynamic dispatch) blocks
        // every candidate the callee could name.
        if (model
                .GetSymbolInfo(
                    invocation)
                .Symbol is IMethodSymbol method)
        {
            ApprovedUnlessPositionalAccessorNearby(
                invocation,
                method);

            InspectInvocationArguments(
                invocation,
                method,
                model);

            return;
        }

        BlockIfNamesCandidate(
            model,
            invocation
                .Expression);
    }

    // The callee and slot shift as the rewriter reads them: an extension-block
    // implementation called in static form, `Exts.Pick(receiver, …)`, passes the receiver
    // ahead of the member's parameters; a reduced extension call does not pass it at all.
    private void InspectInvocationArguments(
        InvocationExpressionSyntax invocation,
        IMethodSymbol method,
        SemanticModel model)
    {
        if (ExtensionImplementation
                .DeclaredMemberOf(
                    method) is not null)
        {
            BlockIfArgumentOrderChanges(
                invocation
                    .ArgumentList
                    .Arguments,
                method,
                indexShift: 0,
                model,
                method,
                ExtensionImplementation.ReceiverFirst);

            return;
        }

        BlockIfArgumentOrderChanges(
            invocation
                .ArgumentList
                .Arguments,
            method
                .ReducedFrom
                ?? method,
            method.MethodKind == MethodKind.ReducedExtension
                ? 1
                : 0,
            model,
            method);
    }

    // `typeof(T)` hands T to code that can call its members by reflection, in parameter
    // order: a template engine calls each method of a registered filter type with the
    // template's arguments, Activator.CreateInstance(typeof(T), a, b) a constructor with
    // (a, b). No call site exists for the rewriter to fix. A `typeof` that binds to no type
    // blocks by the name it spells (through an alias, the alias's target), as a call that
    // binds to nothing does.
    private void InspectTypeOf(
        SemanticModel model,
        TypeOfExpressionSyntax typeOf)
    {
        var symbolInfo
            = SymbolInfoConfirmingEmpty(
                ref model,
                typeOf
                    .Type);

        var types
            = symbolInfo
                .CandidateSymbols
                .Prepend(
                    symbolInfo
                        .Symbol)
                .OfType<INamedTypeSymbol>()
                .Where(
                    type => type.TypeKind != TypeKind.Error)
                .ToList();

        foreach (var type in types)
        {
            BlockMembersReflectedOver(
                EveryMemberKind,
                type);
        }

        if (types.Count > 0
            || SpelledTypeName(
                model,
                typeOf
                    .Type) is not { } typeName)
        {
            return;
        }

        BlockByName(
            typeOf,
            UnboundReferenceKind.ReflectedType,
            typeName,
            _candidateNames
                .FamilyKeysForDeclaringTypeName(
                    typeName));
    }

    private bool NamesCandidateTypeOrAlias(
        TypeArgumentListSyntax typeArgumentList)
    {
        foreach (var typeArgument in typeArgumentList
            .Arguments)
        {
            if (TypeSimpleName(
                typeArgument) is { } typeName
                && IsCandidateTypeOrAliasName(
                    typeName))
            {
                return true;
            }
        }

        return false;
    }

    // An alias may stand for a type that declares or inherits a candidate.
    private bool IsCandidateTypeOrAliasName(
        string typeName)
        => TypeNamesReachingCandidates
            .Contains(
                typeName)
            || TypeAliasNames
                .Contains(
                    typeName);

    // A type argument to a type parameter marked [DynamicallyAccessedMembers] is reflected
    // over: UseMiddleware<T> finds T's Invoke and requires the HttpContext first, MapHub<T>
    // calls T's methods with the client's arguments in order. The attribute names the member
    // kinds reached, and those keep their parameter order: nothing in the source calls them
    // for the rewriter to fix. A dependency-injection registration fills a constructor by
    // type, but csf cannot tell it from an activator that passes by position, so the marked
    // kind decides. A generic that binds to nothing blocks every member of the types its
    // arguments spell, as a `typeof` that binds to nothing does.
    private void InspectReflectedTypeArguments(
        SemanticModel model,
        TypeArgumentListSyntax typeArgumentList)
    {
        if (typeArgumentList
                .Parent is not GenericNameSyntax genericName)
        {
            return;
        }

        var symbolInfo
            = SymbolInfoConfirmingEmpty(
                ref model,
                genericName);

        var generics
            = symbolInfo
                .CandidateSymbols
                .Prepend(
                    symbolInfo
                        .Symbol)
                .OfType<ISymbol>()
                .Where(
                    symbol => symbol is IMethodSymbol
                        or INamedTypeSymbol
                        {
                            TypeKind: not TypeKind.Error
                        })
                .ToList();

        foreach (var generic in generics)
        {
            var (
                typeParameters,
                typeArguments)
                = generic switch
                {
                    // A reduced extension call (`app.UseMiddleware<T>()`) has type parameters of
                    // its own that carry no attributes: the marks are on the method it was
                    // reduced from, whose type parameters match the call's type arguments.
                    IMethodSymbol method => (
                        (method
                            .ReducedFrom
                            ?? method)
                            .TypeParameters,
                        method
                            .TypeArguments),
                    INamedTypeSymbol type => (
                        type
                            .TypeParameters,
                        type
                            .TypeArguments),
                    _ => (
                        [],
                        []),
                };

            for (
                var index = 0;
                index < typeParameters.Length
                    && index < typeArguments.Length;
                index++)
            {
                if (DynamicallyAccessedMemberKinds(
                    typeParameters[index]) is not 0
                        and var kinds
                    && typeArguments[index] is INamedTypeSymbol
                    {
                        TypeKind: not TypeKind.Error
                    } reflectedType)
                {
                    BlockMembersReflectedOver(
                        kinds,
                        reflectedType);
                }
            }
        }

        if (generics.Count > 0)
        {
            return;
        }

        foreach (var typeArgument in typeArgumentList
            .Arguments)
        {
            if (SpelledTypeName(
                    model,
                    typeArgument) is not { } typeName)
            {
                continue;
            }

            BlockByName(
                typeArgument,
                UnboundReferenceKind.ReflectedType,
                typeName,
                _candidateNames
                    .FamilyKeysForDeclaringTypeName(
                        typeName));
        }
    }

    // Matched by name: a library targeting an older framework declares its own copy of the
    // attribute in the same namespace.
    private static int DynamicallyAccessedMemberKinds(
        ITypeParameterSymbol typeParameter)
    {
        foreach (var attribute in typeParameter
            .GetAttributes())
        {
            if (attribute
                    .AttributeClass is
                {
                    Name: "DynamicallyAccessedMembersAttribute"
                } attributeClass
                    && attributeClass
                        .ContainingNamespace
                        .ToDisplayString()
                        == "System.Diagnostics.CodeAnalysis"
                    && attribute
                        .ConstructorArguments is [

                        {
                            Value: int kinds
                        }
                    ])
            {
                return kinds;
            }
        }

        return 0;
    }

    // Inherited methods and indexers too (reflection over public members sees them), and
    // the type's own constructors. PublicParameterlessConstructor alone reaches nothing that
    // could reorder.
    private void BlockMembersReflectedOver(
        int kinds,
        INamedTypeSymbol type)
    {
        var methods
            = (kinds & ReflectedMethodKinds) != 0;

        var constructors
            = (kinds & ReflectedConstructorKinds) != 0;

        var indexers
            = (kinds & ReflectedPropertyKinds) != 0;

        for (
            var current
                = type
                    .OriginalDefinition;
            current is not null;
            current
                = current
                    .BaseType
                    ?.OriginalDefinition)
        {
            foreach (var member in current
                .GetMembers())
            {
                if (member switch
                    {
                        IMethodSymbol
                        {
                            MethodKind: MethodKind.Constructor
                        } => constructors
                            && SymbolEqualityComparer
                                .Default
                                .Equals(
                                    current,
                                    type
                                        .OriginalDefinition),
                        IMethodSymbol => methods,
                        IPropertySymbol
                        {
                            IsIndexer: true
                        } => indexers,
                        _ => false,
                    })
                {
                    BlockIfCandidate(
                        member);
                }
            }
        }
    }

    // Through an alias, the alias's target, resolved or not.
    private static string? SpelledTypeName(
        SemanticModel model,
        TypeSyntax type)
        => type is IdentifierNameSyntax identifier
            && model
                .GetAliasInfo(
                    identifier)
                ?.Target is { } aliasTarget
            ? aliasTarget
                .Name
            : TypeSimpleName(
                type);

    // A name that is not a callee is a method group, a `nameof` or a delegate conversion:
    // no call for the rewriter to permute.
    private void InspectBareName(
        SimpleNameSyntax identifier,
        SemanticModel model)
    {
        if (IsCalleeOfInvocation(
            identifier))
        {
            return;
        }

        if (IsAttributeName(
            identifier))
        {
            // An attribute name binds to the attribute's constructor, and the attribute is
            // a call the rewriter permutes.
            return;
        }

        BlockIfNamesCandidate(
            model,
            identifier);
    }

    private static bool IsCalleeOfInvocation(
        SimpleNameSyntax identifier)
    {
        SyntaxNode syntaxNode
            = identifier;

        if (identifier
            .Parent is MemberAccessExpressionSyntax memberAccess
            && memberAccess.Name == identifier)
        {
            syntaxNode
                = memberAccess;
        }

        return syntaxNode
            .Parent is InvocationExpressionSyntax invocation
            && invocation.Expression == syntaxNode;
    }

    // `Mark` in `[Mark(...)]` or `[Ns.Mark(...)]`.
    private static bool IsAttributeName(
        SimpleNameSyntax identifier)
    {
        SyntaxNode? syntaxNode
            = identifier;

        while (syntaxNode is SimpleNameSyntax
            or QualifiedNameSyntax)
        {
            if (syntaxNode.Parent is AttributeSyntax)
            {
                return true;
            }

            syntaxNode
                = syntaxNode
                    .Parent;
        }

        return false;
    }

    // A `with(…)` names no type or builder method, so it is always inspected.
    // A builder method's span parameter must stay last, so a builder is blocked, not rewritten.
    private void InspectWithElement(
        SemanticModel model,
        WithElementSyntax withElement)
    {
        if (model
                .GetSymbolInfo(
                    withElement)
                .Symbol is not IMethodSymbol method)
        {
            BlockIfNamesCandidate(
                model,
                withElement);

            return;
        }

        if (method.MethodKind == MethodKind.Constructor)
        {
            ApprovedUnlessPositionalAccessorNearby(
                withElement,
                method);

            BlockIfArgumentOrderChanges(
                withElement
                    .ArgumentList
                    .Arguments,
                method,
                indexShift: 0,
                model,
                method);

            return;
        }

        BlockIfCandidate(
            method);
    }

    private void BlockIfNamesCandidate(
        SemanticModel model,
        SyntaxNode reference)
    {
        var symbolInfo
            = SymbolInfoConfirmingEmpty(
                ref model,
                reference);

        BlockIfCandidate(
            symbolInfo
                .Symbol);

        foreach (ISymbol candidate in symbolInfo
            .CandidateSymbols)
        {
            BlockIfCandidate(
                candidate);
        }

        if (!(symbolInfo
            .Symbol is null
            && symbolInfo
                .CandidateSymbols
                .IsEmpty))
        {
            return;
        }

        // A reference that names a candidate and binds to nothing cannot block by symbol:
        // in a compilation missing its metadata references (a run before restore) every call
        // bound to nothing, and the declarations reordered while the callers stayed. It
        // blocks every family its name could reach; a broken call costs at most a reorder.
        BlockAllFamiliesNamedBy(
            reference);
    }

    private void BlockAllFamiliesNamedBy(
        SyntaxNode reference)
    {
        var simpleName
            = reference switch
            {
                ExpressionSyntax expression
                    when CalleeSimpleName(
                        expression) is { } calleeName
                    => calleeName,
                ObjectCreationExpressionSyntax explicitCreation => TypeSimpleName(
                    explicitCreation
                        .Type),
                _ => null,
            };

        if (simpleName is null)
        {
            // A target-typed new could construct any candidate constructor's type.
            BlockByName(
                reference,
                UnboundReferenceKind.TargetTypedNew,
                "new",
                _candidateNames
                    .AllConstructorFamilyKeys);

            return;
        }

        BlockByName(
            reference,
            UnboundReferenceKind.Call,
            simpleName,
            _candidateNames
                .FamilyKeysForMethodName(
                    simpleName)
                .Concat(
                    _candidateNames
                        .FamilyKeysForConstructedTypeName(
                            simpleName)));
    }

    // `Foo` from `Foo(…)`, `x.Foo(…)`, `x?.Foo(…)`, `Foo<T>(…)`; null for a callee that is
    // not a named expression.
    private static string? CalleeSimpleName(
        ExpressionSyntax callee)
        => callee switch
        {
            SimpleNameSyntax simpleName => simpleName
                .Identifier
                .ValueText,
            MemberAccessExpressionSyntax memberAccess => memberAccess
                .Name
                .Identifier
                .ValueText,
            MemberBindingExpressionSyntax memberBinding => memberBinding
                .Name
                .Identifier
                .ValueText,
            _ => null,
        };

    // In code only this variant compiles a reference that binds to nothing never blocks: it
    // is recorded, and reported if one of those families is reordered. Elsewhere in a
    // variant it is the real compilations' to judge: a build that does not bind code every
    // build compiles does not build.
    private void BlockByName(
        SyntaxNode reference,
        UnboundReferenceKind kind,
        string name,
        IEnumerable<string> familyKeys)
    {
        if (_onlyHere is null)
        {
            _unrewritableReferenceFamilyKeys
                .UnionWith(
                    familyKeys);

            return;
        }

        if (!IsOnlyHere(
            reference))
        {
            return;
        }

        _unboundReferences
            .Add(
                new UnboundReference(
                    reference
                        .SyntaxTree,
                    reference
                        .SpanStart,
                    kind,
                    name,
                    familyKeys
                        .ToList()));
    }

    private bool IsOnlyHere(
        SyntaxNode node)
        => IsOnlyHere(
            node
                .SyntaxTree,
            node
                .Span);

    // The one decision for a resolved invocation, object creation or element access.
    private void ApprovedUnlessPositionalAccessorNearby(
        SyntaxNode callSite,
        ISymbol resolvedSymbol)
    {
        if (!HasPositionalAccessorNearby(
            callSite))
        {
            return;
        }

        BlockIfCandidate(
            resolvedSymbol);
    }

    // Syntactic and scoped to one statement, so a resolved candidate call pays a small walk.
    private static bool HasPositionalAccessorNearby(
        SyntaxNode callSite)
        => PositionalAccessorScopeOf(
            callSite)
            .DescendantNodes()
            .Any(
                IsPositionalAccessorOnCallbackParameter);

    // The statement (or initializer or expression body) enclosing the outermost anonymous
    // function around the call: past every lambda, so that an accessor in a sibling lambda
    // of the setup the call is chained into (`mock.M(…).Returns(x => …ArgAt…)`) is seen.
    // A setup split over two statements and an accessor wrapped in a helper are out of
    // reach without dataflow, and accepted.
    private static SyntaxNode PositionalAccessorScopeOf(
        SyntaxNode callSite)
    {
        var origin
            = OutermostCallbackOrigin(
                callSite);

        if (origin
                .FirstAncestorOrSelf<StatementSyntax>() is { } enclosingStatement)
        {
            return enclosingStatement;
        }

        if (origin
                .FirstAncestorOrSelf<ArrowExpressionClauseSyntax>() is { } arrowExpressionClause)
        {
            return arrowExpressionClause;
        }

        if (origin
                .FirstAncestorOrSelf<EqualsValueClauseSyntax>() is { } equalsValueClause)
        {
            return equalsValueClause;
        }

        return origin;
    }

    private static SyntaxNode OutermostCallbackOrigin(
        SyntaxNode callSite)
        => callSite
            .Ancestors()
            .OfType<AnonymousFunctionExpressionSyntax>()
            .LastOrDefault()
            ?? callSite;

    // `x.ArgAt<int>(0)`, `call.GetArgument<int>(0)`, or an element access on the parameter
    // or one hop off it (`ci[0]`, `call.Arguments[0]`, `ci.Args()[0]`).
    private static bool IsPositionalAccessorOnCallbackParameter(
        SyntaxNode node)
        => node switch
        {
            InvocationExpressionSyntax invocation => IsPositionalAccessorInvocation(
                invocation),
            ElementAccessExpressionSyntax elementAccess => IsPositionalElementAccess(
                elementAccess),
            _ => false,
        };

    private static bool IsPositionalAccessorInvocation(
        InvocationExpressionSyntax invocation)
    {
        if (invocation
                .Expression is not MemberAccessExpressionSyntax memberAccess)
        {
            return false;
        }

        if (!PositionalAccessorNames
            .Contains(
                memberAccess
                    .Name
                    .Identifier
                    .ValueText))
        {
            return false;
        }

        return IsCallbackParameterReceiver(
            memberAccess
                .Expression);
    }

    // One hop at most (`call.Arguments[0]`, `ci.Args()[0]`), so `ci.Args().ToArray()[0]`,
    // `call.Arguments.Get<T>(0)` (a `Get` in PositionalAccessorNames would block every
    // `x.Get(0)`) and `ci.Args().ElementAt(0)` are accepted.
    private static bool IsPositionalElementAccess(
        ElementAccessExpressionSyntax elementAccess)
    {
        var receiver
            = PositionalAccessorReceiver(
                elementAccess
                    .Expression);

        if (IsCallbackParameterReceiver(
            receiver))
        {
            return true;
        }

        return OneHopReceiver(
            receiver) is { } oneHopReceiver
            && IsCallbackParameterReceiver(
                oneHopReceiver);
    }

    // A conditional-access receiver (`ci?.ArgAt…`, `ci?[0]`) parses as a binding expression,
    // not these shapes, and is accepted: rare on a CallInfo.
    private static bool IsCallbackParameterReceiver(
        ExpressionSyntax receiver)
        => receiver is IdentifierNameSyntax identifier
            && NamesAnEnclosingCallbackParameter(
                identifier);

    // The syntactic stand-in for "the callback's CallInfo parameter": the veto never binds,
    // so that it stays cheap and fires on the shape rather than a library's types.
    private static bool NamesAnEnclosingCallbackParameter(
        IdentifierNameSyntax identifier)
    {
        var name
            = identifier
                .Identifier
                .ValueText;

        return identifier
            .Ancestors()
            .Any(
                ancestor => DeclaresParameterNamed(
                    name,
                    ancestor));
    }

    // A named method or local function passed as the callback (`Returns(Forward)`) reads
    // the CallInfo off an ordinary parameter, so those count with anonymous functions.
    private static bool DeclaresParameterNamed(
        string name,
        SyntaxNode node)
        => node switch
        {
            AnonymousFunctionExpressionSyntax anonymousFunction => DeclaresParameterNamed(
                anonymousFunction,
                name),
            BaseMethodDeclarationSyntax baseMethodDeclaration => DeclaresParameterNamed(
                name,
                baseMethodDeclaration
                    .ParameterList),
            LocalFunctionStatementSyntax localFunction => DeclaresParameterNamed(
                name,
                localFunction
                    .ParameterList),
            _ => false,
        };

    private static bool DeclaresParameterNamed(
        AnonymousFunctionExpressionSyntax anonymousFunction,
        string name)
        => anonymousFunction switch
        {
            SimpleLambdaExpressionSyntax simpleLambda => simpleLambda
                .Parameter
                .Identifier
                .ValueText
                == name,
            ParenthesizedLambdaExpressionSyntax parenthesizedLambda => DeclaresParameterNamed(
                name,
                parenthesizedLambda
                    .ParameterList),
            AnonymousMethodExpressionSyntax anonymousMethod => DeclaresParameterNamed(
                name,
                anonymousMethod
                    .ParameterList),
            _ => false,
        };

    private static bool DeclaresParameterNamed(
        string name,
        ParameterListSyntax? parameterList)
        => parameterList
            ?.Parameters
            .Any(
                parameter => parameter.Identifier.ValueText == name)
            ?? false;

    // `call` from `call.Arguments`, `ci` from `ci.Args()`; null for any other shape.
    private static ExpressionSyntax? OneHopReceiver(
        ExpressionSyntax expression)
        => expression switch
        {
            MemberAccessExpressionSyntax memberAccess => PositionalAccessorReceiver(
                memberAccess
                    .Expression),
            InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax memberAccess
            } => PositionalAccessorReceiver(
                memberAccess
                    .Expression),
            _ => null,
        };

    // `ci` from `(ci)` or `((CallInfo)ci)`.
    private static ExpressionSyntax PositionalAccessorReceiver(
        ExpressionSyntax receiver)
        => receiver switch
        {
            ParenthesizedExpressionSyntax parenthesized => PositionalAccessorReceiver(
                parenthesized
                    .Expression),
            CastExpressionSyntax cast => PositionalAccessorReceiver(
                cast
                    .Expression),
            _ => receiver,
        };

    // C# evaluates a call's arguments in the order written, named or not, so where the
    // rewrite runs two in the other order and the order can matter
    // (ArgumentEvaluationOrder) the call computes something else:
    // Area(reader.Next(), reader.Next()) passes width 1 and height 2 as written, and width
    // 2 and height 1 once the parameters swap. No rewrite keeps both orders.
    private void BlockIfArgumentOrderChanges(
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        IMethodSymbol callee,
        int indexShift,
        SemanticModel model,
        ISymbol resolvedSymbol,
        Func<int[], int[]>? toCalleePermutation = null)
    {
        if (arguments.Count < 2
            || PermutationReaching(
                resolvedSymbol) is not { } permutation)
        {
            return;
        }

        if (_argumentSlots
            .Of(
                arguments,
                callee,
                indexShift,
                toCalleePermutation
                    ?.Invoke(
                        permutation)
                    ?? permutation) is { } slots
            && ArgumentEvaluationOrder
                .Changes(
                    arguments,
                    model,
                    slots))
        {
            BlockIfCandidate(
                resolvedSymbol);
        }
    }

    // The permutation the plan would give the family `symbol` reaches: the candidate's own
    // where this compilation owns the family, and otherwise the rule the owner applies to the
    // family's root (ParameterReorder.PermutationOf), which keys the plan. Null where nothing
    // would move.
    private int[]? PermutationReaching(
        ISymbol symbol)
    {
        if (ReorderTargetOf(
                symbol) is not { } target)
        {
            return null;
        }

        if (_candidates
            .TryGetValue(
                target,
                out var candidatePermutation))
        {
            return candidatePermutation;
        }

        if (!_permutationsReached
            .TryGetValue(
                target,
                out var permutation))
        {
            var root
                = target switch
                {
                    IMethodSymbol method => ParameterReorder
                        .FamilyRootOf(
                            method),
                    IPropertySymbol indexer
                        when (indexer
                            .PartialDefinitionPart
                            ?? indexer) is var canonical
                            && (canonical
                                .GetMethod
                                ?? canonical
                                    .SetMethod) is { } accessor
                        => ParameterReorder
                            .FamilyRootOf(
                                accessor),
                    _ => null,
                };

            permutation
                = root is null
                    ? null
                    : ParameterReorder
                        .PermutationOf(
                            root);

            if (permutation is not null
                && ParameterReorder
                    .IsIdentity(
                        permutation))
            {
                permutation
                    = null;
            }

            _permutationsReached[target]
                = permutation;
        }

        return permutation;
    }

    private bool IsGenerated(
        SyntaxTree tree)
        => _isGenerated is { } isGenerated
            ? isGenerated(
                tree)
            : GeneratedCode
                .IsGenerated(
                    editorConfig: null,
                    tree: tree);

    // The per-file pipeline (FormatRunner) leaves a file that mixes line endings unchanged.
    private static bool MixesLineEndings(
        SyntaxTree tree)
        => LineEndings
            .Detect(
                tree
                    .GetText()
                    .ToString())
            == LineEndingStyle.Mixed;

    // Every candidate a skipped file declares or reaches, a cref with a parameter list
    // included (the rewriter permutes that list in any other file). A
    // collection-initializer Add needs nothing here: the gate blocks it in every file.
    private void BlockEverythingIn(
        SemanticModel model,
        SyntaxTree tree)
    {
        var root
            = tree
                .GetRoot();

        foreach (SyntaxNode node in root
            .DescendantNodes())
        {
            switch (node)
            {
                case BaseMethodDeclarationSyntax
                    or LocalFunctionStatementSyntax
                    or IndexerDeclarationSyntax:
                {
                    var declaredSymbol
                        = model
                            .GetDeclaredSymbol(
                                node);

                    for (
                        var retry = 0;
                        declaredSymbol is null
                            && retry < TransientBindRetryCount;
                        retry++)
                    {
                        declaredSymbol
                            = _compilation
                                .GetSemanticModel(
                                    tree)
                                .GetDeclaredSymbol(
                                    node);
                    }

                    // Either half of a partial member blocks the family both share.
                    BlockIfCandidate(
                        declaredSymbol);

                    break;
                }
                case BaseObjectCreationExpressionSyntax objectCreation
                    when CouldNameCandidateConstructor(
                        objectCreation):
                {
                    BlockEach(
                        model,
                        objectCreation);

                    break;
                }
                case ConstructorInitializerSyntax constructorInitializer:
                {
                    BlockEach(
                        model,
                        constructorInitializer);

                    break;
                }
                case PrimaryConstructorBaseTypeSyntax primaryConstructorBaseType:
                {
                    BlockEach(
                        model,
                        primaryConstructorBaseType);

                    break;
                }
                case AttributeSyntax attribute:
                {
                    BlockEach(
                        model,
                        attribute);

                    break;
                }
                case ElementAccessExpressionSyntax
                    or ElementBindingExpressionSyntax
                    or ImplicitElementAccessSyntax when _candidateNames.HasIndexerCandidate:
                {
                    BlockEach(
                        model,
                        node);

                    break;
                }
                case SimpleNameSyntax simpleName
                    when _candidateNames
                        .MatchesMethodName(
                            simpleName
                                .Identifier
                                .ValueText):
                {
                    BlockEach(
                        model,
                        simpleName);

                    break;
                }
            }
        }

        foreach (var crefAttribute in root
            .DescendantNodes(
                descendIntoTrivia: true)
            .OfType<XmlCrefAttributeSyntax>())
        {
            if (NamesAParameterList(
                crefAttribute
                    .Cref))
            {
                BlockEach(
                    model,
                    crefAttribute
                        .Cref);
            }
        }
    }

    // A target-typed `new(…)` names no type and is always inspected. `new Alias(…)` is
    // compared by the alias's name and skipped, which only matters for an unresolvable
    // creation (a resolved one never blocks): code that does not compile anyway.
    private bool CouldNameCandidateConstructor(
        BaseObjectCreationExpressionSyntax objectCreation)
        => objectCreation is not ObjectCreationExpressionSyntax explicitCreation
            || TypeSimpleName(
                explicitCreation
                    .Type) is not { } typeSimpleName
            || _candidateNames
                .MatchesConstructedTypeName(
                    typeSimpleName);

    // `T` from `T`, `N.T`, `N.T<X>`, `global::N.T`; null for another shape, which the
    // caller inspects.
    private static string? TypeSimpleName(
        TypeSyntax type)
        => type switch
        {
            SimpleNameSyntax simpleName => simpleName
                .Identifier
                .ValueText,
            QualifiedNameSyntax qualifiedName => TypeSimpleName(
                qualifiedName
                    .Right),
            AliasQualifiedNameSyntax aliasQualifiedName => TypeSimpleName(
                aliasQualifiedName
                    .Name),
            _ => null,
        };

    private void BlockEach(
        SemanticModel model,
        SyntaxNode node)
    {
        var symbolInfo
            = SymbolInfoConfirmingEmpty(
                ref model,
                node);

        BlockIfCandidate(
            symbolInfo
                .Symbol);

        foreach (var candidateSymbol in symbolInfo
            .CandidateSymbols)
        {
            BlockIfCandidate(
                candidateSymbol);
        }
    }

    // Re-binds an empty answer on up to TransientBindRetryCount fresh models before trusting
    // it (see the constant). `model` is left as the last model bound on, so that the
    // caller's later binds share it.
    private SymbolInfo SymbolInfoConfirmingEmpty(
        ref SemanticModel model,
        SyntaxNode node)
    {
        var symbolInfo
            = model
                .GetSymbolInfo(
                    node);

        for (
            var retry = 0;
            symbolInfo
                .Symbol is null
                && symbolInfo
                    .CandidateSymbols
                    .IsEmpty
                && retry < TransientBindRetryCount;
            retry++)
        {
            model
                = _compilation
                    .GetSemanticModel(
                        node
                            .SyntaxTree);

            symbolInfo
                = model
                    .GetSymbolInfo(
                        node);
        }

        return symbolInfo;
    }

    private void BlockIfCandidate(
        ISymbol? symbol,
        [System.Runtime.CompilerServices.CallerMemberName] string caller = "")
    {
        if (ReorderTargetOf(
                symbol) is not { } reorderTarget)
        {
            return;
        }

        if (DiagMatches(
            reorderTarget))
        {
            Diag(
                $"unrewritable-reference key for {reorderTarget
                    .Name} via {caller}; locally-blocked={_candidates
                    .ContainsKey(
                        reorderTarget)}");
        }

        // The root's key too: the plan keys a family by its root, and a method group of
        // `Derived.M` in another project once left the family of `Base.M` to reorder.
        _unrewritableReferenceFamilyKeys
            .Add(
                FamilyKey
                    .Of(
                        reorderTarget));

        foreach (var familyRoot in FamilyRootsOf(
            reorderTarget))
        {
            _unrewritableReferenceFamilyKeys
                .Add(
                    FamilyKey
                        .Of(
                            familyRoot));
        }

        if (_candidates
            .ContainsKey(
                reorderTarget))
        {
            _blocked
                .Add(
                    _familyRootOf[reorderTarget]);
        }
    }

    private static ISymbol? ReorderTargetOf(
        ISymbol? symbol)
        => symbol switch
        {
            IMethodSymbol method => ReorderTargetOf(
                method),
            IPropertySymbol
            {
                IsIndexer: true
            } indexer => indexer
                .OriginalDefinition,
            _ => null,
        };

    // The plan keys a method on its original definition and an accessor on its indexer;
    // a reduced extension method and an extension-block implementation key on the member
    // declared.
    private static ISymbol ReorderTargetOf(
        IMethodSymbol method)
    {
        var iMethodSymbol
            = method
                .ReducedFrom
                ?? ExtensionImplementation
                    .DeclaredMemberOf(
                        method)
                ?? method;

        if (iMethodSymbol
                .AssociatedSymbol is IPropertySymbol indexerProperty)
        {
            return indexerProperty
                .OriginalDefinition;
        }

        return iMethodSymbol
            .OriginalDefinition;
    }

    // The symbol's own or its containing type's name, against DiagFilter.
    private static bool DiagMatches(
        ISymbol? symbol)
        => symbol is not null
            && (DiagMatchesText(
                symbol
                    .Name)
                || symbol
                    .ContainingType is { } containingType
                    && DiagMatchesText(
                        containingType
                            .Name));

    private void Diag(
        string message)
        => Console
            .Error
            .WriteLine(
                $"[reorder-diag] {_compilation
                    .AssemblyName}: {message}");

    // As the plan keys them: for an indexer, the indexer owning each root of its accessor.
    private static IEnumerable<ISymbol> FamilyRootsOf(
        ISymbol reorderTarget)
        => reorderTarget switch
        {
            IMethodSymbol method => ParameterReorder
                .LinkedFamilyRootsOf(
                    method)
                .Select(
                    OwningIndexerOrSelf),
            IPropertySymbol indexer
                when (indexer
                    .PartialDefinitionPart
                    ?? indexer) is var canonical
                    && (canonical
                        .GetMethod
                        ?? canonical
                            .SetMethod) is { } accessor
                => ParameterReorder
                    .LinkedFamilyRootsOf(
                        accessor)
                    .Select(
                        OwningIndexerOrSelf),
            _ => [],
        };

    private static ISymbol OwningIndexerOrSelf(
        IMethodSymbol accessorRoot)
        => accessorRoot
            .AssociatedSymbol is IPropertySymbol owningIndexer
            ? owningIndexer
                .OriginalDefinition
            : accessorRoot
                .OriginalDefinition;

    // `M(string, int)`, the shape the rewriter permutes; a bare `M` survives any reorder. An
    // unknown shape is taken to have one.
    private static bool NamesAParameterList(
        CrefSyntax cref)
        => (cref is QualifiedCrefSyntax qualifiedCref
            ? qualifiedCref
                .Member
            : cref) switch
        {
            TypeCrefSyntax => false,
            NameMemberCrefSyntax nameMemberCref => nameMemberCref
                .Parameters is not null,
            IndexerMemberCrefSyntax indexerMemberCref => indexerMemberCref
                .Parameters is not null,
            OperatorMemberCrefSyntax operatorMemberCref => operatorMemberCref
                .Parameters is not null,
            ConversionOperatorMemberCrefSyntax conversionOperatorMemberCref => conversionOperatorMemberCref
                .Parameters is not null,
            _ => true,
        };

    // A family whose root only this variant compiles is not reordered: its callers may sit
    // in another project's inactive code, which no variant of this project binds. Its
    // members are held back in every compilation, where each may root a family of its own.
    private void BlockFamiliesRootedInOwnCode()
    {
        if (_onlyHere is null)
        {
            return;
        }

        foreach (var (member, familyRoot) in _familyRootOf)
        {
            if (!IsDeclaredOnlyHere(
                familyRoot))
            {
                continue;
            }

            _blocked
                .Add(
                    familyRoot);

            _unrewritableReferenceFamilyKeys
                .Add(
                    FamilyKey
                        .Of(
                            member));
        }
    }

    private bool IsDeclaredOnlyHere(
        ISymbol symbol)
        => symbol
            .DeclaringSyntaxReferences
            .Any(
                reference => IsOnlyHere(
                    reference
                        .SyntaxTree,
                    reference
                        .Span));

    // In a variant compilation, whether `span` of `tree` is code only it compiles.
    private bool IsOnlyHere(
        SyntaxTree tree,
        TextSpan span)
        => _onlyHere is not null
            && _onlyHere
                .TryGetValue(
                    tree,
                    out var spans)
            && spans
                .Any(
                    onlyHere => onlyHere
                        .Contains(
                            span));

    private (Dictionary<ISymbol, string> FamilyKeyOf, Dictionary<string, ISymbol> MemberByFamilyKey) SurvivorFamilyMaps()
    {
        Dictionary<ISymbol, string> familyKeyOf
            = new(
                SymbolEqualityComparer.Default);

        Dictionary<string, ISymbol> memberByFamilyKey
            = new(
                StringComparer.Ordinal);

        foreach (ISymbol member in _candidates
            .Keys)
        {
            var familyKey
                = FamilyKey
                    .Of(
                        _familyRootOf[member]);

            familyKeyOf[member]
                = familyKey;

            // Any member stands for the family.
            memberByFamilyKey
                .TryAdd(
                    familyKey,
                    member);
        }

        return (
            familyKeyOf,
            memberByFamilyKey);
    }

    /// <summary>Adds this compilation's candidate names to the whole set's gate pre-filter.</summary>
    public void ContributeCandidateNamesTo(
        ReorderCandidateNames candidateNames)
    {
        foreach (ISymbol candidate in CollectedCandidates)
        {
            candidateNames
                .Add(
                    candidate);
        }
    }

    /// <summary>Whether <paramref name="text"/> contains a <see cref="DiagFilter"/> substring.</summary>
    internal static bool DiagMatchesText(
        string text)
    {
        if (DiagFilter is not { } filters)
        {
            return false;
        }

        foreach (var filter in filters)
        {
            if (text
                .Contains(
                    filter,
                    StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Materialises every candidate's signature (parameter types, return type, defaults,
    /// constraints) on the caller's thread before the parallel gate reads them from every
    /// referring compilation at once. The measured plan flip was in the collect phase,
    /// which <see cref="WholeSetReorderPlanBuilder"/> serialises; this closes the gate's
    /// own first-touch window for a few dozen property reads per candidate.
    /// </summary>
    public void PrewarmCandidateSignatures()
    {
        foreach (ISymbol candidate in _candidates
            .Keys)
        {
            PrewarmSignature(
                candidate);

            PrewarmSignature(
                _familyRootOf[candidate]);
        }
    }

    private static void PrewarmSignature(
        ISymbol symbol)
    {
        switch (symbol)
        {
            case IMethodSymbol method:
            {
                _
                    = method
                        .ReturnType;

                PrewarmParameters(
                    method
                        .Parameters);

                foreach (var typeParameter in method
                    .TypeParameters)
                {
                    _
                        = typeParameter
                            .ConstraintTypes;
                }

                return;
            }
            case IPropertySymbol property:
            {
                _
                    = property
                        .Type;

                PrewarmParameters(
                    property
                        .Parameters);

                return;
            }
        }
    }

    private static void PrewarmParameters(
        System.Collections.Immutable.ImmutableArray<IParameterSymbol> parameters)
    {
        foreach (var parameter in parameters)
        {
            _
                = parameter
                    .Type;

            if (parameter
                .HasExplicitDefaultValue)
            {
                _
                    = parameter
                        .ExplicitDefaultValue;
            }
        }
    }

    private static bool InheritsFromTypeNamed(
        HashSet<string> names,
        INamedTypeSymbol type)
    {
        for (
            var baseType
                = type
                    .BaseType;
            baseType is not null;
            baseType = baseType.BaseType)
        {
            if (names
                .Contains(
                    baseType
                        .Name))
            {
                return true;
            }
        }

        return false;
    }
}
