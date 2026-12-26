using Csf.Domain;
using Csf.Layout;
using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Workspace;

/// <content>The walk over every reference, which blocks a candidate no rewrite could follow.</content>
internal sealed partial class ReorderPlanner
{
    // How many fresh-model re-binds an empty symbol answer gets before it is trusted. An
    // empty answer on the gate's paths would skip a block, the direction that de-syncs a
    // reordered declaration from a call site. Sticky shared-compilation state, which a fresh
    // model does not clear, is kept away by the sequential collect phase in
    // WholeSetReorderPlanBuilder.Build; the retries cover a transient and cost nothing on a
    // resolved path.
    private const int TransientBindRetryCount
        = 2;

    private void ApplySafetyGate(
        SyntaxTree tree)
    {
        var semanticModel
            = _compilation.GetSemanticModel(tree);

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
        if (FormatSkipMarker.IsPresent(tree)
            || IsGenerated(tree)
            || MixesLineEndings(tree))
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
                // `g?[1, "x"]`: the element access of a conditional-access chain.
                InspectIndexerReference(
                    elementBinding,
                    model);

                break;
            }
            case ImplicitElementAccessSyntax implicitElementAccess
                when _candidateNames.HasIndexerCandidate:
            {
                // `new T { [1, "x"] = 5 }`: an indexer assignment in an object initializer.
                InspectIndexerReference(
                    implicitElementAccess,
                    model);

                break;
            }
            case ConstructorInitializerSyntax constructorInitializer
                when constructorInitializer
                    .ArgumentList
                    .Arguments
                    .Count
                    > 1
                    && _candidateNames
                        .AllConstructorFamilyKeys
                        .Count
                        > 0:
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
                when primaryConstructorBaseType
                    .ArgumentList
                    .Arguments
                    .Count
                    > 1
                    && _candidateNames
                        .AllConstructorFamilyKeys
                        .Count
                        > 0:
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
            case TypeOfExpressionSyntax typeOf
                when TypeSimpleName(typeOf.Type) is { } typeName
                    && IsCandidateTypeOrAliasName(typeName):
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
            case SimpleNameSyntax simpleName
                when _candidateNames.MatchesMethodName(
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
            .GetSymbolInfo(objectCreation)
            .Symbol is IMethodSymbol constructor)
        {
            ApprovedUnlessPositionalAccessorNearby(
                objectCreation,
                constructor);

            if (objectCreation.ArgumentList is { } argumentList)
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
            = HasPositionalAccessorNearby(indexerReference);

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

        if (symbolInfo.Symbol is not IPropertySymbol
        {
            IsIndexer: true,
        } indexer)
        {
            return;
        }

        if (positionalAccessorNearby)
        {
            BlockIfCandidate(indexer);

            return;
        }

        // The rewriter binds the arguments to the accessor's parameters.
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
            .GetSymbolInfo(call)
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
        if (!initializer.IsKind(SyntaxKind.CollectionInitializerExpression))
        {
            return;
        }

        foreach (var expressionSyntax in initializer.Expressions)
        {
            var symbolInfo
                = model.GetCollectionInitializerSymbolInfo(expressionSyntax);

            // A resolved Add is what blocks here, so an empty answer is confirmed first.
            for (var retry = 0;
                 symbolInfo.Symbol is null
                     && symbolInfo
                         .CandidateSymbols
                         .IsEmpty
                     && retry < TransientBindRetryCount;
                 retry++)
            {
                model
                    = _compilation.GetSemanticModel(
                        expressionSyntax.SyntaxTree);

                symbolInfo
                    = model.GetCollectionInitializerSymbolInfo(
                        expressionSyntax);
            }

            BlockIfCandidate(symbolInfo.Symbol);
        }
    }

    // A callee with no simple name (a delegate-valued expression invoked directly) is
    // inspected; it binds to a delegate Invoke and the gate moves on.
    private bool CouldNameCandidateMethod(
        ExpressionSyntax callee)
        => CalleeSimpleName(callee) is not { } calleeSimpleName
        || _candidateNames.MatchesMethodName(calleeSimpleName);

