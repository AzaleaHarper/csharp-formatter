using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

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
/// the moment any reference to it is something this pass cannot rewrite as a positional
/// permutation — a method group, a <c>nameof</c>, an unresolved or dynamic call. Only
/// candidates that survive the gate remain in the returned plan.
/// </remarks>
internal sealed class ReorderPlanner
{
    private readonly CSharpCompilation _compilation;

    // Candidate symbol -> permutation. Every member of a signature family is recorded
    // separately (so its own declaration is rewritten) but all share the family-root
    // permutation, so a call to any member reorders the same way.
    private readonly Dictionary<ISymbol, int[]> _candidates =
        new(SymbolEqualityComparer.Default);

    // Candidates dropped by the safety gate.
    private readonly HashSet<ISymbol> _blocked =
        new(SymbolEqualityComparer.Default);

    public ReorderPlanner(CSharpCompilation compilation)
        => _compilation = compilation;

    public IReadOnlyDictionary<ISymbol, int[]> BuildPlan()
    {
        foreach (SyntaxTree tree in _compilation.SyntaxTrees)
        {
            CollectCandidates(tree);
        }
        if (_candidates.Count == 0)
        {
            return _candidates;
        }

        foreach (SyntaxTree tree in _compilation.SyntaxTrees)
        {
            ApplySafetyGate(tree);
        }

        foreach (ISymbol blocked in _blocked)
        {
            _candidates.Remove(blocked);
        }
        return _candidates;
    }

    // --- Phase 1: candidate collection -------------------------------------------------

    private void CollectCandidates(SyntaxTree tree)
    {
        SemanticModel model = _compilation.GetSemanticModel(tree);
        foreach (SyntaxNode node in tree.GetRoot().DescendantNodes())
        {
            ConsiderDeclaration(node, model);
        }
    }

    private void ConsiderDeclaration(SyntaxNode node, SemanticModel model)
    {
        if (node is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax)
        {
            ConsiderMethodLike(node, model);
            return;
        }
        if (node is IndexerDeclarationSyntax indexerDeclaration)
        {
            ConsiderIndexer(indexerDeclaration, model);
        }
    }

    private void ConsiderMethodLike(SyntaxNode declaration, SemanticModel model)
    {
        if (model.GetDeclaredSymbol(declaration) is not IMethodSymbol methodSymbol)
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

        IMethodSymbol root = ParameterReorder.FamilyRootOf(methodSymbol);
        if (!ParameterReorder.IsInSource(root))
        {
            // The family root lives in metadata — we cannot reorder a signature we
            // do not own, nor can we see all of its call sites.
            return;
        }

        int[] permutation = ParameterReorder.PermutationOf(root);
        if (ParameterReorder.IsIdentity(permutation))
        {
            return;
        }
        _candidates[methodSymbol.OriginalDefinition] = permutation;
    }

    private void ConsiderIndexer(IndexerDeclarationSyntax indexer, SemanticModel model)
    {
        if (model.GetDeclaredSymbol(indexer) is not IPropertySymbol indexerSymbol)
        {
            return;
        }
        if (indexerSymbol.Parameters.Length < 2)
        {
            return;
        }
        // Reorder via the indexer's get/set accessor method symbol so an interface or
        // override indexer family stays signature-consistent through the family root.
        IMethodSymbol? accessor = indexerSymbol.GetMethod ?? indexerSymbol.SetMethod;
        if (accessor is null)
        {
            return;
        }
        IMethodSymbol accessorRoot = ParameterReorder.FamilyRootOf(accessor);
        if (!ParameterReorder.IsInSource(accessorRoot))
        {
            return;
        }
        int[] permutation = ParameterReorder.PermutationOf(accessorRoot);
        if (ParameterReorder.IsIdentity(permutation))
        {
            return;
        }
        _candidates[indexerSymbol.OriginalDefinition] = permutation;
    }

    // A method whose positional order is a contract — an operator, a conversion, a
    // Deconstruct, a delegate Invoke, or a program entry point — is never reordered.
    private static bool IsPositionalContract(IMethodSymbol method)
        => method.MethodKind is MethodKind.UserDefinedOperator
            or MethodKind.Conversion
            or MethodKind.BuiltinOperator
            or MethodKind.DelegateInvoke
            || method.Name == "Deconstruct"
            || (method.Name == "Main" && method.IsStatic);

    // --- Phase 2: safety gate ----------------------------------------------------------

    private void ApplySafetyGate(SyntaxTree tree)
    {
        SemanticModel model = _compilation.GetSemanticModel(tree);
        foreach (SyntaxNode node in tree.GetRoot().DescendantNodes())
        {
            InspectReference(node, model);
        }
    }

    /// <summary>
    /// Inspects a node that could reference a candidate. A node that names a candidate
    /// but is NOT a call site this pass rewrites blocks that candidate.
    /// </summary>
    private void InspectReference(SyntaxNode node, SemanticModel model)
    {
        switch (node)
        {
            case InvocationExpressionSyntax invocation:
                InspectInvocation(invocation, model);
                break;
            case ObjectCreationExpressionSyntax { ArgumentList: { } objectArguments } objectCreation:
                InspectCallSiteArguments(objectCreation, objectArguments.Arguments, model);
                break;
            case ImplicitObjectCreationExpressionSyntax implicitCreation:
                InspectCallSiteArguments(
                    implicitCreation, implicitCreation.ArgumentList.Arguments, model);
                break;
            case ConstructorInitializerSyntax constructorInitializer:
                InspectCallSiteArguments(
                    constructorInitializer,
                    constructorInitializer.ArgumentList.Arguments,
                    model);
                break;
            case ElementAccessExpressionSyntax elementAccess:
                InspectCallSiteArguments(
                    elementAccess, elementAccess.ArgumentList.Arguments, model);
                break;
            case AttributeSyntax attribute:
                InspectAttribute(attribute, model);
                break;
            case IdentifierNameSyntax identifier:
                InspectBareName(identifier, model);
                break;
        }
    }

