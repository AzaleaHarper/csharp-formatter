using Csf.Domain;
using Csf.Layout;
using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Workspace;

/// <summary>
/// Builds the whole-set reorder plan: the map from each reorderable method / constructor
/// / local-function / indexer symbol to the parameter permutation that will be applied
/// to its declaration and to every one of its call sites.
/// </summary>
/// <remarks>
/// Two phases. First, every declaration in the file set that has a non-identity
/// permutation (per <see cref="ParameterReorder"/>) becomes a <em>candidate</em>.
/// Second, the SAFETY GATE walks every reference in the set: a candidate is dropped
/// the moment any reference to it is something this pass cannot rewrite — a method
/// group used as a delegate value, a <c>nameof</c>, an unresolved or dynamic call.
/// A resolved call site is always rewritable: a contiguous all-positional call is a
/// positional permutation, and any other shape (mixed named+positional, omitted
/// optionals) is rewritten by converting arguments to named form. Only candidates
/// that survive the gate remain in the returned plan.
/// </remarks>
internal sealed class ReorderPlanner
{
    // DynamicallyAccessedMemberTypes bits that reach methods (PublicMethods, NonPublicMethods,
    // the inherited non-public bit), constructors with parameters (PublicConstructors beyond the
    // parameterless one, NonPublicConstructors, the inherited bits) and properties, which
    // include indexers. All (-1) sets every bit.
    private const int EveryMemberKind
        = -1;

    private const int ReflectedConstructorKinds
        = 0x104006;

    private const int ReflectedMethodKinds
        = 0x8018;

    private const int ReflectedPropertyKinds
        = 0x40600;

    // How many fresh-model re-binds an EMPTY symbol answer gets before it is trusted
    // (#300 defense-in-depth). An empty answer on the paths below would SKIP a block —
    // the direction that de-syncs a reordered declaration from a call site — so it is
    // confirmed before being believed. NOTE the limits: the measured private corpus flip was
    // sticky shared-compilation state that fresh models do NOT clear (the real fix is
    // the sequential collect phase — see WholeSetReorderPlanBuilder.Build); these
    // retries only cover a hypothetical non-sticky transient, and they cost nothing on
    // resolved paths.
    private const int TransientBindRetryCount
        = 2;

    // #300 diagnosis: when CSF_REORDER_DIAG is set to one or more comma-separated
    // substrings, every plan-affecting decision touching a symbol (or family key)
    // whose name contains any of them is logged to stderr as a `[reorder-diag]` line.
    // Diffing two runs' lines pinpoints WHERE a run-to-run verdict flip is decided.
    // Null (off) in normal runs — every check is one null test.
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

    // Method-level interop attributes (System.Runtime.InteropServices) that make
    // the parameter order a native ABI: the native side reads arguments by SLOT,
    // not by name, and no rewriter can touch it. Matched by attribute CLASS name
    // (a same-named user attribute merely blocks a reorder — conservative).
    private static readonly HashSet<string> MethodInteropAttributeNames
        = new(
            StringComparer.Ordinal)
        {
            "DllImportAttribute",
            "LibraryImportAttribute",
            "UnmanagedCallersOnlyAttribute",
        };

    // Mocking-library accessor METHODS that read a mocked call's argument BY
    // POSITIONAL INDEX when invoked on a callback-lambda parameter: NSubstitute's
    // CallInfo.ArgAt<T>(int) and FakeItEasy's IFakeObjectCall.GetArgument<T>(int).
    // The index is bound to the mocked member's call-info SLOT order, not to the
    // argument expression this pass permutes, so a candidate call site near such
    // an accessor is unrewritable: permuting either the setup's matcher arguments
    // or a forwarding call's arguments silently re-pairs each index/type with the
    // wrong slot — a clean build that corrupts at runtime (#285). Positional reads
    // exposed as an ELEMENT ACCESS instead of a method — NSubstitute's `ci[0]` /
    // `ci.Args()[0]`, FakeItEasy's `call.Arguments[0]`, Moq's
    // `invocation.Arguments[i]` — are covered separately by
    // <see cref="IsPositionalElementAccess"/> (#285 round 3), not by this name
    // set. Matched case-insensitively: over-blocking a mock-heavy file's families
    // is acceptable; corrupting one is not.
    private static readonly HashSet<string> PositionalAccessorNames
        = new(
            StringComparer.OrdinalIgnoreCase)
        {
            "ArgAt",
            "GetArgument",
        };

    // Test-data attributes that bind their rows to method parameters BY POSITION.
    // A method carrying any of these is a positional contract: reordering its
    // parameters would silently re-pair each literal with the wrong parameter,
    // and the attribute is not a call site this pass can rewrite to compensate.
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

    // Type-level interop attributes: EVERY member of a COM-shaped type dispatches
    // positionally through a native vtable, so all of its methods and indexers
    // are positional contracts.
    private static readonly HashSet<string> TypeInteropAttributeNames
        = new(
            StringComparer.Ordinal)
        {
            "ComImportAttribute",
            "GeneratedComClassAttribute",
            "GeneratedComInterfaceAttribute",
        };

    // Where a reorder puts each argument of a call: the rewriter's own reading.
    private readonly ArgumentSlots _argumentSlots
        = new();

    // Candidates dropped by the safety gate.
    private readonly HashSet<ISymbol> _blocked
        = new(
            SymbolEqualityComparer.Default);

    // The whole-workspace candidate names driving the gate's syntactic pre-filter, set by
    // CompletePlan before any gate walk. Empty until then; a never-null default keeps the
    // gate safe to call even if no candidate names were contributed.
    private ReorderCandidateNames _candidateNames
        = new();

    // Candidate symbol -> permutation. Every member of a signature family is recorded
    // separately (so its own declaration is rewritten) but all share the family-root
    // permutation, so a call to any member reorders the same way.
    private readonly Dictionary<ISymbol, int[]> _candidates
        = new(
            SymbolEqualityComparer.Default);

    private readonly CSharpCompilation _compilation;

    // Candidate member symbol -> its signature-family root. A signature family
    // reorders ATOMICALLY: if the safety gate blocks any one member, every
    // member is dropped. A partially-reordered family is inconsistent — and a
    // second format pass would oscillate its parameter order forever.
    private readonly Dictionary<ISymbol, ISymbol> _familyRootOf
        = new(
            SymbolEqualityComparer.Default);

    // Which trees come from generated files (spec § 4.15); null tests by name and header
    // alone (GeneratedCode), with no .editorconfig.
    private readonly Func<SyntaxTree, bool>? _isGenerated;

    // In a variant compilation (#308), per tree the code that only it compiles; null in a real
    // one. The gate inspects every node of a variant too: a build with other symbols can bind
    // code that every build compiles to another member, as a method group no call rewrites.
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

    // Family keys of every method reached at an UNREWRITABLE reference position
    // during the safety gate walk — a method group, `nameof`, dynamic dispatch,
    // an unresolved invocation / object-creation, a collection-initializer Add.
    // Includes LOCAL families (which then also block via `_blocked`) AND every
    // metadata family the gate could not rewrite. The intersection builder uses
    // this set to cross-(project, TFM) gate candidates THIS compilation does
    // not own but references unrewritably.
    private readonly HashSet<string> _unrewritableReferenceFamilyKeys
        = new(
            StringComparer.Ordinal);

    public ReorderPlanner(
        CSharpCompilation compilation,
        Func<SyntaxTree, bool>? isGenerated = null,
        IReadOnlyDictionary<SyntaxTree, IReadOnlyList<TextSpan>>? onlyHere
            = null)
    {
        _compilation
            = compilation;

        _isGenerated
            = isGenerated;

        _onlyHere
            = onlyHere;
    }

    /// <summary>True when this compilation declared at least one reorder candidate.</summary>
    public bool HasCandidates
        => _candidates.Count > 0;

    private HashSet<string> TypeAliasNames
        => _typeAliasNames
            ??= _compilation
                .SyntaxTrees
                .SelectMany(
                    tree =>
                        tree
                            .GetRoot()
                            .DescendantNodes(
                                node =>
                                    node is CompilationUnitSyntax
                                        or BaseNamespaceDeclarationSyntax)
                            .OfType<UsingDirectiveSyntax>())
                .Select(
                    usingDirective =>
                        usingDirective
                            .Alias
                            ?.Name
                            .Identifier
                            .ValueText)
                .OfType<string>()
                .ToHashSet(
                    StringComparer.Ordinal);