    private void InspectInvocation(
        InvocationExpressionSyntax invocation,
        SemanticModel model)
    {
        // A null symbol with candidates (overload resolution failed, dynamic dispatch) blocks
        // every candidate the callee could name.
        if (model
            .GetSymbolInfo(invocation)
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

    // The callee and slot shift as the rewriter reads them: an extension-block
    // implementation called in static form, `Exts.Pick(receiver, …)`, passes the receiver
    // ahead of the member's parameters; a reduced extension call does not pass it at all.
    private void InspectInvocationArguments(
        InvocationExpressionSyntax invocation,
        IMethodSymbol method,
        SemanticModel model)
    {
        if (ExtensionImplementation.DeclaredMemberOf(method) is not null)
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

    private bool NamesCandidateTypeOrAlias(
        TypeArgumentListSyntax typeArgumentList)
    {
        foreach (var typeArgument in typeArgumentList.Arguments)
        {
            if (TypeSimpleName(typeArgument) is { } typeName
                && IsCandidateTypeOrAliasName(typeName))
            {
                return true;
            }
        }

        return false;
    }

    // An alias may stand for a type that declares or inherits a candidate.
    private bool IsCandidateTypeOrAliasName(
        string typeName)
        => TypeNamesReachingCandidates.Contains(typeName)
        || TypeAliasNames.Contains(typeName);

    // A name that is not a callee is a method group, a `nameof` or a delegate conversion:
    // no call for the rewriter to permute.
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

        if (identifier.Parent is MemberAccessExpressionSyntax memberAccess
            && memberAccess.Name == identifier)
        {
            syntaxNode
                = memberAccess;
        }

        return syntaxNode.Parent is InvocationExpressionSyntax invocation
            && invocation.Expression == syntaxNode;
    }

    // `Mark` in `[Mark(...)]` or `[Ns.Mark(...)]`.
    private static bool IsAttributeName(
        SimpleNameSyntax identifier)
    {
        SyntaxNode? syntaxNode
            = identifier;

        while (syntaxNode is SimpleNameSyntax or QualifiedNameSyntax)
        {
            if (syntaxNode.Parent is AttributeSyntax)
            {
                return true;
            }

            syntaxNode
                = syntaxNode.Parent;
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
            .GetSymbolInfo(withElement)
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

        BlockIfCandidate(method);
    }

    private void BlockIfNamesCandidate(
        SemanticModel model,
        SyntaxNode reference)
    {
        var symbolInfo
            = SymbolInfoConfirmingEmpty(
                ref model,
                reference);

        BlockIfCandidate(symbolInfo.Symbol);

        foreach (ISymbol candidate in symbolInfo.CandidateSymbols)
        {
            BlockIfCandidate(candidate);
        }

        if (!(symbolInfo.Symbol is null
            && symbolInfo
                .CandidateSymbols
                .IsEmpty))
        {
            return;
        }

        // A reference that names a candidate and binds to nothing cannot block by symbol:
        // in a compilation missing its metadata references (a run before restore) every call
        // binds to nothing, and the declarations would reorder while the callers stayed. It
        // blocks every family its name could reach; a broken call costs at most a reorder.
        BlockAllFamiliesNamedBy(reference);
    }

    private void BlockAllFamiliesNamedBy(
        SyntaxNode reference)
    {
        var simpleName
            = reference switch
            {
                ExpressionSyntax expression
                    when CalleeSimpleName(expression) is { } calleeName
                    => calleeName,
                ObjectCreationExpressionSyntax explicitCreation => TypeSimpleName(
                    explicitCreation.Type),
                _ => null,
            };

        if (simpleName is null)
        {
            // A target-typed new could construct any candidate constructor's type.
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
                .FamilyKeysForMethodName(simpleName)
                .Concat(
                    _candidateNames.FamilyKeysForConstructedTypeName(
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
            _unrewritableReferenceFamilyKeys.UnionWith(familyKeys);

            return;
        }

        if (!IsOnlyHere(reference))
        {
            return;
        }

        _unboundReferences.Add(
            new UnboundReference(
                reference.SyntaxTree,
                reference.SpanStart,
                kind,
                name,
                familyKeys.ToList()));
    }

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
            || PermutationReaching(resolvedSymbol) is not { } permutation)
        {
            return;
        }

        if (_argumentSlots.Of(
            arguments,
            callee,
            indexShift,
            toCalleePermutation?.Invoke(permutation)
                ?? permutation) is { } slots
            && ArgumentEvaluationOrder.Changes(
                arguments,
                model,
                slots))
        {
            BlockIfCandidate(resolvedSymbol);
        }
    }

    // The permutation the plan would give the family `symbol` reaches: the candidate's own
    // where this compilation owns the family, and otherwise the rule the owner applies to the
    // family's root (ParameterReorder.PermutationOf), which keys the plan. Null where nothing
    // would move.
    private int[]? PermutationReaching(
        ISymbol symbol)
    {
        if (ReorderTargetOf(symbol) is not { } target)
        {
            return null;
        }

        if (_candidates.TryGetValue(
            target,
            out var candidatePermutation))
        {
            return candidatePermutation;
        }

        if (!_permutationsReached.TryGetValue(
            target,
            out var permutation))
        {
            var root
                = target switch
                {
                    IMethodSymbol method => ParameterReorder.FamilyRootOf(
                        method),
                    IPropertySymbol indexer
                        when (indexer.PartialDefinitionPart
                            ?? indexer) is var canonical
                            && (canonical.GetMethod
                                ?? canonical.SetMethod) is { } accessor
                        => ParameterReorder.FamilyRootOf(accessor),
                    _ => null,
                };

            permutation
                = root is null
                ? null
                : ParameterReorder.PermutationOf(root);

            if (permutation is not null
                && ParameterReorder.IsIdentity(permutation))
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
        ? isGenerated(tree)
        : GeneratedCode.IsGenerated(
            editorConfig: null,
            tree: tree);

    // The per-file pipeline (FormatRunner) leaves a file that mixes line endings unchanged.
    private static bool MixesLineEndings(
        SyntaxTree tree)
        => LineEndings.Detect(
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
            = tree.GetRoot();

        foreach (SyntaxNode node in root.DescendantNodes())
        {
            switch (node)
            {
                case BaseMethodDeclarationSyntax
                    or LocalFunctionStatementSyntax
                    or IndexerDeclarationSyntax:
                {
                    var declaredSymbol
                        = model.GetDeclaredSymbol(node);

                    for (var retry = 0;
                         declaredSymbol is null
                             && retry < TransientBindRetryCount;
                         retry++)
                    {
                        declaredSymbol
                            = _compilation
                                .GetSemanticModel(tree)
                                .GetDeclaredSymbol(node);
                    }

                    // Either half of a partial member blocks the family both share.
                    BlockIfCandidate(declaredSymbol);

                    break;
                }
                case BaseObjectCreationExpressionSyntax objectCreation
                    when CouldNameCandidateConstructor(objectCreation):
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
                    or ImplicitElementAccessSyntax
                    when _candidateNames.HasIndexerCandidate:
                {
                    BlockEach(
                        model,
                        node);

                    break;
                }
                case SimpleNameSyntax simpleName
                    when _candidateNames.MatchesMethodName(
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
            .DescendantNodes(descendIntoTrivia: true)
            .OfType<XmlCrefAttributeSyntax>())
        {
            if (NamesAParameterList(crefAttribute.Cref))
            {
                BlockEach(
                    model,
                    crefAttribute.Cref);
            }
        }
    }

    // A target-typed `new(…)` names no type and is always inspected. `new Alias(…)` is
    // compared by the alias's name and skipped, which only matters for an unresolvable
    // creation (a resolved one never blocks): code that does not compile anyway.
    private bool CouldNameCandidateConstructor(
        BaseObjectCreationExpressionSyntax objectCreation)
        => objectCreation is not ObjectCreationExpressionSyntax explicitCreation
        || TypeSimpleName(explicitCreation.Type) is not { } typeSimpleName
        || _candidateNames.MatchesConstructedTypeName(typeSimpleName);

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
                qualifiedName.Right),
            AliasQualifiedNameSyntax aliasQualifiedName => TypeSimpleName(
                aliasQualifiedName.Name),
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

        BlockIfCandidate(symbolInfo.Symbol);

        foreach (var candidateSymbol in symbolInfo.CandidateSymbols)
        {
            BlockIfCandidate(candidateSymbol);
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
            = model.GetSymbolInfo(node);

        for (var retry = 0;
             symbolInfo.Symbol is null
                 && symbolInfo
                     .CandidateSymbols
                     .IsEmpty
                 && retry < TransientBindRetryCount;
             retry++)
        {
            model
                = _compilation.GetSemanticModel(node.SyntaxTree);

            symbolInfo
                = model.GetSymbolInfo(node);
        }

        return symbolInfo;
    }

    private void BlockIfCandidate(
        ISymbol? symbol,
        [System.Runtime.CompilerServices.CallerMemberName] string caller = "")
    {
        if (ReorderTargetOf(symbol) is not { } reorderTarget)
        {
            return;
        }

        if (DiagMatches(reorderTarget))
        {
            Diag(
                $"unrewritable-reference key for {reorderTarget.Name} via {caller}; locally-blocked={_candidates
                    .ContainsKey(reorderTarget)}");
        }

        // The root's key too: the plan keys a family by its root, and a method group of
        // `Derived.M` in another project must block the family of `Base.M`.
        _unrewritableReferenceFamilyKeys.Add(
            FamilyKey.Of(reorderTarget));

        foreach (var familyRoot in FamilyRootsOf(reorderTarget))
        {
            _unrewritableReferenceFamilyKeys.Add(
                FamilyKey.Of(familyRoot));
        }

        if (_candidates.ContainsKey(reorderTarget))
        {
            _blocked.Add(_familyRootOf[reorderTarget]);
        }
    }

    private static ISymbol? ReorderTargetOf(
        ISymbol? symbol)
        => symbol switch
        {
            IMethodSymbol method => ReorderTargetOf(method),
            IPropertySymbol
            {
                IsIndexer: true,
            } indexer => indexer.OriginalDefinition,
            _ => null,
        };

    // The plan keys a method on its original definition and an accessor on its indexer;
    // a reduced extension method and an extension-block implementation key on the member
    // declared.
    private static ISymbol ReorderTargetOf(
        IMethodSymbol method)
    {
        var iMethodSymbol
            = method.ReducedFrom
            ?? ExtensionImplementation.DeclaredMemberOf(method)
            ?? method;

        if (iMethodSymbol.AssociatedSymbol is IPropertySymbol indexerProperty)
        {
            return indexerProperty.OriginalDefinition;
        }

        return iMethodSymbol.OriginalDefinition;
    }

    // As the plan keys them: for an indexer, the indexer owning each root of its accessor.
    private static IEnumerable<ISymbol> FamilyRootsOf(
        ISymbol reorderTarget)
        => reorderTarget switch
        {
            IMethodSymbol method => ParameterReorder.LinkedFamilyRootsOf(method)
                .Select(OwningIndexerOrSelf),
            IPropertySymbol indexer
                when (indexer.PartialDefinitionPart ?? indexer) is var canonical
                    && (canonical.GetMethod
                        ?? canonical.SetMethod) is { } accessor
                => ParameterReorder.LinkedFamilyRootsOf(accessor)
                    .Select(OwningIndexerOrSelf),
            _ => [],
        };

    // `M(string, int)`, the shape the rewriter permutes; a bare `M` survives any reorder. An
    // unknown shape is taken to have one.
    private static bool NamesAParameterList(
        CrefSyntax cref)
        => (cref is QualifiedCrefSyntax qualifiedCref
            ? qualifiedCref.Member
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

    // A tree whose text holds no candidate's name references no candidate, so its walk and
    // its semantic model are skipped. Sound only on the conditions of
    // ReorderCandidateNames.TreeTextPrefilterNames: every candidate a named method, whose
    // every reference shape spells the name. A nameless shape (a collection-initializer Add,
    // an element access, a target-typed new) disables the prefilter through a null list.
    private bool TreeSkippedByTextPrefilter(
        SyntaxTree tree)
    {
        if (_candidateNames.TreeTextPrefilterNames is not { } prefilterNames)
        {
            return false;
        }

        if (!tree.TryGetText(out var sourceText))
        {
            return false;
        }

        var text
            = sourceText.ToString();

        foreach (var name in prefilterNames)
        {
            if (text.Contains(
                name,
                StringComparison.Ordinal))
            {
                return false;
            }
        }

        // A `typeof` or a type argument names the type that declares a candidate, not the
        // candidate (InspectTypeOf, InspectReflectedTypeArguments).
        foreach (var name in TypeNamesReachingCandidates.Concat(TypeAliasNames))
        {
            if (text.Contains(
                name,
                StringComparison.Ordinal))
            {
                return false;
            }
        }

        return !text.Contains(
            "typeof",
            StringComparison.Ordinal);
    }
}