    private void InspectInvocation(InvocationExpressionSyntax invocation, SemanticModel model)
    {
        // A clean resolution to a method symbol is a rewritable call site — the
        // rewriter permutes its arguments. An unclean resolution (null symbol with
        // candidates: overload-resolution failure, dynamic dispatch) blocks any
        // candidate the invoked expression could name.
        if (model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol)
        {
            BlockIfNamesCandidate(invocation.Expression, model);
            return;
        }
        InspectCallSiteArguments(invocation, invocation.ArgumentList.Arguments, model);
    }

    /// <summary>
    /// Blocks the candidate a resolved call site targets when its argument list mixes
    /// named and positional arguments. A mixed list is not a pure positional
    /// permutation: a positional argument's slot still depends on the declaration's
    /// parameter order, so reordering the declaration would break it. A fully-named
    /// or fully-positional list is safe and left for the rewriter.
    /// </summary>
    private void InspectCallSiteArguments(
        SyntaxNode callNode,
        IEnumerable<SyntaxNode>? arguments,
        SemanticModel model)
    {
        if (arguments is null || !HasMixedNamedAndPositionalArguments(arguments))
        {
            return;
        }
        if (model.GetSymbolInfo(callNode).Symbol is IMethodSymbol method)
        {
            BlockIfCandidate(method);
        }
    }

    private static bool HasMixedNamedAndPositionalArguments(IEnumerable<SyntaxNode> arguments)
    {
        bool sawNamed = false;
        bool sawPositional = false;
        foreach (SyntaxNode argument in arguments)
        {
            if (NameColonOf(argument) is not null)
            {
                sawNamed = true;
            }
            else
            {
                sawPositional = true;
            }
        }
        return sawNamed && sawPositional;
    }

    private static NameColonSyntax? NameColonOf(SyntaxNode argument) => argument switch
    {
        ArgumentSyntax a => a.NameColon,
        AttributeArgumentSyntax a => a.NameColon,
        _ => null,
    };

    /// <summary>
    /// Blocks an attribute's constructor when its constructor-argument run mixes named
    /// and positional arguments. Property-initialiser arguments (<c>Name = value</c>,
    /// carrying <see cref="AttributeArgumentSyntax.NameEquals"/>) are not constructor
    /// arguments and are ignored.
    /// </summary>
    private void InspectAttribute(AttributeSyntax attribute, SemanticModel model)
    {
        if (attribute.ArgumentList is not { } argumentList)
        {
            return;
        }
        IEnumerable<SyntaxNode> constructorArguments = argumentList.Arguments
            .Where(argument => argument.NameEquals is null);
        InspectCallSiteArguments(attribute, constructorArguments, model);
    }

    /// <summary>
    /// A bare identifier that resolves to a candidate method but is NOT the callee of
    /// an enclosing invocation is a method-group / <c>nameof</c> / delegate-conversion
    /// use this pass cannot rewrite — it blocks the candidate.
    /// </summary>
    private void InspectBareName(IdentifierNameSyntax identifier, SemanticModel model)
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
        BlockIfNamesCandidate(identifier, model);
    }

    // True when the identifier is (part of) the type name of an attribute — e.g.
    // `Mark` or `Mark` inside `Ns.Mark` in `[Mark(...)]` / `[Ns.Mark(...)]`.
    private static bool IsAttributeName(IdentifierNameSyntax identifier)
    {
        SyntaxNode? current = identifier;
        while (current is IdentifierNameSyntax or QualifiedNameSyntax)
        {
            if (current.Parent is AttributeSyntax)
            {
                return true;
            }
            current = current.Parent;
        }
        return false;
    }

    // The identifier is the invoked expression (directly, or as the .Name of the
    // member-access that is invoked). Those are handled by InspectInvocation.
    private static bool IsCalleeOfInvocation(IdentifierNameSyntax identifier)
    {
        SyntaxNode invoked = identifier;
        if (identifier.Parent is MemberAccessExpressionSyntax memberAccess
            && memberAccess.Name == identifier)
        {
            invoked = memberAccess;
        }
        return invoked.Parent is InvocationExpressionSyntax invocation
            && invocation.Expression == invoked;
    }

    private void BlockIfNamesCandidate(SyntaxNode reference, SemanticModel model)
    {
        SymbolInfo symbolInfo = model.GetSymbolInfo(reference);
        BlockIfCandidate(symbolInfo.Symbol);
        foreach (ISymbol candidate in symbolInfo.CandidateSymbols)
        {
            BlockIfCandidate(candidate);
        }
    }

    private void BlockIfCandidate(ISymbol? symbol)
    {
        if (symbol is not IMethodSymbol method)
        {
            return;
        }
        ISymbol definition = ReorderTargetOf(method);
        if (_candidates.ContainsKey(definition))
        {
            _blocked.Add(definition);
        }
    }

    // The reorder plan is keyed on a method's own original definition; an indexer's
    // accessor is keyed on the owning indexer property. ReducedFrom unwraps a reduced
    // extension method back to its declared form.
    private static ISymbol ReorderTargetOf(IMethodSymbol method)
    {
        IMethodSymbol declared = method.ReducedFrom ?? method;
        if (declared.AssociatedSymbol is IPropertySymbol indexerProperty)
        {
            return indexerProperty.OriginalDefinition;
        }
        return declared.OriginalDefinition;
    }
}