    // The simple names of the types whose members can include a candidate: each type that
    // declares one, and each type of this compilation that inherits from a type so named
    // (reflection over a type's public members sees what it inherits). Computed once.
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
                    _candidateNames.DeclaringTypeNames,
                    StringComparer.Ordinal);

            Stack<INamespaceOrTypeSymbol> pending
                = new();

            pending
                .Push(
                    _compilation
                        .Assembly
                        .GlobalNamespace);

            while (pending.TryPop(out var container))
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
                        && InheritsFromTypeNamed(names, type))
                    {
                        names
                            .Add(
                                type.Name);
                    }
                }
            }

            return _typeNamesReachingCandidates = names;
        }
    }

    /// <summary>
    /// The references in code only this variant compiles that bind to nothing even here: by
    /// her ruling (#308) a name there never blocks, so each is reported if a family it could
    /// reach is reordered.
    /// </summary>
    public IReadOnlyList<UnboundReference> UnboundReferences
        => _unboundReferences;

    /// <summary>
    /// Runs both phases for one compilation — Phase 1 candidate collection, then the
    /// safety gate — and returns the finished plan. Used by the single-compilation
    /// fallback and the planner unit tests. The whole-workspace builder instead drives
    /// <see cref="CollectCandidates()"/> and <see cref="CompletePlan"/> separately
    /// across a barrier so it can skip every gate when the whole set has no candidate.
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

    // --- Phase 1 (workspace step 1): candidate collection across this compilation ------
    /// <summary>
    /// Collects every reorder candidate declared in this compilation. Cheap relative to
    /// the gate: it binds declarations only, not every reference. The whole-workspace
    /// builder runs this for every compilation first, then decides — from whether ANY
    /// compilation produced a candidate — whether to pay for the safety gate at all.
    /// </summary>
    public void CollectCandidates()
    {
        foreach (SyntaxTree tree in _compilation
                .SyntaxTrees)
        {
            CollectCandidatesIn(
                tree);
        }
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
            // Syntax-first arity filter: a declaration with fewer than two parameters can
            // never be a candidate (ConsiderMethodLike's first symbol test), and its
            // declared parameter list maps 1:1 onto the symbol's — so the sub-2 majority
            // of methods skips the GetDeclaredSymbol bind, the collection phase's
            // dominant cost, with an identical verdict.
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

    // The declared parameter count of a method-like declaration — identical to the
    // declared symbol's Parameters.Length for every shape ConsiderMethodLike accepts
    // (an extension method's `this` parameter is declared; a destructor declares an
    // empty list).
    private static int DeclaredParameterCount(
        SyntaxNode declaration)
        => declaration switch
        {
            BaseMethodDeclarationSyntax baseMethodDeclaration =>
                baseMethodDeclaration
                    .ParameterList
                    .Parameters
                    .Count,
            LocalFunctionStatementSyntax localFunction =>
                localFunction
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

        if (IsPositionalContract(methodSymbol))
        {
            return;
        }

        if (HasPositionalDataAttribute(declaration))
        {
            // A data-driven test method ([Theory]/[InlineData] and the NUnit/MSTest
            // equivalents) binds its data rows to parameters BY POSITION. Those
            // attributes are not call sites this pass can rewrite, so reordering the
            // declaration would silently feed each literal to the wrong parameter.
            return;
        }

        if (OtherPartialHalfHasPositionalDataAttribute(methodSymbol))
        {
            // Partial-half attributes are MERGED in metadata: a data attribute on
            // the OTHER half makes this half just as positional a contract.
            return;
        }

        if (CouldImplementOrOverrideAnExternalMember(methodSymbol))
        {
            // The declaring type has an unresolved base type or interface, so this
            // method might override or implement a member in an assembly csf does
            // not reference. Reordering it standalone would desync that invisible
            // signature family — leave the whole type's methods alone.
            if (DiagMatches(methodSymbol))
            {
                Diag(
                    $"collect REJECT {methodSymbol
                        .Name}: could implement/override an external member");
            }

            return;
        }

        if (IsOverrideWithUnresolvedBase(methodSymbol))
        {
            // The `override` modifier is present but OverriddenMethod is null —
            // the family root is in metadata we cannot bind (a NuGet facade
            // shadowing a ref-pack DLL is the canonical case). Reordering the
            // override standalone desynchronises the invisible family.
            if (DiagMatches(methodSymbol))
            {
                Diag(
                    $"collect REJECT {methodSymbol
                        .Name}: override with unresolved base");
            }

            return;
        }

        var linkedFamilyRoots
            = ParameterReorder
                .LinkedFamilyRootsOf(
                    methodSymbol);

        if (linkedFamilyRoots.Count > 1)
        {
            // The method FUSES several signature families — one implicit
            // implementation satisfying same-signature members of two interfaces
            // (the private-codebase CustomerEmailSender shape, #272), or an override
            // that also implements an interface member its base does not. Fused
            // families can only reorder as ONE unit; the per-root plan cannot
            // express that, so block every linked family — locally via `_blocked`
            // and, via the unrewritable-reference keys, in whichever other
            // compilation owns a linked root.
            if (DiagMatches(methodSymbol))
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

        if (HandsArgumentsToAnInterpolatedStringHandler(methodSymbol)
            || linkedFamilyRoots
                .Any(
                    HandsArgumentsToAnInterpolatedStringHandler))
        {
            // C# requires each argument a handler reads to be written before the handler's
            // own (CS8950), so moving the handler's parameter ahead of one breaks every
            // positional call. A call binds the parameters of the member it names, so a mark
            // on any member of the family keeps the whole family.
            if (DiagMatches(methodSymbol))
            {
                Diag(
                    $"collect REJECT {methodSymbol
                        .Name}: hands arguments to an interpolated string handler");
            }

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
            // The family root lives in metadata — we cannot reorder a signature we
            // do not own, nor can we see all of its call sites.
            if (DiagMatches(methodSymbol))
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

        if (ParameterReorder.IsIdentity(permutation))
        {
            return;
        }

        if (ReorderCreatesOverloadCollision(iMethodSymbol, permutation))
        {
            // After applying the permutation, this method's signature would
            // match a sibling overload on the SAME type — CS0111. The reorder
            // is unsound; leave the family alone.
            if (DiagMatches(methodSymbol))
            {
                Diag(
                    $"collect REJECT {methodSymbol
                        .Name}: reorder creates overload collision");
            }

            return;
        }

        if (DiagMatches(methodSymbol))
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

    // A method whose positional order is a contract — an operator, a conversion, a
    // Deconstruct, a delegate Invoke, a program entry point, a native-interop boundary,
    // or a member the compiler calls by pattern — is never reordered.
    private static bool IsPositionalContract(
        IMethodSymbol method)
        => method
            .MethodKind is MethodKind.UserDefinedOperator
                or MethodKind.Conversion
                or MethodKind.BuiltinOperator
                or MethodKind.DelegateInvoke
            || method.Name == "Deconstruct"
            || method.Name == "Main" && method.IsStatic
            || IsNativeInteropContract(
                method)
            || IsCalledByLanguagePattern(
                method);

    // A method whose parameters cross the managed/native boundary is a positional
    // contract the OTHER SIDE never re-reads: an extern P/Invoke ([DllImport] —
    // IsExtern also catches [MethodImpl(InternalCall)]), a [LibraryImport]
    // source-generated partial, an [UnmanagedCallersOnly] native callback, or any
    // member of a COM-shaped type, whose vtable dispatch is positional. Reordering
    // one rewrites the declaration and every MANAGED caller consistently — it
    // compiles and shadow-verifies clean — but the native side still passes and
    // reads the OLD slot order, corrupting the ABI at runtime with no diagnostic.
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
                && HasInteropAttribute(
                    TypeInteropAttributeNames,
                    containingType);

    // Attributes on a partial method's two halves are MERGED in metadata, and
    // [LibraryImport] in particular always sits on the user-written definition
    // half — check the other half so either half is recognized as interop.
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
                        attribute =>
                            attribute
                                .AttributeClass
                                ?.Name
                                == "InterpolatedStringHandlerAttribute");

    // True when the other half of a partial method carries a data-driven-test
    // attribute. Attributes on the two halves are merged in metadata, so an
    // [InlineData] on the implementation half binds rows positionally to the
    // definition half's parameters just the same.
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
            .Select(syntaxReference => syntaxReference.GetSyntax())
            .Any(
                HasPositionalDataAttribute);
    }

    // True when the declaration carries any data-driven-test attribute. Matches by
    // attribute simple name, tolerating the optional `Attribute` suffix and any
    // namespace qualification (`Theory`, `Xunit.TheoryAttribute`, … all match).
    private static bool HasPositionalDataAttribute(
        SyntaxNode declaration)
        => AttributeListsOf(
            declaration)
            .SelectMany(attributeList => attributeList.Attributes)
            .Any(
                attribute =>
                    PositionalDataAttributeNames
                        .Contains(
                            SimpleAttributeName(
                                attribute)));

    private static SyntaxList<AttributeListSyntax> AttributeListsOf(
        SyntaxNode declaration)
        => declaration switch
        {
            BaseMethodDeclarationSyntax baseMethodDeclaration =>
                baseMethodDeclaration
                    .AttributeLists,
            LocalFunctionStatementSyntax localFunctionStatement =>
                localFunctionStatement
                    .AttributeLists,
            _ => default,
        };

    // The trailing simple identifier of an attribute's name, with the optional
    // `Attribute` suffix stripped: `Xunit.TheoryAttribute` -> `Theory`.
    private static string SimpleAttributeName(
        AttributeSyntax attribute)
    {
        var name
            = attribute
                .Name switch
            {
                QualifiedNameSyntax qualifiedName =>
                    qualifiedName
                        .Right
                        .Identifier
                        .ValueText,
                SimpleNameSyntax simpleName =>
                    simpleName
                        .Identifier
                        .ValueText,
                _ =>
                    attribute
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

    // True when the method could be an override or interface implementation of a
    // member csf cannot see — its declaring type has an unresolved base type or
    // interface (a type from an unreferenced assembly). Constructors and local
    // functions are never inherited, so only ordinary and explicit-interface
    // methods are at risk.
    private static bool CouldImplementOrOverrideAnExternalMember(
        IMethodSymbol method)
        => method
            .MethodKind is MethodKind.Ordinary
                or MethodKind.ExplicitInterfaceImplementation
            && !ParameterReorder
                .InheritanceIsResolved(
                    method.ContainingType);

    // True when the method is syntactically marked `override` but Roslyn cannot
    // bind its base — OverriddenMethod is null. This happens when a duplicate-
    // assembly-name conflict (e.g. a netstandard facade colliding with the
    // ref-pack) corrupts metadata resolution.
    private static bool IsOverrideWithUnresolvedBase(
        IMethodSymbol method)
        => method
            .IsOverride
            && method
                .OverriddenMethod is null;

    // True when applying `permutation` to `method`'s parameters would produce a
    // signature that matches another overload of the same name on the same
    // type OR on an inherited one. A same-type match would produce CS0111
    // "already defines a member with the same parameter types" — two
    // AssertMap(A, B) and AssertMap(B, A) overloads on a TestHelper partial
    // class are the canonical case: their alphabetical reorders both collapse
    // to AssertMap(A, B). An INHERITED match is worse: it compiles with at most
    // a CS0108 hiding warning, and every existing call site that bound the base
    // method silently rebinds to the reordered one (#276).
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

        foreach (var scope in SelfAndInheritedScopes(iNamedTypeSymbol))
        {
            foreach (ISymbol member in scope
                    .GetMembers(
                        method.Name))
            {
                if (member is not IMethodSymbol sibling
                    || SymbolEqualityComparer
                        .Default
                        .Equals(
                            sibling.OriginalDefinition,
                            method.OriginalDefinition))
                {
                    continue;
                }

                if (HasSameParameterTypes(reorderedTypes, sibling))
                {
                    return true;
                }

                if (ReorderCausesAmbiguityWith(reorderedTypes, sibling))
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

    // The type itself plus every scope its members can hide: the base-class
    // chain, and for an interface its full inherited-interface closure. Only
    // the FAMILY ROOT's containing type ever reaches this walk (overrides
    // reorder through their root), so same-family members never show up here
    // as false collisions — the root's ancestors are, by definition of a root,
    // outside the family.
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
                sibling.Parameters[index].Type))
            {
                return false;
            }
        }

        return true;
    }

    // Detects subtle ambiguities the same-type-exactly check misses: an
    // existing call to a `null` first arg + array second arg becomes
    // ambiguous when reorder makes the method's first param a subtype of a
    // sibling's first param (because `null` fits both, and the array fits
    // both the sibling's `object` second param AND its `params T[]` second
    // param via the "pass array directly" rule).
    //
    // Conservative shape match: BLOCK when the reordered method's params are
    // pairwise applicable against the sibling (every reordered position has
    // a type that's a subtype of the sibling's corresponding param, OR a
    // params expansion covers it). This catches the canonical params-
    // overload ambiguity that surfaced in ApiControllerBase.IsAuthorizedAsync
    // (`(AuthorizationPolicy, object)` reorder ambiguous with sibling
    // `(object, params IAuthorizationRequirement[])`) and any structurally
    // similar shape across the corpus.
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

        // For the ambiguity shape we care about, the sibling either has the
        // same arity OR ends in a `params` array that can absorb extras.
        if (sibling.Parameters.Length != reorderedTypes.Length
            && !siblingIsParams)
        {
            return false;
        }

        // CS0121 ambiguity arises when overload resolution finds both candidates
        // applicable AND neither is uniformly "better." Two overloads with all
        // shared types but one strictly more specific (e.g. (string) vs
        // (object)) AREN'T ambiguous — the more specific one wins via
        // better-conversion rule.
        //
        // Ambiguity requires MIXED better-conversion: M_new is more specific at
        // some position AND S is more specific at SOME OTHER position. That's
        // the canonical IsAuthorizedAsync shape: M_new wins pos 0
        // ((AuthorizationPolicy < object)) but S wins pos 1
        // ((IAuthorizationRequirement < object) via params element). At no
        // single call site can Roslyn pick a winner, so it raises CS0121.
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

            if (IsStrictlyMoreSpecific(iTypeSymbol, reorderedTypes[index]))
            {
                anyMnewStrictlyBetter
                    = true;
            }
            else if (IsStrictlyMoreSpecific(reorderedTypes[index], iTypeSymbol))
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
            || !siblingIsParams && index < sibling.Parameters.Length)
        {
            return sibling
                .Parameters[index]
                .Type;
        }

        if (!siblingIsParams)
        {
            return null;
        }

        // Reorder is at/past the sibling's params position. The sibling
        // accepts either the params-array-as-single-arg OR each remaining
        // arg as a params element. Treat the params element type as the
        // expected type for ambiguity-check purposes (either form fits when
        // the reorder's type is convertible to either the element type or
        // the array type).
        if (sibling
                .Parameters[^1]
                .Type is not IArrayTypeSymbol arrayType)
        {
            return null;
        }

        return arrayType
            .ElementType;
    }

    // True when a SHARED concrete type could satisfy BOTH `a` and `b` at the
    // same parameter position — i.e. some caller-supplied arg of that type
    // would be applicable to overloads with either signature. This is the
    // overload-ambiguity question, not the directional "is X assignable to Y"
    // question. Shared type exists iff:
    //   • types are identical (trivially shared)
    //   • either is `object` (any reference fits)
    //   • one is base / interface of the other (the more derived type is
    //     shared — fits both via identity and via implicit upcast)
    // The check is symmetric: the canonical bug shape (reordering to
    // (AuthorizationPolicy, object) when a sibling is
    // (object, params IAuthorizationRequirement[])) requires recognizing
    // that pos 0 (AuthorizationPolicy, object) share a concrete
    // AuthorizationPolicy via the symmetric subtype check.
    private static bool IsImplicitlyConvertibleOrBaseType(
        ITypeSymbol a,
        ITypeSymbol b)
    {
        if (TypesIdenticalUnderTypeParameterPositions(a, b))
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

    // True when `candidate` is strictly more specific than `baseline` for the
    // purposes of C# better-conversion: `candidate` is a proper subtype
    // (subclass or interface implementation) of `baseline`, OR `baseline` is
    // `object` and `candidate` isn't.
    private static bool IsStrictlyMoreSpecific(
        ITypeSymbol baseline,
        ITypeSymbol candidate)
    {
        if (TypesIdenticalUnderTypeParameterPositions(candidate, baseline))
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

    // True when `parent` appears anywhere in `child`'s base-class chain or
    // implemented-interface set — the directional half of the symmetric
    // shared-type check.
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
            if (SymbolEqualityComparer.Default.Equals(baseType, parent))
            {
                return true;
            }
        }

        foreach (var iInterface in child
                .AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(iInterface, parent))
            {
                return true;
            }
        }

        return false;
    }

    // Detects the OVERLOADED-with-optionals ambiguity the type-only checks miss:
    // reordering `method` can give it a leading run of parameter types IDENTICAL
    // to a sibling overload's, so a call passing exactly that many positional
    // arguments binds to BOTH and the compiler raises CS0121. This is csf's own
    // DaemonServer two-constructor shape — reordering the 12-param public ctor
    // floats `string identity` up next to `string globalSocketPath`, giving it a
    // (Func, string, string) prefix shared with the 7-param internal ctor, so
    // `new DaemonServer(delegate, path, root)` becomes ambiguous.
    //
    // The ambiguity is declaration-side: it does NOT depend on where the call
    // sites live, so this catches the CROSS-PROJECT case (declaration in one
    // project, callers in another) that a per-compilation shadow-verify cannot
    // see. It is gated to reorders that INTRODUCE the ambiguity (the original
    // order was not already prefix-ambiguous with the sibling) so a safe reorder
    // is never suppressed.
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
            sibling.Parameters))
        {
            return false;
        }

        // The reorder is the culprit only if the original order was NOT already
        // ambiguous with this sibling — otherwise the input never compiled and
        // the reorder changes nothing about that.
        return !PrefixAmbiguous(
            method.Parameters,
            sibling.Parameters);
    }

    // The reordered parameter symbols of `method` in new-index order, so callers
    // can read each reordered position's TYPE and OPTIONALITY (the type-only
    // PermutedParameterTypes drops optionality, which the prefix-ambiguity check
    // needs).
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

    // True when a call passing some number k of positional arguments would be
    // applicable to BOTH parameter lists AND the compiler could not prefer one,
    // making it ambiguous (CS0121). Sufficient conditions for that k:
    //   • k ≥ the required-parameter count of EACH list (a k-arg call is valid),
    //   • k < the total count of EACH list (so BOTH lists substitute at least one
    //     defaulted optional — neither wins the "fewer omitted optionals"
    //     tie-break, which only applies when one side needs zero defaults),
    //   • the first k parameter types are pairwise identical (the k arguments
    //     bind the same way in both).
    private static bool PrefixAmbiguous(
        IReadOnlyList<IParameterSymbol> first,
        IReadOnlyList<IParameterSymbol> second)
    {
        // A trailing params array makes arity open-ended; the type-only
        // ReorderCausesAmbiguityWith already handles params siblings, so skip
        // them here to avoid double-reasoning about expansion.
        if (HasParamsTail(first)
            || HasParamsTail(second))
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
            if (FirstTypesIdentical(argCount, first, second))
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

    // The count of leading non-optional parameters — the fewest positional
    // arguments a caller must pass.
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
                first[index].Type,
                second[index].Type))
            {
                return false;
            }
        }

        return true;
    }

    // Type identity for cross-overload signature comparison. Two distinct
    // generic methods declare DIFFERENT type-parameter symbols, so a
    // symbol-identity comparison treats `M<T>(T)` and a sibling `M<T>(T)` as
    // unrelated — exactly the CS0111 / CS0121 shapes these guards exist to
    // block (#252). The compiler compares such signatures by type-parameter
    // POSITION; mirror that here: method type parameters are identical iff
    // their ordinals agree, recursing through constructed generics and arrays
    // so `List<T>` and `T[]` positions match too. Cross-arity ordinal matches
    // over-approximate identity, which can only over-block — never corrupt.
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

        if (first is INamedTypeSymbol { IsGenericType: true } firstNamed
            && second is INamedTypeSymbol { IsGenericType: true } secondNamed)
        {
            return SymbolEqualityComparer
                .Default
                .Equals(
                    firstNamed.OriginalDefinition,
                    secondNamed.OriginalDefinition)
                && firstNamed
                    .TypeArguments
                    .Length
                    == secondNamed
                        .TypeArguments
                        .Length
                && firstNamed
                    .TypeArguments
                    .Zip(
                        secondNamed.TypeArguments)
                    .All(
                        pair =>
                            TypesIdenticalUnderTypeParameterPositions(
                                pair.First,
                                pair.Second));
        }

        if (first is IArrayTypeSymbol firstArray
            && second is IArrayTypeSymbol secondArray)
        {
            return firstArray.Rank == secondArray.Rank
                && TypesIdenticalUnderTypeParameterPositions(
                    firstArray.ElementType,
                    secondArray.ElementType);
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
        // Syntax-first arity filter, mirroring ConsiderDeclaration: a single-parameter
        // indexer (the overwhelmingly common `this[int]` shape) can never be a
        // candidate, and the bracketed parameter list maps 1:1 onto the symbol's — so
        // it skips the GetDeclaredSymbol bind with an identical verdict.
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
                indexerSymbol.ContainingType))
        {
            // The declaring type has an unresolved base or interface — this indexer
            // might override or implement an external one csf cannot see.
            return;
        }

        if (indexerSymbol.ContainingType is { } indexerOwner
            && HasInteropAttribute(TypeInteropAttributeNames, indexerOwner))
        {
            // A COM-shaped type's indexer dispatches positionally through the
            // native vtable — same positional contract as its methods.
            return;
        }

        // Reorder via the indexer's get/set accessor method symbol so an interface or
        // override indexer family stays signature-consistent through the family root.
        // A partial indexer's halves are distinct symbols; route through the
        // DEFINITION part's accessor so both halves share one root and permutation.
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
            // The indexer fuses several signature families (it implements
            // same-signature indexers of two interfaces) — block them all, same
            // as the method-fusion case above.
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

        if (HandsArgumentsToAnInterpolatedStringHandler(indexerSymbol)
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

        if (ParameterReorder.IsIdentity(permutation))
        {
            return;
        }

        _candidates[indexerSymbol.OriginalDefinition]
            = permutation;

        // The indexer family's root is the root accessor's owning indexer.
        _familyRootOf[indexerSymbol.OriginalDefinition]
            = ParameterReorder
                .IndexerFamilyRootOf(
                    indexerSymbol)
                .OriginalDefinition;
    }

    private static bool HasInteropAttribute(
        HashSet<string> names,
        ISymbol symbol)
        => symbol
            .GetAttributes()
            .Any(
                attributeData =>
                    attributeData
                        .AttributeClass
                        ?.Name is { } name
                    && names
                        .Contains(
                            name));

    // Blocks every family a fused method links, so no linked family reorders
    // half-consistently. `_blocked` drops the families this compilation owns; the
    // unrewritable-reference keys carry the block to whichever other compilation
    // owns a linked root (the fusion is only visible from the implementing
    // class's compilation).
    private void BlockFamilies(
        IReadOnlyList<ISymbol> linkedFamilyRoots)
    {
        foreach (var familyRoot in linkedFamilyRoots)
        {
            _blocked
                .Add(
                    familyRoot.OriginalDefinition);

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
                IMethodSymbol method =>
                    method
                        .Parameters,
                IPropertySymbol indexer =>
                    indexer
                        .Parameters,
                _ => [],
            };

        return parameters
            .Any(
                parameter =>
                    parameter
                        .GetAttributes()
                        .Any(
                            attribute =>
                                attribute
                                    .AttributeClass
                                    ?.Name
                                    == "InterpolatedStringHandlerArgumentAttribute"));
    }

    // --- Phase 2 (workspace step 2): safety gate + plan finalisation -------------------
    /// <summary>
    /// Completes the plan after <see cref="CollectCandidates()"/>. <paramref name="runGate"/>
    /// is the WHOLE-WORKSPACE decision "some compilation has a candidate": the safety gate
    /// only ever blocks candidates (locally via <c>_blocked</c>, cross-(project, TFM) via
    /// <see cref="ReorderPlan.UnrewritableReferenceFamilyKeys"/>), so when the entire set has
    /// zero candidates there is nothing any gate could block and the plan is provably empty —
    /// we skip every gate walk (the dominant cost; it binds every reference). When some
    /// compilation has a candidate, every compilation runs its gate, including ones with no
    /// local candidate (their references can cross-block a candidate owned elsewhere).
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
            // No source candidates here. The gate still has to walk WHEN the workspace
            // has a candidate elsewhere: a file in this compilation may reference that
            // candidate in an unrewritable shape, and the intersection builder cross-
            // references those against the universal candidate set. The half-included
            // pass must run too: a member declared HERE but excluded per-member (a
            // [Theory] override of a virtual root owned by another project) blocks its
            // family via the same cross-compilation keys — the owning compilation
            // cannot see this member at all. When the whole set has no candidate
            // (runGate is false) there is nothing to cross-block, so skip everything.
            if (runGate)
            {
                BlockHalfIncludedFamilies();

                foreach (SyntaxTree tree in _compilation
                        .SyntaxTrees)
                {
                    if (TreeSkippedByTextPrefilter(tree))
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
            if (TreeSkippedByTextPrefilter(tree))
            {
                continue;
            }

            ApplySafetyGate(
                tree);
        }

        // A reference that binds to nothing blocks by name (#307), as does a `typeof` or a
        // type argument that binds to nothing: it records the keys of every candidate it could
        // reach, and WholeSetReorderPlanBuilder drops a recorded family only where another
        // compilation owns it. A family this compilation owns drops here, or its declaration is
        // reordered next to a call in its own project that passes the old order once it binds.
        foreach (ISymbol member in _candidates
                .Keys)
        {
            if (_unrewritableReferenceFamilyKeys.Contains(FamilyKey.Of(member)))
            {
                _blocked
                    .Add(
                        _familyRootOf[member]);
            }
        }

        // Drop every candidate whose signature family had any member blocked —
        // the family reorders atomically or not at all.
        var blockedMembers
            = _candidates
                .Keys
                .Where(member => _blocked.Contains(_familyRootOf[member]))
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

    // Every considered family's key — including families the gate later blocks.
    // `_familyRootOf` is never pruned, so it still names every candidate's root.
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

    // --- Phase 1.5: family completeness ------------------------------------------------
    // Scans every in-source method in the compilation. For each method whose
    // family root matches a candidate's family root but which is NOT itself a
    // candidate, the family was silently half-included (a per-member filter
    // rejected the impl while accepting the interface, or vice versa). Block
    // the family root; the existing post-gate sweep then drops every candidate
    // in the family. Without this pass, an interface declaration can reorder
    // alphabetically while its implicit class implementation does not — the
    // impl no longer satisfies the interface and the build breaks.
    private void BlockHalfIncludedFamilies()
    {
        // NO empty-`_familyRootOf` early-out, deliberately: this pass does DOUBLE duty.
        // Besides blocking LOCALLY half-included families (which needs a local candidate
        // root), BlockCandidateFamiliesLinkedTo ALWAYS records each linked root's family
        // key into the unrewritable-reference set — the cross-project half-excluded-family
        // hole: a compilation with ZERO local candidates can still declare a per-member-
        // excluded member of a family the OWNING compilation wants to reorder, and that
        // exclusion must cross-block the family there. Skipping the walk for candidate-less
        // compilations (tried as a perf cut) silently dropped those keys.
        HashSet<ISymbol> candidateFamilyRoots
            = new(
                _familyRootOf.Values,
                SymbolEqualityComparer.Default);

        foreach (var namedTypeSymbol in InSourceNamedTypes())
        {
            foreach (var iMethodSymbol in namedTypeSymbol
                    .GetMembers()
                    .OfType<IMethodSymbol>())
            {
                if (_candidates.ContainsKey(iMethodSymbol.OriginalDefinition))
                {
                    continue;
                }

                BlockCandidateFamiliesLinkedTo(
                    candidateFamilyRoots,
                    iMethodSymbol);
            }
        }
    }

    // Every named type DECLARED IN THIS COMPILATION, walked top-down through
    // nested types. This must be the source assembly's own namespace, NOT the
    // compilation's merged one: with in-set CompilationReferences a referenced
    // project's types also pass the in-source test, and scanning them here
    // would treat a family root that is a CANDIDATE in its own compilation as
    // a half-included non-candidate — blocking (and, via the cross-compilation
    // keys, dropping) every cross-project family. Each declaration is scanned
    // by its declaring compilation, so no genuine half-inclusion is missed.
    private IEnumerable<INamedTypeSymbol> InSourceNamedTypes()
        => InSourceNamedTypesUnder(_compilation.Assembly.GlobalNamespace);

    private static IEnumerable<INamedTypeSymbol> InSourceNamedTypesUnder(
        INamespaceOrTypeSymbol container)
    {
        foreach (var namedTypeSymbol in container
                .GetTypeMembers())
        {
            if (ParameterReorder.IsInSource(namedTypeSymbol))
            {
                yield return namedTypeSymbol;
            }

            foreach (var nestedType in InSourceNamedTypesUnder(namedTypeSymbol))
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

    // A non-candidate method whose family root is a candidate's root half-includes
    // that family; a FUSED method (one linking several roots — e.g. a data-driven
    // test method implementing two interfaces, which the per-member filters
    // rejected before the fusion check ran) half-includes EVERY candidate family
    // it links. Block each such root locally, and ALWAYS record its family key in
    // the unrewritable-reference set: the root may be owned by a DIFFERENT
    // compilation that cannot see this member — a per-member exclusion here must
    // still block the family there (the cross-project half-excluded-family hole).
    private void BlockCandidateFamiliesLinkedTo(
        HashSet<ISymbol> candidateFamilyRoots,
        IMethodSymbol method)
    {
        if (method.Parameters.Length < 2)
        {
            // A signature family is arity-consistent: a sub-reorderable member
            // cannot belong to any reorderable candidate family.
            return;
        }

        if (IsAccessorOfACandidateIndexer(method))
        {
            // The indexer DECLARATION is the candidate; its accessors never appear
            // in `_candidates`, so without this skip a candidate indexer would
            // half-include (and block) its own family through its accessors.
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
            // Accessor roots live in method space; indexer families are keyed on
            // the OWNING INDEXER property — same mapping as the fusion path.
            var rootDefinition
                = OwningIndexerOrSelf(
                    familyRoot);

            if (DiagMatches(rootDefinition)
                || DiagMatches(method))
            {
                Diag(
                    $"half-included: non-candidate {method
                        .Name} links root {rootDefinition
                        .Name}; locally-blocked={candidateFamilyRoots
                        .Contains(
                            rootDefinition)}");
            }

            if (candidateFamilyRoots.Contains(rootDefinition))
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

    // True when `method` is a get/set accessor of an indexer that is itself a
    // reorder candidate in this compilation.
    private bool IsAccessorOfACandidateIndexer(
        IMethodSymbol method)
        => method
            .AssociatedSymbol is IPropertySymbol
        {
            IsIndexer: true
        } owningIndexer
            && _candidates
                .ContainsKey(
                    owningIndexer.OriginalDefinition);

    // --- Phase 2: safety gate ----------------------------------------------------------
    // True when the gate can prove — from source TEXT alone — that this tree references
    // no candidate, so its per-node walk (and per-tree GetSemanticModel) is skipped
    // entirely. Sound only under ReorderCandidateNames.TreeTextPrefilterNames's
    // conditions: every candidate is a NAMED method, and every bindable reference shape
    // to a named method (invocation callee, bare method group, nameof) carries the name
    // as an identifier token, whose text necessarily appears in the source. Nameless
    // reference shapes (collection-initializer Add, element access, target-typed new)
    // disable the prefilter via a null name list. A tree whose text is not readily
    // available is walked as before — on the loader's string-backed trees TryGetText
    // always succeeds, so that branch is a defensive no-op.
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

        // String-backed trees (the loader parses from ReadAllText strings) return the
        // retained string without copying.
        var text
            = sourceText
                .ToString();

        foreach (var name in prefilterNames)
        {
            if (text.Contains(name, StringComparison.Ordinal))
            {
                return false;
            }
        }

        // A `typeof` or a type argument names the TYPE that declares a candidate, not the
        // candidate (see InspectTypeOf and InspectReflectedTypeArguments), so a tree that
        // holds one, or an alias that may stand for such a type, is walked.
        foreach (var name in TypeNamesReachingCandidates
                .Concat(
                    TypeAliasNames))
        {
            if (text.Contains(name, StringComparison.Ordinal))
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
        // § 4.15) or that mixes line endings (the per-file pipeline leaves it unchanged) is
        // never rewritten, so a reference in it that the rewriter would fix anywhere else
        // blocks too: nothing it declares or reaches may be reordered, or its declarations
        // would be left behind and its calls would bind to the wrong parameters. (Code that
        // is compiled nowhere, an inactive #if branch or a file that does not parse, cannot
        // be bound; WholeSetReorderPlanBuilder reads it by name, through UncompiledCode.)
        if (FormatSkipMarker
                .IsPresent(
                    tree)
            || IsGenerated(tree)
            || MixesLineEndings(tree))
        {
            BlockEverythingIn(
                semanticModel,
                tree);
        }
    }

    /// <summary>
    /// Inspects a node that could reference a candidate. A node that names a candidate
    /// but is NOT a call site this pass rewrites blocks that candidate. A <em>resolved</em>
    /// call site of any argument shape is rewritable (the rewriter converts arguments to
    /// named form where a positional permutation would not bind correctly), so only an
    /// UNresolved call — overload-resolution failure or dynamic dispatch — blocks.
    /// </summary>
    /// <remarks>
    /// Each case carries a <see cref="ReorderCandidateNames"/> pre-filter: a reference can
    /// only block a candidate by NAMING it, so a reference whose syntactic name matches no
    /// candidate is skipped WITHOUT binding (the dominant gate cost). The implicit-call
    /// shapes that carry no token — a collection-initializer <c>Add</c>, a target-typed
    /// <c>new(...)</c> — fall through to inspection, never to a silent skip.
    /// </remarks>
    private void InspectReference(
        SemanticModel model,
        SyntaxNode node)
    {
        switch (node)
        {
            case BaseObjectCreationExpressionSyntax objectCreation
                when CouldNameCandidateConstructor(objectCreation):
            {
                InspectObjectCreation(
                    model,
                    objectCreation);

                break;
            }
            case ElementAccessExpressionSyntax elementAccess
                when _candidateNames.HasIndexerCandidate:
            {
                InspectIndexerReference(
                    elementAccess,
                    model);

                break;
            }
            case ElementBindingExpressionSyntax elementBinding
                when _candidateNames.HasIndexerCandidate:
            {
                // `g?[1, "x"]` — the element access of a conditional-access chain
                // (#275 shape 2). Same implicit indexer reference as x[a, b].
                InspectIndexerReference(
                    elementBinding,
                    model);

                break;
            }
            case ImplicitElementAccessSyntax implicitElementAccess
                when _candidateNames.HasIndexerCandidate:
            {
                // `new T { [1, "x"] = 5 }` — an object-initializer indexer
                // assignment (#275 shape 3).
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
            case InitializerExpressionSyntax initializer
                when _candidateNames.HasAddCandidate:
            {
                InspectCollectionInitializerElements(
                    initializer,
                    model);

                break;
            }
            case InvocationExpressionSyntax invocation
                when CouldNameCandidateMethod(invocation.Expression):
            {
                InspectInvocation(
                    invocation,
                    model);

                break;
            }
            case TypeOfExpressionSyntax typeOf when TypeSimpleName(
                typeOf.Type) is { } typeName
                && (TypeNamesReachingCandidates
                    .Contains(
                        typeName)
                    || TypeAliasNames
                        .Contains(
                            typeName)):
            {
                InspectTypeOf(
                    model,
                    typeOf);

                break;
            }
            case TypeArgumentListSyntax typeArgumentList
                when NamesCandidateTypeOrAlias(typeArgumentList):
            {
                InspectReflectedTypeArguments(
                    model,
                    typeArgumentList);

                break;
            }
            case SimpleNameSyntax simpleName when _candidateNames
                .MatchesMethodName(
                    simpleName
                        .Identifier
                        .ValueText):
            {
                // SimpleNameSyntax covers both `Run` and `Run<string>` — a GENERIC
                // method group (`H.Run<string>` used as a delegate) references a
                // candidate just as unrewritably as a bare one (#275 shape 1).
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
        // A `new T(...)` that resolves cleanly to a constructor is a rewritable
        // call site, exactly like a resolved invocation. One that does not — an
        // unresolved type, or an argument whose type is from an unreferenced
        // assembly — blocks every constructor it could name: the gate must see
        // object-creation call sites, not just invocations, or a constructor's
        // declaration is reordered while this call site is left behind.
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
                    argumentList.Arguments,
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

    // A `mock[a, b]` element access binding a MULTI-PARAMETER indexer is a rewritable
    // call site — exactly like a resolved invocation or object creation — UNLESS a
    // positional CallInfo accessor nearby binds its slot ORDER (#285). An UNRESOLVED
    // element access names no candidate the gate can act on (element access carries no
    // name token), so it is left alone: the veto is block-only and only closes the
    // positional-accessor hazard, not general indexer resolution failures.
    //
    // The SYNTACTIC scan runs first, deliberately: `HasIndexerCandidate` alone cannot
    // rule out any individual element access (an indexer carries no name token to
    // pre-filter on, unlike #270's per-reference name gate), so every `a[i]` in a
    // workspace with even one multi-param indexer candidate would reach this method.
    // Binding `GetSymbolInfo` before checking for a nearby accessor would re-open the
    // exact per-reference-bind cost #270 removed for invocations/constructions. Since
    // this veto is block-only (round 4, #285), "no accessor nearby" and "accessor
    // nearby but unresolved" are the same outcome (approve) either way the checks are
    // ordered — so running the free syntactic scan first is behavior-identical and
    // skips the bind entirely on every element access that isn't near an accessor.
    // One gate for the three syntactic shapes that reference an indexer without
    // naming it: `x[a, b]`, the `?[a, b]` of a conditional-access chain, and the
    // `[a, b] = v` of an object initializer. All three are rewritable call sites
    // when resolved, so the only veto is the #285 positional-accessor scan.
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
                ElementAccessExpressionSyntax elementAccess =>
                    elementAccess
                        .ArgumentList
                        .Arguments,
                ElementBindingExpressionSyntax elementBinding =>
                    elementBinding
                        .ArgumentList
                        .Arguments,
                ImplicitElementAccessSyntax implicitElementAccess =>
                    implicitElementAccess
                        .ArgumentList
                        .Arguments,
                _ => default,
            };

        // Only two arguments or more can run in another order (BlockIfArgumentOrderChanges).
        if (!positionalAccessorNearby
            && arguments.Count < 2)
        {
            return;
        }

        var symbolInfo
            = model
                .GetSymbolInfo(
                    indexerReference);

        // Confirm an empty answer before trusting it (#300, unsafe direction): a
        // RESOLVED indexer is what the #285 veto and the argument-order veto block here,
        // so a transient concurrent-bind failure would skip the veto. Cheap — this only
        // runs when a positional accessor is nearby or two arguments could swap.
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
                        indexerReference.SyntaxTree);

            symbolInfo
                = model
                    .GetSymbolInfo(
                        indexerReference);
        }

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

        // The rewriter binds the arguments to the accessor's parameters
        // (CallSiteAndDeclarationRewriter.PermutationForIndexerReference).
        if (!((indexer.GetMethod ?? indexer.SetMethod) is { } accessor))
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

    // A C# collection initializer (`new T { x, y, z }` or `new T { { x, y, z } }`)
    // calls the target type's Add method POSITIONALLY for every element. The
    // rewriter does not (yet) rewrite initializer elements, so a candidate Add
    // whose parameters get reordered would mismatch the call. Block any candidate
    // Add reachable via a collection initializer here.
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

            // Confirm an empty answer before trusting it (#300, unsafe direction): a
            // RESOLVED initializer Add is what blocks here, so a transient concurrent-
            // bind failure would silently SKIP the block. A genuinely unresolvable
            // element stays empty across the retries and still blocks nothing.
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
                            expressionSyntax.SyntaxTree);

                symbolInfo
                    = model
                        .GetCollectionInitializerSymbolInfo(
                            expressionSyntax);
            }

            BlockIfCandidate(
                symbolInfo.Symbol);
        }
    }

    // True when this invocation's callee could name a candidate method. A callee with no
    // simple name (a delegate-returning expression invoked directly) names no candidate
    // method but is inspected anyway — binding then resolves it to a delegate Invoke and
    // the gate moves on.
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
        // A clean resolution to a method symbol is a rewritable call site — unless a
        // positional accessor nearby binds the call's slot ORDER itself (#285). An
        // unclean resolution (null symbol with candidates: overload-resolution failure,
        // dynamic dispatch) blocks any candidate the invoked expression could name.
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
            invocation.Expression);
    }

    // The callee and slot shift the rewriter reads the call with
    // (CallSiteAndDeclarationRewriter.VisitInvocationExpression): an extension-block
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
            method.ReducedFrom ?? method,
            method.MethodKind == MethodKind.ReducedExtension
                ? 1
                : 0,
            model,
            method);
    }

    // `typeof(T)` hands T to code that can call its members by reflection, which passes the
    // arguments in the order of the parameters: DotLiquid calls each method of a filter type
    // registered as `Filters = [typeof(T)]` with the template's arguments, and
    // Activator.CreateInstance(typeof(T), a, b) calls a constructor with (a, b). No call site
    // exists for the rewriter to fix, so every method, constructor and indexer T declares
    // keeps its parameter order. A `typeof` that binds to no type blocks by the name it
    // spells (through an alias, the alias's target), as a call that binds to nothing does
    // (#307).
    private void InspectTypeOf(
        SemanticModel model,
        TypeOfExpressionSyntax typeOf)
    {
        var symbolInfo
            = model
                .GetSymbolInfo(
                    typeOf.Type);

        // An empty answer is confirmed on fresh models before it is believed (#300), as at
        // the gate's other binds.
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
                        typeOf.SyntaxTree);

            symbolInfo
                = model
                    .GetSymbolInfo(
                        typeOf.Type);
        }

        var types
            = symbolInfo
                .CandidateSymbols
                .Prepend(
                    symbolInfo.Symbol)
                .OfType<INamedTypeSymbol>()
                .Where(type => type.TypeKind != TypeKind.Error)
                .ToList();

        foreach (var type in types)
        {
            BlockMembersReflectedOver(
                EveryMemberKind,
                type);
        }

        if (types.Count > 0
            || SpelledTypeName(model, typeOf.Type) is not { } typeName)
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

    // True when a type argument spells a type that declares or inherits a candidate, or an
    // alias (which may stand for one): only those can reach a candidate through reflection.
    private bool NamesCandidateTypeOrAlias(
        TypeArgumentListSyntax typeArgumentList)
    {
        foreach (var typeArgument in typeArgumentList
                .Arguments)
        {
            if (TypeSimpleName(typeArgument) is { } typeName
                && (TypeNamesReachingCandidates.Contains(typeName) || TypeAliasNames.Contains(typeName)))
            {
                return true;
            }
        }

        return false;
    }

    // A type argument handed to a type parameter marked [DynamicallyAccessedMembers] is a type
    // the generic reflects over: ASP.NET Core's UseMiddleware<T> finds T's Invoke or
    // InvokeAsync and requires an HttpContext as its first parameter, and a SignalR MapHub<T>
    // calls T's methods with the client's arguments in order. The attribute names the member
    // kinds reached (the framework marks its own generics so the trimmer keeps them), so the
    // methods, constructors or indexers it names keep their parameter order: nothing in the
    // source calls them for the rewriter to fix. A constructor reached by a
    // dependency-injection registration is filled by type, but csf cannot tell that consumer
    // from an activator that passes arguments by position, so the marked kind decides. A
    // generic that binds to nothing blocks every member of the types its arguments spell, as
    // a `typeof` that binds to nothing does.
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
            = model
                .GetSymbolInfo(
                    genericName);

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
                        typeArgumentList.SyntaxTree);

            symbolInfo
                = model
                    .GetSymbolInfo(
                        genericName);
        }

        var generics
            = symbolInfo
                .CandidateSymbols
                .Prepend(
                    symbolInfo.Symbol)
                .OfType<ISymbol>()
                .Where(
                    symbol =>
                        symbol is IMethodSymbol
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
                        (method.ReducedFrom ?? method)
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

    // The DynamicallyAccessedMemberTypes a type parameter is marked with, 0 when unmarked. A
    // library that targets an older framework declares its own copy of the attribute in the
    // same namespace, so the attribute is matched by name.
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
                && attribute.ConstructorArguments is [{ Value: int kinds }])
            {
                return kinds;
            }
        }

        return 0;
    }

    // Blocks the members of `type` that the marked kinds reach: its methods and indexers and
    // those it inherits (reflection over public members sees inherited ones), and its own
    // constructors. Only the parameterless constructor is reached by PublicParameterlessConstructor
    // alone, and it has nothing to reorder.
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
                    IMethodSymbol { MethodKind: MethodKind.Constructor } => constructors && SymbolEqualityComparer.Default.Equals(current, type.OriginalDefinition),
                    IMethodSymbol => methods,
                    IPropertySymbol { IsIndexer: true } => indexers,
                    _ => false,
                })
                {
                    BlockIfCandidate(
                        member);
                }
            }
        }
    }

    // The name of the type a type reference spells: through an alias, the alias's target,
    // resolved or not.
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

    /// <summary>
    /// A bare identifier that resolves to a candidate method but is NOT the callee of
    /// an enclosing invocation is a method-group / <c>nameof</c> / delegate-conversion
    /// use this pass cannot rewrite — it blocks the candidate.
    /// </summary>
    private void InspectBareName(
        SimpleNameSyntax identifier,
        SemanticModel model)
    {
        if (IsCalleeOfInvocation(identifier))
        {
            return;
        }

        if (IsAttributeName(identifier))
        {
            // An attribute name binds to the attribute's constructor; the attribute
            // itself is a rewritable call site handled by the rewriter — not a
            // method-group use, so it must not block the constructor.
            return;
        }

        BlockIfNamesCandidate(
            model,
            identifier);
    }

    // The identifier is the invoked expression (directly, or as the .Name of the
    // member-access that is invoked). Those are handled by InspectInvocation.
    private static bool IsCalleeOfInvocation(
        SimpleNameSyntax identifier)
    {
        SyntaxNode syntaxNode
            = identifier;

        if (identifier.Parent is MemberAccessExpressionSyntax memberAccess
            && memberAccess.Name == identifier)
        {
            syntaxNode
                = memberAccess;
        }

        return syntaxNode
            .Parent is InvocationExpressionSyntax invocation
            && invocation.Expression == syntaxNode;
    }

    // True when the identifier is (part of) the type name of an attribute — e.g.
    // `Mark` or `Mark` inside `Ns.Mark` in `[Mark(...)]` / `[Ns.Mark(...)]`.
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
            = model
                .GetSymbolInfo(
                    reference);

        // Confirm a TOTALLY empty answer before trusting it (#300, mirror direction of
        // InspectInvocation's retry): this path blocks based on what the reference
        // names, so an empty answer blocks NOTHING — a transient concurrent-bind
        // failure here would SKIP a block, the unsafe direction. Re-bind on fresh
        // models; a genuinely unbindable reference stays empty and still blocks
        // nothing, exactly as before.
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
                        reference.SyntaxTree);

            symbolInfo
                = model
                    .GetSymbolInfo(
                        reference);
        }

        BlockIfCandidate(
            symbolInfo.Symbol);

        foreach (ISymbol candidate in symbolInfo
                .CandidateSymbols)
        {
            BlockIfCandidate(
                candidate);
        }

        if (!(symbolInfo.Symbol is null
            && symbolInfo
                .CandidateSymbols
                .IsEmpty))
        {
            return;
        }

        // NAME-LEVEL block (#307): a reference that NAMES a candidate but
        // binds to a totally empty answer cannot block by symbol — in a
        // compilation with missing metadata references (the private preview ran
        // before its NuGet restore) every call to a candidate resolved to
        // nothing, blocked nothing, and the declaration reordered while the
        // callers stayed: 101 compile errors. An empty answer on a matching
        // name now blocks every family that name could reach. Correctness
        // over coverage — a genuinely-broken call site costs at most a
        // skipped reorder.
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
                    when CalleeSimpleName(expression) is { } calleeName =>
                        calleeName,
                ObjectCreationExpressionSyntax explicitCreation =>
                    TypeSimpleName(
                        explicitCreation.Type),
                _ => null,
            };

        if (simpleName is null)
        {
            // A nameless shape (target-typed new). Block EVERY constructor
            // family — the reference could construct any of them.
            BlockByName(
                reference,
                UnboundReferenceKind.TargetTypedNew,
                "new",
                _candidateNames.AllConstructorFamilyKeys);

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

    // The trailing simple name of an invocation's callee — `Foo` / `Foo<T>` from `Foo(…)`,
    // `x.Foo(…)`, `x?.Foo(…)`. Null for a callee that is not a (member-)named expression.
    private static string? CalleeSimpleName(
        ExpressionSyntax callee)
        => callee switch
        {
            SimpleNameSyntax simpleName =>
                simpleName
                    .Identifier
                    .ValueText,
            MemberAccessExpressionSyntax memberAccess =>
                memberAccess
                    .Name
                    .Identifier
                    .ValueText,
            MemberBindingExpressionSyntax memberBinding =>
                memberBinding
                    .Name
                    .Identifier
                    .ValueText,
            _ => null,
        };

    // A reference that binds to nothing blocks every family its name could reach (#307), in
    // live code. In code only this variant compiles it never blocks (#308): it is recorded,
    // and reported if one of those families is reordered. Elsewhere in a variant it is the
    // real compilations' to judge: a build that does not bind code every build compiles does
    // not build.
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
                    reference.SyntaxTree,
                    reference.SpanStart,
                    kind,
                    name,
                    familyKeys.ToList()));
    }

    private bool IsOnlyHere(
        SyntaxNode node)
        => _onlyHere is not null
            && _onlyHere
                .TryGetValue(
                    node.SyntaxTree,
                    out var spans)
            && spans
                .Any(span => span.Contains(node.Span));

    // --- Phase 2: positional-accessor veto (#285) ---------------------------------------
    // A cleanly-resolved candidate call site — invocation, object creation, or element
    // access — is rewritable and stays in the plan, UNLESS a positional CallInfo
    // accessor nearby binds its slot ORDER (#285), which vetoes the candidate. The one
    // decision shared by all three resolved call-site kinds; `resolvedSymbol` is the
    // bound target (a method, a constructor, or an indexer property).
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

    // True when the statement around `callSite` contains a positional-accessor
    // invocation (`x.ArgAt<T>(0)`-shaped) on a callback parameter. The scan is purely
    // SYNTACTIC and scoped to one statement, so a rewritable candidate call site
    // pays only a small tree walk on top of the resolution it already did — the
    // #270 name pre-filter guarantees only candidate-naming call sites get here.
    private static bool HasPositionalAccessorNearby(
        SyntaxNode callSite)
        => PositionalAccessorScopeOf(
            callSite)
            .DescendantNodes()
            .Any(
                IsPositionalAccessorOnCallbackParameter);

    // The subtree the veto scans: the statement (or initializer / expression-body
    // clause, for a call site outside any statement) enclosing the OUTERMOST
    // anonymous function around the call site. Walking past every enclosing lambda
    // covers three hazard shapes with one rule: the accessor in the call's own
    // argument list, the accessor in another statement of the same callback lambda,
    // and the accessor in a sibling lambda of the mock-setup expression the call is
    // chained into (`mock.M(…).Returns(x => …ArgAt…)` — only `mock.M(…)` names the
    // candidate). Two shapes are KNOWN RESIDUALS the one-statement syntactic scope
    // cannot reach without dataflow / interprocedural analysis (#285 round 2): a
    // split-statement setup (`var s = mock.M(a, b); s.Returns(ci => ci.ArgAt…);`) and
    // a helper-wrapped accessor (`Returns(ci => Helper(ci))` where `Helper` does the
    // positional read). Both are accepted; see the issue thread.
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

    // The call site itself, or the OUTERMOST anonymous function enclosing it — the
    // point from which the veto widens to a whole statement, so a callback body's
    // accessor is scanned alongside the setup call it is chained onto.
    private static SyntaxNode OutermostCallbackOrigin(
        SyntaxNode callSite)
        => callSite
            .Ancestors()
            .OfType<AnonymousFunctionExpressionSyntax>()
            .LastOrDefault()
            ?? callSite;

    // True for a positional-index READ of a mocked call's arguments off a callback
    // parameter: either an invocation of a positional-accessor METHOD
    // (`x.ArgAt<int>(0)`, FakeItEasy's `call.GetArgument<int>(0)`) or an ELEMENT
    // ACCESS on that parameter — directly, or one hop off it (`ci[0]`,
    // `mock[a, b]`, `call.Arguments[0]`, `ci.Args()[0]`) — the shape NSubstitute
    // and FakeItEasy use to expose positional CallInfo reads as an indexer rather
    // than a named method (#285 round 3).
    private static bool IsPositionalAccessorOnCallbackParameter(
        SyntaxNode node)
        => node switch
        {
            InvocationExpressionSyntax invocation =>
                IsPositionalAccessorInvocation(
                    invocation),
            ElementAccessExpressionSyntax elementAccess =>
                IsPositionalElementAccess(
                    elementAccess),
            _ => false,
        };

    // NSubstitute's `x.ArgAt<int>(0)` / FakeItEasy's `call.GetArgument<int>(0)` shape.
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
            memberAccess.Expression);
    }

    // An element access on a callback parameter directly (`ci[0]`, `mock[a, b]`),
    // or ONE HOP off it through a member access or a parameterless invocation
    // (`call.Arguments[0]`, `ci.Args()[0]`) — the two shapes NSubstitute and
    // FakeItEasy use (#285 round 3). Kept syntactic and bounded to one hop — no
    // unbounded chain walking — so a further-wrapped shape
    // (`ci.Args().ToArray()[0]`) is an accepted residual; see #285. Same class:
    // FakeItEasy's `call.Arguments.Get<T>(0)` — a method named Get, two receiver
    // hops off the callback param — is deliberately NOT vetoed (adding "Get" to
    // PositionalAccessorNames would over-block any `x.Get(0)`); and LINQ's
    // `.ElementAt(i)` on an args collection (`ci.Args().ElementAt(0)`) is a
    // further method call past the one-hop bound, not a plain element access.
    private static bool IsPositionalElementAccess(
        ElementAccessExpressionSyntax elementAccess)
    {
        var receiver
            = PositionalAccessorReceiver(
                elementAccess.Expression);

        if (IsCallbackParameterReceiver(receiver))
        {
            return true;
        }

        return OneHopReceiver(
            receiver) is { } oneHopReceiver
            && IsCallbackParameterReceiver(
                oneHopReceiver);
    }

    // True when the receiver — after unwrapping trivial parenthesization/casts — is
    // a bare identifier naming a parameter declared by any enclosing callback
    // container. NOT matched: a conditional-access receiver (`ci?.ArgAt…`,
    // `ci?[0]`) parses as a MemberBindingExpression / ElementBindingExpression
    // under a ConditionalAccessExpression rather than the shapes handled here —
    // an accepted residual, vanishingly rare on a CallInfo.
    private static bool IsCallbackParameterReceiver(
        ExpressionSyntax receiver)
        => receiver is IdentifierNameSyntax identifier
            && NamesAnEnclosingCallbackParameter(
                identifier);

    // True when the identifier matches a parameter declared by any enclosing callback
    // container — an anonymous function, a named method, or a local function. The
    // syntactic stand-in for "this is the callback's CallInfo parameter" (the veto
    // never binds symbols; it must stay cheap and must fire on the SHAPE, not on the
    // real mocking-library types).
    private static bool NamesAnEnclosingCallbackParameter(
        IdentifierNameSyntax identifier)
    {
        var name
            = identifier
                .Identifier
                .ValueText;

        return identifier
            .Ancestors()
            .Any(ancestor => DeclaresParameterNamed(name, ancestor));
    }

    // True when a callback container — an anonymous function, a named method, or a
    // local function — declares a parameter with this name. The three shapes a
    // forwarding callback can take; a named method or local function passed as the
    // callback (`Returns(Forward)`) reads the CallInfo off an ordinary method
    // parameter, so those must count too (#285 round 2, escape 2).
    private static bool DeclaresParameterNamed(
        string name,
        SyntaxNode node)
        => node switch
        {
            AnonymousFunctionExpressionSyntax anonymousFunction =>
                DeclaresParameterNamed(
                    anonymousFunction,
                    name),
            BaseMethodDeclarationSyntax baseMethodDeclaration =>
                DeclaresParameterNamed(
                    name,
                    baseMethodDeclaration.ParameterList),
            LocalFunctionStatementSyntax localFunction =>
                DeclaresParameterNamed(
                    name,
                    localFunction.ParameterList),
            _ => false,
        };

    private static bool DeclaresParameterNamed(
        AnonymousFunctionExpressionSyntax anonymousFunction,
        string name)
        => anonymousFunction switch
        {
            SimpleLambdaExpressionSyntax simpleLambda =>
                simpleLambda.Parameter.Identifier.ValueText == name,
            ParenthesizedLambdaExpressionSyntax parenthesizedLambda =>
                DeclaresParameterNamed(
                    name,
                    parenthesizedLambda.ParameterList),
            AnonymousMethodExpressionSyntax anonymousMethod =>
                DeclaresParameterNamed(
                    name,
                    anonymousMethod.ParameterList),
            _ => false,
        };

    private static bool DeclaresParameterNamed(
        string name,
        ParameterListSyntax? parameterList)
        => parameterList
            ?.Parameters
            .Any(
                parameter =>
                    parameter.Identifier.ValueText == name)
            ?? false;

    // The receiver one member-access or parameterless-invocation hop back —
    // `call` from `call.Arguments`, `ci` from `ci.Args()`. Null for any other
    // shape (the one-hop bound #285 round 3 stops at).
    private static ExpressionSyntax? OneHopReceiver(
        ExpressionSyntax expression)
        => expression switch
        {
            MemberAccessExpressionSyntax memberAccess =>
                PositionalAccessorReceiver(
                    memberAccess.Expression),
            InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax memberAccess
            } => PositionalAccessorReceiver(
                memberAccess.Expression),
            _ => null,
        };

    // The inner identifier of a positional-accessor receiver, unwrapping trivial
    // parenthesization and casts (`(ci)`, `((CallInfo)ci)`). Returns the receiver
    // itself for any other shape.
    private static ExpressionSyntax PositionalAccessorReceiver(
        ExpressionSyntax receiver)
        => receiver switch
        {
            ParenthesizedExpressionSyntax parenthesized =>
                PositionalAccessorReceiver(
                    parenthesized.Expression),
            CastExpressionSyntax cast => PositionalAccessorReceiver(
                cast.Expression),
            _ => receiver,
        };

    // --- Phase 2.5: argument-order veto ----------------------------------------------------
    // C# runs a call's arguments in the order they are written, named or not, and the
    // rewriter moves them to the slots ArgumentSlots gives. Where that runs two of them in the
    // other order and the order can matter (ArgumentEvaluationOrder), the rewritten call
    // computes something else: Area(reader.Next(), reader.Next()) passes width 1 and height 2
    // as written, and width 2 and height 1 once the parameters swap to (height, width). No
    // rewrite of the call keeps both its order and the new one, so it blocks the family it
    // calls, as an unrewritable reference does.
    private void BlockIfArgumentOrderChanges(
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        IMethodSymbol callee,
        int indexShift,
        SemanticModel model,
        ISymbol resolvedSymbol,
        Func<int[], int[]>? toCalleePermutation = null)
    {
        if (arguments.Count < 2
            || PermutationReaching(resolvedSymbol) is not { } permutation)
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

        if (_candidates.TryGetValue(target, out var candidatePermutation))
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
                    IMethodSymbol method =>
                        ParameterReorder
                            .FamilyRootOf(
                                method),
                    IPropertySymbol indexer when (indexer
                        .PartialDefinitionPart
                        ?? indexer) is var canonical
                        && (canonical
                            .GetMethod
                            ?? canonical
                                .SetMethod) is { } accessor =>
                        ParameterReorder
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

    // Blocks every candidate a skipped file declares or reaches: a method, constructor,
    // indexer or local function declared there (either half of a partial one); whatever
    // a name, object creation, constructor initializer, primary-constructor base call,
    // attribute or element access in it binds to, or might bind to; and the member a
    // doc-comment cref with a parameter list names (the call-site rewriter rewrites that
    // list in any other file). A collection-initializer Add needs nothing here: the gate
    // blocks it in every file. The gate's own name filters keep the walk to the nodes that
    // could name a candidate, and every bind is confirmed as the gate's are (#300).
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
                case BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or IndexerDeclarationSyntax:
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

                    // One half of a partial method or indexer blocks the family both halves
                    // share, so a half in a skipped file holds back the other half too.
                    BlockIfCandidate(
                        declaredSymbol);

                    break;
                }
                case BaseObjectCreationExpressionSyntax objectCreation
                    when CouldNameCandidateConstructor(objectCreation):
                {
                    BlockEach(
                        semanticModel =>
                            semanticModel
                                .GetSymbolInfo(
                                    objectCreation),
                        model);

                    break;
                }
                case ConstructorInitializerSyntax constructorInitializer:
                {
                    BlockEach(
                        semanticModel =>
                            semanticModel
                                .GetSymbolInfo(
                                    constructorInitializer),
                        model);

                    break;
                }
                case PrimaryConstructorBaseTypeSyntax primaryConstructorBaseType:
                {
                    BlockEach(
                        semanticModel =>
                            semanticModel
                                .GetSymbolInfo(
                                    primaryConstructorBaseType),
                        model);

                    break;
                }
                case AttributeSyntax attribute:
                {
                    BlockEach(
                        semanticModel => semanticModel.GetSymbolInfo(attribute),
                        model);

                    break;
                }
                case ElementAccessExpressionSyntax or ElementBindingExpressionSyntax or ImplicitElementAccessSyntax
                    when _candidateNames.HasIndexerCandidate:
                {
                    BlockEach(
                        semanticModel =>
                            semanticModel
                                .GetSymbolInfo(
                                    (ExpressionSyntax)node),
                        model);

                    break;
                }
                case SimpleNameSyntax simpleName when _candidateNames
                    .MatchesMethodName(
                        simpleName
                            .Identifier
                            .ValueText):
                {
                    BlockEach(
                        semanticModel =>
                            semanticModel
                                .GetSymbolInfo(
                                    simpleName),
                        model);

                    break;
                }
            }
        }

        foreach (var crefAttribute in root
                .DescendantNodes(
                    descendIntoTrivia: true)
                .OfType<XmlCrefAttributeSyntax>())
        {
            if (NamesAParameterList(crefAttribute.Cref))
            {
                BlockEach(
                    semanticModel =>
                        semanticModel
                            .GetSymbolInfo(
                                crefAttribute.Cref),
                    model);
            }
        }
    }

    // True when this `new …(…)` could construct a candidate constructor's type. A
    // target-typed `new(…)` names no type syntactically, so it can never be ruled out —
    // it is always inspected. A `using`-alias creation (`new Alias(…)` where the type's
    // own name differs) compares the alias's simple name, not the underlying type's, so it
    // is skipped — but that only diverges for an UNRESOLVABLE creation (a resolved one
    // never blocks; the gate returns early on a bound constructor), i.e. code that already
    // fails to compile and that the rewriter likewise leaves untouched. So no compiling
    // call site is ever wrongly left unblocked.
    private bool CouldNameCandidateConstructor(
        BaseObjectCreationExpressionSyntax objectCreation)
        => objectCreation is not ObjectCreationExpressionSyntax explicitCreation
            || TypeSimpleName(
                explicitCreation.Type) is not { } typeSimpleName
            || _candidateNames
                .MatchesConstructedTypeName(
                    typeSimpleName);

    // The trailing simple name of a type reference — `T` / `T<X>` from `T`, `N.T`, `N.T<X>`,
    // `global::N.T`. Null for an unusual type shape, which the caller treats as "inspect".
    private static string? TypeSimpleName(
        TypeSyntax type)
        => type switch
        {
            SimpleNameSyntax simpleName =>
                simpleName
                    .Identifier
                    .ValueText,
            QualifiedNameSyntax qualifiedName => TypeSimpleName(
                qualifiedName.Right),
            AliasQualifiedNameSyntax aliasQualifiedName => TypeSimpleName(
                aliasQualifiedName.Name),
            _ => null,
        };

    // Blocks what `bind` answers and every candidate it lists. An empty answer is
    // confirmed on fresh models before it is believed (#300, unsafe direction: it would
    // skip a block), as at the gate's own binds.
    private void BlockEach(
        Func<SemanticModel, SymbolInfo> bind,
        SemanticModel model)
    {
        var symbolInfo
            = bind(
                model);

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
            symbolInfo
                = bind(
                    _compilation
                        .GetSemanticModel(
                            model.SyntaxTree));
        }

        BlockIfCandidate(
            symbolInfo.Symbol);

        foreach (var candidateSymbol in symbolInfo
                .CandidateSymbols)
        {
            BlockIfCandidate(
                candidateSymbol);
        }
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

        if (DiagMatches(reorderTarget))
        {
            Diag(
                $"unrewritable-reference key for {reorderTarget
                    .Name} via {caller}; locally-blocked={_candidates
                    .ContainsKey(
                        reorderTarget)}");
        }

        // Always record the family key of the unrewritable reference; the
        // intersection builder uses it for cross-(project, TFM) gating against
        // candidates this compilation does not own. The plan keys a family by its
        // root (ConsideredFamilyKeys), so the root's key goes in too: a reference to an
        // override or an implementation names a member whose own key no plan holds,
        // and without the root's a method group of `Derived.M` in another project left
        // the family of `Base.M` to reorder.
        _unrewritableReferenceFamilyKeys
            .Add(
                FamilyKey
                    .Of(
                        reorderTarget));

        foreach (var familyRoot in FamilyRootsOf(reorderTarget))
        {
            _unrewritableReferenceFamilyKeys
                .Add(
                    FamilyKey
                        .Of(
                            familyRoot));
        }

        if (_candidates.ContainsKey(reorderTarget))
        {
            // Block the whole signature family, not just this member.
            _blocked
                .Add(
                    _familyRootOf[reorderTarget]);
        }
    }

    // The reorder-plan key for a referenced symbol, or null when the symbol is not a
    // reorderable member kind. A method keys on its own original definition (an indexer
    // ACCESSOR method keys on the owning indexer); an indexer referenced directly via
    // element access is already that owning property.
    private static ISymbol? ReorderTargetOf(
        ISymbol? symbol)
        => symbol switch
        {
            IMethodSymbol method => ReorderTargetOf(
                method),
            IPropertySymbol
            {
                IsIndexer: true
            } indexer =>
                indexer
                    .OriginalDefinition,
            _ => null,
        };

    // The reorder plan is keyed on a method's own original definition; an indexer's
    // accessor is keyed on the owning indexer property. ReducedFrom unwraps a reduced
    // extension method back to its declared form, and an extension-block implementation
    // maps back to the member it implements.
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

    // True when #300 diagnosis is on and this symbol's own or containing type's name
    // matches any filter substring. Ordinal, case-sensitive.
    private static bool DiagMatches(
        ISymbol? symbol)
        => symbol is not null
            && (DiagMatchesText(
                symbol.Name)
                || symbol
                    .ContainingType is { } containingType
                    && DiagMatchesText(
                        containingType.Name));

    private void Diag(
        string message)
        => Console
            .Error
            .WriteLine(
                $"[reorder-diag] {_compilation
                    .AssemblyName}: {message}");

    // The roots of the signature families a reorder target belongs to, as the plan keys
    // them: a method's linked roots, and for an indexer the indexer owning each root of
    // its accessor (the mapping BlockCandidateFamiliesLinkedTo and ConsiderIndexer use).
    private static IEnumerable<ISymbol> FamilyRootsOf(
        ISymbol reorderTarget)
        => reorderTarget switch
        {
            IMethodSymbol method =>
                ParameterReorder
                    .LinkedFamilyRootsOf(
                        method)
                    .Select(
                        OwningIndexerOrSelf),
            IPropertySymbol indexer
                when (indexer.PartialDefinitionPart ?? indexer) is var canonical
                    && (canonical
                        .GetMethod
                        ?? canonical
                            .SetMethod) is { } accessor =>
                    ParameterReorder
                        .LinkedFamilyRootsOf(
                            accessor)
                        .Select(
                            OwningIndexerOrSelf),
            _ => [],
        };

    // An indexer family is keyed on the accessor root's owning indexer property,
    // not the accessor method itself (matching ConsiderIndexer / IndexerFamilyRootOf).
    private static ISymbol OwningIndexerOrSelf(
        IMethodSymbol accessorRoot)
        => accessorRoot
            .AssociatedSymbol is IPropertySymbol owningIndexer
            ? owningIndexer
                .OriginalDefinition
            : accessorRoot
                .OriginalDefinition;

    // True when a cref names its member with a parameter list (`M(string, int)`), the
    // shape the call-site rewriter permutes; a list-less one (`M`) survives any reorder.
    // A member shape this does not know is taken to have one.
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
            ConversionOperatorMemberCrefSyntax conversionOperatorMemberCref =>
                conversionOperatorMemberCref
                    .Parameters is not null,
            _ => true,
        };

    // A family whose root only this variant compiles is not reordered yet (#308): its callers
    // may sit in another project's inactive code, which no variant of this project binds. Its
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
                reference =>
                    _onlyHere is not null
                    && _onlyHere
                        .TryGetValue(
                            reference.SyntaxTree,
                            out var spans)
                    && spans
                        .Any(span => span.Contains(reference.Span)));

    // The forward (member -> family key) and reverse (family key -> one
    // representative member) maps for surviving candidates, computed in one pass
    // after the gate has pruned `_candidates`. The reverse map lets the
    // per-(project, TFM) intersection look up a family's surviving permutation
    // in O(1).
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

            // Family members share the same key by definition; first wins, and any
            // one of them stands in for the family in the reverse lookup.
            memberByFamilyKey
                .TryAdd(
                    familyKey,
                    member);
        }

        return (
            familyKeyOf,
            memberByFamilyKey);
    }

    /// <summary>
    /// Adds this compilation's candidate names to <paramref name="candidateNames"/> — the
    /// whole-workspace pre-filter the safety gate uses to skip irrelevant references.
    /// </summary>
    public void ContributeCandidateNamesTo(
        ReorderCandidateNames candidateNames)
    {
        foreach (ISymbol candidate in _candidates
                .Keys)
        {
            candidateNames
                .Add(
                    candidate);
        }
    }

    /// <summary>True when #300 diagnosis is on and <paramref name="text"/> contains any filter substring.</summary>
    internal static bool DiagMatchesText(
        string text)
    {
        if (DiagFilter is not { } filters)
        {
            return false;
        }

        foreach (var filter in filters)
        {
            if (text.Contains(filter, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Forces every candidate's externally-visible signature — parameter types, return
    /// type, default values, constraint types — to materialize NOW, on the caller's single
    /// thread, before the parallel gate begins (#300).
    /// </summary>
    /// <remarks>
    /// Defense-in-depth for the parallel gate: candidate signatures are the shared
    /// symbols every referring compilation's call-site binds read concurrently, so
    /// publishing them from one thread removes that first-touch window. NOTE: this
    /// alone did NOT stop the measured private corpus plan flip — the racy first-touch that
    /// actually fired lived in the concurrent COLLECT phase (fixed by serializing it;
    /// see <see cref="WholeSetReorderPlanBuilder"/>) — but the window this closes is
    /// real and the walk is a few dozen property reads per candidate.
    /// </remarks>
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
                    method.Parameters);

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
                    property.Parameters);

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

            if (parameter.HasExplicitDefaultValue)
            {
                _
                    = parameter
                        .ExplicitDefaultValue;
            }
        }
    }

    // True when a base type of `type` has one of `names`.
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
            if (names.Contains(baseType.Name))
            {
                return true;
            }
        }

        return false;
    }
}
