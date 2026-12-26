using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Workspace;

/// <content>Which declarations are candidates, and with what permutation.</content>
internal sealed partial class ReorderPlanner
{
    // Methods the compiler calls by name from syntax that names no method (see
    // IsCalledByLanguagePattern): range and list-pattern slicing, the query-expression
    // operators, and an async method builder's await hooks.
    private static readonly HashSet<string> LanguagePatternMethodNames
        = new(StringComparer.Ordinal)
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
        = new(StringComparer.Ordinal)
        {
            "DllImportAttribute",
            "LibraryImportAttribute",
            "UnmanagedCallersOnlyAttribute",
        };

    // Test-data attributes bind their rows to the parameters by position, and an attribute
    // row is no call site the rewriter can permute.
    private static readonly HashSet<string> PositionalDataAttributeNames
        = new(StringComparer.Ordinal)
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
        = new(StringComparer.Ordinal)
        {
            "ComImportAttribute",
            "GeneratedComClassAttribute",
            "GeneratedComInterfaceAttribute",
        };

    /// <summary>
    /// Collects the reorder candidates this compilation declares. Binds declarations only,
    /// so it is cheap next to the gate, which binds every reference.
    /// </summary>
    public void CollectCandidates()
    {
        foreach (SyntaxTree tree in _compilation.SyntaxTrees)
        {
            CollectCandidatesIn(tree);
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
            = _compilation.GetSemanticModel(tree);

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
        if (node is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax)
        {
            // Tested on syntax before the GetDeclaredSymbol bind, the collection phase's
            // dominant cost: most methods have under two parameters.
            if (DeclaredParameterCount(node)
                < 2)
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
        if (model.GetDeclaredSymbol(
            declaration) is not IMethodSymbol methodSymbol)
        {
            return;
        }

        if (methodSymbol
            .Parameters
            .Length
            < 2)
        {
            return;
        }

        if (IsPositionalContract(methodSymbol))
        {
            return;
        }

        if (HasPositionalDataAttribute(declaration))
        {
            return;
        }

        if (OtherPartialHalfHasPositionalDataAttribute(methodSymbol))
        {
            return;
        }

        if (CouldImplementOrOverrideAnExternalMember(methodSymbol))
        {
            DiagReject(
                "could implement/override an external member",
                methodSymbol);

            return;
        }

        if (IsOverrideWithUnresolvedBase(methodSymbol))
        {
            DiagReject(
                "override with unresolved base",
                methodSymbol);

            return;
        }

        var linkedFamilyRoots
            = ParameterReorder.LinkedFamilyRootsOf(methodSymbol);

        if (linkedFamilyRoots.Count > 1)
        {
            // The method fuses several signature families (one implementation satisfies
            // same-signature members of two interfaces, or an override also implements an
            // interface member its base does not). Fused families could only reorder as one,
            // which the per-root plan cannot express.
            if (DiagMatches(methodSymbol))
            {
                Diag(
                    $"collect REJECT {methodSymbol.Name}: fuses {linkedFamilyRoots.Count} families (all blocked)");
            }

            BlockFamilies(linkedFamilyRoots);

            return;
        }

        if (HandsArgumentsToAnInterpolatedStringHandler(methodSymbol)
            || linkedFamilyRoots.Any(
                HandsArgumentsToAnInterpolatedStringHandler))
        {
            // C# requires each argument a handler reads to be written before the handler's
            // own (CS8950), so moving the handler's parameter ahead of one breaks every
            // positional call. A call binds the parameters of the member it names, so a mark
            // on any member of the family keeps the whole family.
            DiagReject(
                "hands arguments to an interpolated string handler",
                methodSymbol);

            BlockFamilies(linkedFamilyRoots);

            return;
        }

        var iMethodSymbol
            = linkedFamilyRoots[0];

        if (!ParameterReorder.IsInSource(iMethodSymbol))
        {
            if (DiagMatches(methodSymbol))
            {
                Diag(
                    $"collect REJECT {methodSymbol.Name}: family root {iMethodSymbol.Name} not in source");
            }

            return;
        }

        var permutation
            = ParameterReorder.PermutationOf(iMethodSymbol);

        if (ParameterReorder.IsIdentity(permutation))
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

        if (DiagMatches(methodSymbol))
        {
            Diag(
                $"collect ADD {methodSymbol.Name} root={iMethodSymbol.Name} perm=[{string
                    .Join(
                        ',',
                        permutation)}]");
        }

        _candidates[methodSymbol.OriginalDefinition]
            = permutation;

        _familyRootOf[methodSymbol.OriginalDefinition]
            = iMethodSymbol.OriginalDefinition;
    }

    private static bool IsPositionalContract(
        IMethodSymbol method)
        => method.MethodKind is MethodKind.UserDefinedOperator
        or MethodKind.Conversion
        or MethodKind.BuiltinOperator
        or MethodKind.DelegateInvoke
        || method.Name == "Deconstruct"
        || method.Name == "Main"
            && method.IsStatic
        || IsNativeInteropContract(method)
        || IsCalledByLanguagePattern(method);

    // A reorder across the native boundary compiles and verifies clean, and the native side
    // still reads the old slot order. IsExtern also catches [MethodImpl(InternalCall)].
    private static bool IsNativeInteropContract(
        IMethodSymbol method)
        => method.IsExtern
        || HasInteropAttribute(
            MethodInteropAttributeNames,
            method)
        || OtherPartialHalfHasMethodInteropAttribute(method)
        || method.ContainingType is { } containingType
            && IsComShapedType(containingType);

    // A partial method's halves share their attributes; [LibraryImport] in particular sits
    // on the definition half.
    private static bool OtherPartialHalfHasMethodInteropAttribute(
        IMethodSymbol method)
    {
        var otherHalf
            = method.PartialImplementationPart ?? method.PartialDefinitionPart;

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
        => LanguagePatternMethodNames.Contains(
            method
                .ExplicitInterfaceImplementations
                .FirstOrDefault()
                ?.Name
                ?? method.Name)
        || method.ContainingType is { } containingType
            && containingType
                .GetAttributes()
                .Any(
                    attribute => attribute.AttributeClass?.Name
                        == "InterpolatedStringHandlerAttribute");

    // A partial method's halves share their attributes.
    private static bool OtherPartialHalfHasPositionalDataAttribute(
        IMethodSymbol method)
    {
        var otherHalf
            = method.PartialImplementationPart ?? method.PartialDefinitionPart;

        if (otherHalf is null)
        {
            return false;
        }

        return otherHalf
            .DeclaringSyntaxReferences
            .Select(syntaxReference => syntaxReference.GetSyntax())
            .Any(HasPositionalDataAttribute);
    }

    private static bool HasPositionalDataAttribute(
        SyntaxNode declaration)
        => AttributeListsOf(declaration)
            .SelectMany(attributeList => attributeList.Attributes)
            .Any(
                attribute => PositionalDataAttributeNames.Contains(
                    SimpleAttributeName(attribute)));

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
            = attribute.Name switch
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
            && name.EndsWith(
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
        => method.MethodKind is MethodKind.Ordinary
        or MethodKind.ExplicitInterfaceImplementation
        && !ParameterReorder.InheritanceIsResolved(method.ContainingType);

    // A reason that interpolates detail stays behind its own DiagMatches test, so that the
    // string is only built when it will be written.
    private void DiagReject(
        string reason,
        ISymbol symbol)
    {
        if (DiagMatches(symbol))
        {
            Diag($"collect REJECT {symbol.Name}: {reason}");
        }
    }

    // An `override` whose OverriddenMethod is null: a netstandard facade colliding with the
    // ref pack leaves the base unbound, and the family it roots cannot reorder whole.
    private static bool IsOverrideWithUnresolvedBase(
        IMethodSymbol method)
        => method.IsOverride && method.OverriddenMethod is null;

    private void ConsiderIndexer(
        IndexerDeclarationSyntax indexer,
        SemanticModel model)
    {
        // Tested on syntax before the bind, as in ConsiderDeclaration.
        if (indexer
            .ParameterList
            .Parameters
            .Count
            < 2)
        {
            return;
        }

        if (model.GetDeclaredSymbol(
            indexer) is not IPropertySymbol indexerSymbol)
        {
            return;
        }

        if (indexerSymbol
            .Parameters
            .Length
            < 2)
        {
            return;
        }

        if (!ParameterReorder.InheritanceIsResolved(
            indexerSymbol.ContainingType))
        {
            return;
        }

        if (indexerSymbol.ContainingType is { } indexerOwner
            && IsComShapedType(indexerOwner))
        {
            return;
        }

        // The family root is found through an accessor, as for a method. A partial indexer's
        // halves are distinct symbols, so the definition part's accessor stands for both.
        var canonicalIndexer
            = indexerSymbol.PartialDefinitionPart ?? indexerSymbol;

        var accessor
            = canonicalIndexer.GetMethod ?? canonicalIndexer.SetMethod;

        if (accessor is null)
        {
            return;
        }

        var linkedAccessorRoots
            = ParameterReorder.LinkedFamilyRootsOf(accessor);

        if (linkedAccessorRoots.Count > 1)
        {
            // Fused families, as for a method.
            BlockFamilies(
                linkedAccessorRoots
                    .Select(OwningIndexerOrSelf)
                    .ToList());

            return;
        }

        var owningRoots
            = linkedAccessorRoots
                .Select(OwningIndexerOrSelf)
                .ToList();

        if (HandsArgumentsToAnInterpolatedStringHandler(indexerSymbol)
            || owningRoots.Any(HandsArgumentsToAnInterpolatedStringHandler))
        {
            // As for a method: the arguments the handler reads come before it (CS8950).
            BlockFamilies(owningRoots);

            return;
        }

        var accessorRoot
            = linkedAccessorRoots[0];

        if (!ParameterReorder.IsInSource(accessorRoot))
        {
            return;
        }

        var permutation
            = ParameterReorder.PermutationOf(accessorRoot);

        if (ParameterReorder.IsIdentity(permutation))
        {
            return;
        }

        _candidates[indexerSymbol.OriginalDefinition]
            = permutation;

        _familyRootOf[indexerSymbol.OriginalDefinition]
            = ParameterReorder.IndexerFamilyRootOf(indexerSymbol)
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
                attributeData => attributeData.AttributeClass?.Name is { } name
                    && names.Contains(name));

    // Through the unrewritable-reference keys as well as `_blocked`: a linked root may be
    // another compilation's, and the fusion is visible only from the implementing class's.
    private void BlockFamilies(
        IReadOnlyList<ISymbol> linkedFamilyRoots)
    {
        foreach (var familyRoot in linkedFamilyRoots)
        {
            _blocked.Add(familyRoot.OriginalDefinition);

            _unrewritableReferenceFamilyKeys.Add(
                FamilyKey.Of(familyRoot));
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
                IMethodSymbol method => method.Parameters,
                IPropertySymbol indexer => indexer.Parameters,
                _ => [],
            };

        return parameters.Any(
            parameter => parameter
                .GetAttributes()
                .Any(
                    attribute => attribute.AttributeClass?.Name
                        == "InterpolatedStringHandlerArgumentAttribute"));
    }
}
