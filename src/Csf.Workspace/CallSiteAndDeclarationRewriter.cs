using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Workspace;

/// <summary>
/// Applies a whole-set reorder plan to one syntax tree: it permutes the parameter list
/// of every planned declaration and rewrites the argument list of every call site that
/// binds to a planned method / constructor / indexer so each argument still binds to the
/// same parameter.
/// </summary>
/// <remarks>
/// A call site is rewritten one of two ways. When every argument is positional and
/// contiguous and the reorder keeps them a contiguous run, the arguments are a pure
/// POSITIONAL PERMUTATION — least churn, preferred. Otherwise (a mixed named+positional
/// call, or a call that omits an optional whose group was reordered) the arguments are
/// re-emitted in NAMED form: a named argument binds by name, so the call stays correct
/// regardless of the new declaration order. A reduced extension invocation
/// (<c>value.Extension(args)</c>) drops the <c>this</c> receiver — its arguments line up
/// with the parameters shifted by one. A trailing <c>params</c> array is never reordered,
/// so arguments that feed it stay positional at the tail.
/// </remarks>
internal sealed class CallSiteAndDeclarationRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    // Per-callee parameter-name -> parameter-index map, built once and reused for
    // every named-argument binding on that callee. A reordered method is typically
    // called from many call sites in one file; without the cache each named arg
    // re-scans the parameter list linearly.
    private readonly Dictionary<IMethodSymbol, Dictionary<string, int>> _paramIndexByName
        = new(
            SymbolEqualityComparer.Default);

    private readonly WholeSetReorderPlan _plan;

    public CallSiteAndDeclarationRewriter(
        SemanticModel model,
        WholeSetReorderPlan plan)
    {
        _model
            = model;

        _plan
            = plan;
    }

    /// <summary>
    /// Maps every written argument to its parameter index. A named argument binds by
    /// name; a positional argument binds to the parameter at its own ordinal position
    /// (C#'s non-trailing-named-argument rule guarantees this). Returns <c>null</c> if
    /// any argument cannot be mapped.
    /// </summary>
    private ArgumentBinding[]? BindArguments(
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        IMethodSymbol callee,
        int indexShift)
    {
        var bindings
            = new ArgumentBinding[arguments.Count];

        for (
            int argIndex = 0;
            argIndex < arguments.Count;
            argIndex++)
        {
            var argumentSyntax
                = arguments[argIndex];

            int parameterIndex;

            if (argumentSyntax
                    .NameColon is { } nameColon)
            {
                parameterIndex
                    = ParameterIndexOfName(
                        callee,
                        nameColon
                            .Name
                            .Identifier
                            .ValueText);

                if (parameterIndex < 0)
                {
                    return null;
                }
            }
            else
            {
                parameterIndex
                    = argIndex + indexShift;
            }

            bindings[argIndex]
                = new ArgumentBinding(
                    argumentSyntax,
                    parameterIndex);
        }

        return bindings;
    }

    private int ParameterIndexOfName(
        IMethodSymbol callee,
        string name)
    {
        if (!_paramIndexByName
            .TryGetValue(
                callee,
                out var byName))
        {
            byName
                = BuildParamIndex(
                    callee);

            _paramIndexByName[callee]
                = byName;
        }

        return byName
            .TryGetValue(
                name,
                out int index)
            ? index
            : -1;
    }

    private static Dictionary<string, int> BuildParamIndex(
        IMethodSymbol callee)
    {
        Dictionary<string, int> byName
            = new(
                callee
                    .Parameters
                    .Length,
                StringComparer.Ordinal);

        for (
            int index = 0;
            index < callee.Parameters.Length;
            index++)
        {
            byName[callee.Parameters[index].Name]
                = index;
        }

        return byName;
    }

    /// <summary>
    /// Re-emits the call's arguments in new-parameter order, naming every argument that
    /// is not a trailing <c>params</c> argument. Named binding is order-independent, so
    /// the call stays correct whatever the new declaration order is.
    /// </summary>
    private static SeparatedSyntaxList<ArgumentSyntax> EmitNamed(
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        ArgumentBinding[] bindings,
        IMethodSymbol callee,
        int indexShift,
        int[] permutation)
    {
        // Arguments feeding the trailing params array cannot be named individually and
        // never move (params is pinned); keep them positional at the tail in order.
        var paramsBoundary
            = bindings
                .Length;

        if (callee.Parameters.Length > 0
            && callee.Parameters[^1].IsParams)
        {
            var paramsParameterIndex
                = callee.Parameters.Length - 1;

            while (paramsBoundary > 0
                && bindings[paramsBoundary - 1].ParameterIndex - indexShift >= paramsParameterIndex)
            {
                paramsBoundary--;
            }
        }

        List<(ArgumentBinding Binding, int NewParameterIndex)> reorderable
            = new(
                paramsBoundary);

        for (
            int argIndex = 0;
            argIndex < paramsBoundary;
            argIndex++)
        {
            var parameterIndex
                = bindings[argIndex]
                    .ParameterIndex;

            var newParameterIndex
                = parameterIndex < permutation.Length
                    ? permutation[parameterIndex]
                    : parameterIndex;

            reorderable
                .Add(
                    (
                        bindings[argIndex],
                        newParameterIndex));
        }

        reorderable
            .Sort(
                (left, right) =>
                    left
                        .NewParameterIndex
                        .CompareTo(
                            right
                                .NewParameterIndex));

        List<ArgumentSyntax> rebuilt
            = new(
                arguments
                    .Count);

        foreach ((ArgumentBinding binding, int _) in reorderable)
        {
            rebuilt
                .Add(
                    WithNameColon(
                        binding
                            .Argument,
                        callee
                            .Parameters[binding.ParameterIndex]
                            .Name));
        }

        for (
            int argIndex = paramsBoundary;
            argIndex < arguments.Count;
            argIndex++)
        {
            rebuilt
                .Add(
                    arguments[argIndex]);
        }

        return RebuildPreservingTrivia(
            arguments,
            rebuilt);
    }

    // Gives an argument an explicit `name:` prefix, keeping its leading/trailing trivia
    // so the surrounding layout (line breaks, indentation) is preserved. An argument
    // that is already named is returned unchanged.
    private static ArgumentSyntax WithNameColon(
        ArgumentSyntax argument,
        string parameterName)
    {
        if (argument
                .NameColon is not null)
        {
            return argument;
        }

        var syntaxTriviaList
            = argument
                .GetLeadingTrivia();

        var argumentSyntax
            = argument
                .WithLeadingTrivia();

        var nameColonSyntax
            = SyntaxFactory
                .NameColon(
                    IdentifierNameEscapingKeyword(
                        parameterName))
                .WithTrailingTrivia(
                    SyntaxFactory.Space);

        return argumentSyntax
            .WithNameColon(
                nameColonSyntax)
            .WithLeadingTrivia(
                syntaxTriviaList);
    }

    // An IdentifierName syntax whose token's Text carries the `@` escape when
    // `name` collides with a reserved C# keyword. IParameterSymbol.Name returns
    // the bare identifier (no `@`), so a parameter named `@implicit` becomes
    // `implicit` here — emitting that directly produces the keyword token, not an
    // identifier, and the call site stops parsing.
    private static IdentifierNameSyntax IdentifierNameEscapingKeyword(
        string name)
    {
        if (SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None)
        {
            return SyntaxFactory.IdentifierName(
                name);
        }

        return SyntaxFactory.IdentifierName(
            SyntaxFactory.Identifier(
                contextualKind: SyntaxKind.None,
                leading: default,
                text: $"@{name}",
                trailing: default,
                valueText: name));
    }

    // Rebuilds a separated list from reordered element nodes, keeping each separator
    // token (and its trivia) at its original slot. Even slots are element nodes.
    private static SeparatedSyntaxList<T> RebuildPreservingTrivia<T>(
        SeparatedSyntaxList<T> original,
        IReadOnlyList<T> reordered)
        where T : SyntaxNode
    {
        var syntaxNodeOrTokenList
            = original
                .GetWithSeparators();

        List<SyntaxNodeOrToken> rebuilt
            = new(
                syntaxNodeOrTokenList
                    .Count);

        for (
            int slot = 0;
            slot < syntaxNodeOrTokenList.Count;
            slot++)
        {
            rebuilt
                .Add(
                    slot % 2 == 0
                        ? reordered[slot / 2]
                        : syntaxNodeOrTokenList[slot]);
        }

        return SyntaxFactory.SeparatedList<T>(
            rebuilt);
    }

    private static bool IsContiguousPermutation(
        List<(AttributeArgumentSyntax Argument, int ParameterIndex, int NewIndex)> entries)
    {
        var slots
            = new int[entries.Count];

        for (
            int index = 0;
            index < entries.Count;
            index++)
        {
            slots[index]
                = entries[index]
                    .NewIndex;
        }

        return IsPermutation(
            slots);
    }

    private static bool IsPermutation(
        int[] candidate)
    {
        var seen
            = new bool[candidate.Length];

        foreach (int value in candidate)
        {
            if (value < 0
                || value >= candidate.Length
                || seen[value])
            {
                return false;
            }

            seen[value]
                = true;
        }

        return true;
    }

    private int[]? PermutationForConstructorCall(
        SyntaxNode callNode,
        out IMethodSymbol? constructor)
    {
        constructor
            = _model.GetSymbolInfo(callNode).Symbol as IMethodSymbol;

        if (constructor is null)
        {
            return null;
        }

        return _plan
            .PermutationFor(
                constructor
                    .OriginalDefinition);
    }

    private int[]? PermutationForDeclaration(
        SyntaxNode declaration)
    {
        var iSymbol
            = _model
                .GetDeclaredSymbol(
                    declaration);

        if (iSymbol is null)
        {
            return null;
        }

        return _plan
            .PermutationFor(
                iSymbol
                    .OriginalDefinition);
    }

    // The plan permutation for a node that binds to an indexer, with the get/set
    // accessor RewriteArguments needs for parameter names — null when the node
    // does not resolve to a planned indexer.
    private int[]? PermutationForIndexerReference(
        out IMethodSymbol? accessor,
        SyntaxNode node)
    {
        accessor
            = null;

        if (_model
                .GetSymbolInfo(
                    node)
                .Symbol is not IPropertySymbol indexer)
        {
            return null;
        }

        var permutation
            = _plan
                .PermutationFor(
                    indexer
                        .OriginalDefinition);

        if (permutation is null)
        {
            return null;
        }

        accessor
            = indexer.GetMethod ?? indexer.SetMethod;

        return accessor is null
            ? null
            : permutation;
    }

    private int[]? PermutationForMethod(
        out IMethodSymbol declared,
        IMethodSymbol method)
    {
        declared
            = method.ReducedFrom ?? method;

        ISymbol iSymbol
            = declared
                .AssociatedSymbol is IPropertySymbol indexer
                ? indexer
                    .OriginalDefinition
                : declared
                    .OriginalDefinition;

        return _plan
            .PermutationFor(
                iSymbol);
    }

    // --- argument rewriting ------------------------------------------------------------
    /// <summary>
    /// Rewrites a call's argument list so every argument still binds to the same
    /// parameter after <paramref name="permutation"/> reorders <paramref name="callee"/>'s
    /// declaration. A contiguous all-positional call becomes a positional permutation;
    /// any other shape is re-emitted with every reordered argument named.
    /// </summary>
    private SeparatedSyntaxList<ArgumentSyntax> RewriteArguments(
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        IMethodSymbol callee,
        int indexShift,
        int[] permutation)
    {
        // An empty list has nothing to rebind. A single argument is NOT a no-op: the
        // parameter it binds to may have been moved, in which case it must be re-emitted
        // as a named argument so it still binds correctly (see EmitNamed).
        if (arguments.Count < 1)
        {
            return arguments;
        }

        var bindings
            = BindArguments(
                arguments,
                callee,
                indexShift);

        if (bindings is null)
        {
            // A binding could not be resolved confidently — leave the call untouched.
            return arguments;
        }

        var positionalPermutation
            = TryPositionalPermutation(
                bindings,
                indexShift,
                permutation);

        if (positionalPermutation is not null)
        {
            return ParameterReorder.Apply(
                arguments,
                positionalPermutation);
        }

        return EmitNamed(
            arguments,
            bindings,
            callee,
            indexShift,
            permutation);
    }

    /// <summary>
    /// When every argument is positional and the reorder keeps them a contiguous run
    /// starting at the same slot, returns the slot permutation to apply directly to
    /// the argument list. Returns <c>null</c> when a positional re-emit would not bind
    /// correctly — the caller falls back to named arguments.
    /// </summary>
    private static int[]? TryPositionalPermutation(
        ArgumentBinding[] bindings,
        int indexShift,
        int[] permutation)
    {
        var argumentPermutation
            = new int[bindings.Length];

        for (
            int argIndex = 0;
            argIndex < bindings.Length;
            argIndex++)
        {
            if (bindings[argIndex]
                    .Argument
                    .NameColon is not null)
            {
                return null;
            }

            var parameterIndex
                = bindings[argIndex]
                    .ParameterIndex;

            var newParameterIndex
                = parameterIndex < permutation.Length
                    ? permutation[parameterIndex]
                    : parameterIndex;

            var newArgIndex
                = newParameterIndex - indexShift;

            if (newArgIndex < 0
                || newArgIndex >= bindings.Length)
            {
                return null;
            }

            argumentPermutation[argIndex]
                = newArgIndex;
        }

        return IsPermutation(
            argumentPermutation)
            ? argumentPermutation
            : null;
    }

    public override SyntaxNode? VisitAttribute(
        AttributeSyntax node)
    {
        var attributeSyntax
            = (AttributeSyntax)base
                .VisitAttribute(
                    node)!;

        if (attributeSyntax
                .ArgumentList is null)
        {
            return attributeSyntax;
        }

        if (PermutationForConstructorCall(
                node,
                out IMethodSymbol? constructor) is not { } permutation)
        {
            return attributeSyntax;
        }

        return attributeSyntax
            .WithArgumentList(
                attributeSyntax
                    .ArgumentList
                    .WithArguments(
                        RewriteAttributeArguments(
                            attributeSyntax
                                .ArgumentList
                                .Arguments,
                            constructor!,
                            permutation)));
    }

    public override SyntaxNode? VisitConstructorDeclaration(
        ConstructorDeclarationSyntax node)
    {
        var constructorDeclarationSyntax
            = (ConstructorDeclarationSyntax)base
                .VisitConstructorDeclaration(
                    node)!;

        if (PermutationForDeclaration(
                node) is not { } permutation)
        {
            return constructorDeclarationSyntax;
        }

        return constructorDeclarationSyntax
            .WithParameterList(
                constructorDeclarationSyntax
                    .ParameterList
                    .WithParameters(
                        ParameterReorder.Apply(
                            constructorDeclarationSyntax
                                .ParameterList
                                .Parameters,
                            permutation)));
    }

    public override SyntaxNode? VisitConstructorInitializer(
        ConstructorInitializerSyntax node)
    {
        var constructorInitializerSyntax
            = (ConstructorInitializerSyntax)base
                .VisitConstructorInitializer(
                    node)!;

        if (PermutationForConstructorCall(
                node,
                out IMethodSymbol? constructor) is not { } permutation)
        {
            return constructorInitializerSyntax;
        }

        return constructorInitializerSyntax
            .WithArgumentList(
                constructorInitializerSyntax
                    .ArgumentList
                    .WithArguments(
                        RewriteArguments(
                            arguments: constructorInitializerSyntax
                                .ArgumentList
                                .Arguments,
                            callee: constructor!,
                            indexShift: 0,
                            permutation: permutation)));
    }

    public override SyntaxNode? VisitElementAccessExpression(
        ElementAccessExpressionSyntax node)
    {
        var elementAccessExpressionSyntax
            = (ElementAccessExpressionSyntax)base
                .VisitElementAccessExpression(
                    node)!;

        if (_model
                .GetSymbolInfo(
                    node)
                .Symbol is not IPropertySymbol indexer)
        {
            return elementAccessExpressionSyntax;
        }

        var permutation
            = _plan
                .PermutationFor(
                    indexer
                        .OriginalDefinition);

        if (permutation is null)
        {
            return elementAccessExpressionSyntax;
        }

        var iMethodSymbol
            = indexer.GetMethod ?? indexer.SetMethod;

        if (iMethodSymbol is null)
        {
            return elementAccessExpressionSyntax;
        }

        return elementAccessExpressionSyntax
            .WithArgumentList(
                elementAccessExpressionSyntax
                    .ArgumentList
                    .WithArguments(
                        RewriteArguments(
                            arguments: elementAccessExpressionSyntax
                                .ArgumentList
                                .Arguments,
                            callee: iMethodSymbol,
                            indexShift: 0,
                            permutation: permutation)));
    }

    // `g?[1, "x"]` — the element access of a conditional-access chain references
    // the indexer through an ElementBindingExpression, a distinct node from the
    // plain ElementAccessExpression above (#275 shape 2).
    public override SyntaxNode? VisitElementBindingExpression(
        ElementBindingExpressionSyntax node)
    {
        var elementBindingExpressionSyntax
            = (ElementBindingExpressionSyntax)base
                .VisitElementBindingExpression(
                    node)!;

        if (PermutationForIndexerReference(
                out IMethodSymbol? accessor,
                node) is not { } permutation)
        {
            return elementBindingExpressionSyntax;
        }

        return elementBindingExpressionSyntax
            .WithArgumentList(
                elementBindingExpressionSyntax
                    .ArgumentList
                    .WithArguments(
                        RewriteArguments(
                            arguments: elementBindingExpressionSyntax
                                .ArgumentList
                                .Arguments,
                            callee: accessor!,
                            indexShift: 0,
                            permutation: permutation)));
    }

    // `new T { [1, "x"] = 5 }` — an object-initializer indexer assignment
    // references the indexer through an ImplicitElementAccess (#275 shape 3).
    public override SyntaxNode? VisitImplicitElementAccess(
        ImplicitElementAccessSyntax node)
    {
        var implicitElementAccessSyntax
            = (ImplicitElementAccessSyntax)base
                .VisitImplicitElementAccess(
                    node)!;

        if (PermutationForIndexerReference(
                out IMethodSymbol? accessor,
                node) is not { } permutation)
        {
            return implicitElementAccessSyntax;
        }

        return implicitElementAccessSyntax
            .WithArgumentList(
                implicitElementAccessSyntax
                    .ArgumentList
                    .WithArguments(
                        RewriteArguments(
                            arguments: implicitElementAccessSyntax
                                .ArgumentList
                                .Arguments,
                            callee: accessor!,
                            indexShift: 0,
                            permutation: permutation)));
    }

    public override SyntaxNode? VisitImplicitObjectCreationExpression(
        ImplicitObjectCreationExpressionSyntax node)
    {
        var implicitObjectCreationExpressionSyntax
            = (ImplicitObjectCreationExpressionSyntax)base
                .VisitImplicitObjectCreationExpression(
                    node)!;

        if (PermutationForConstructorCall(
                node,
                out IMethodSymbol? constructor) is not { } permutation)
        {
            return implicitObjectCreationExpressionSyntax;
        }

        return implicitObjectCreationExpressionSyntax
            .WithArgumentList(
                implicitObjectCreationExpressionSyntax
                    .ArgumentList
                    .WithArguments(
                        RewriteArguments(
                            arguments: implicitObjectCreationExpressionSyntax
                                .ArgumentList
                                .Arguments,
                            callee: constructor!,
                            indexShift: 0,
                            permutation: permutation)));
    }

    public override SyntaxNode? VisitIndexerDeclaration(
        IndexerDeclarationSyntax node)
    {
        var indexerDeclarationSyntax
            = (IndexerDeclarationSyntax)base
                .VisitIndexerDeclaration(
                    node)!;

        if (PermutationForDeclaration(
                node) is not { } permutation)
        {
            return indexerDeclarationSyntax;
        }

        return indexerDeclarationSyntax
            .WithParameterList(
                indexerDeclarationSyntax
                    .ParameterList
                    .WithParameters(
                        ParameterReorder.Apply(
                            indexerDeclarationSyntax
                                .ParameterList
                                .Parameters,
                            permutation)));
    }

    // --- call sites --------------------------------------------------------------------
    public override SyntaxNode? VisitInvocationExpression(
        InvocationExpressionSyntax node)
    {
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)base
                .VisitInvocationExpression(
                    node)!;

        if (_model
                .GetSymbolInfo(
                    node)
                .Symbol is not IMethodSymbol method)
        {
            return invocationExpressionSyntax;
        }

        if (PermutationForMethod(
                out IMethodSymbol declared,
                method) is not { } permutation)
        {
            return invocationExpressionSyntax;
        }

        var indexShift
            = method.MethodKind == MethodKind.ReducedExtension
                ? 1
                : 0;

        return invocationExpressionSyntax
            .WithArgumentList(
                invocationExpressionSyntax
                    .ArgumentList
                    .WithArguments(
                        RewriteArguments(
                            invocationExpressionSyntax
                                .ArgumentList
                                .Arguments,
                            declared,
                            indexShift,
                            permutation)));
    }

    public override SyntaxNode? VisitLocalFunctionStatement(
        LocalFunctionStatementSyntax node)
    {
        var localFunctionStatementSyntax
            = (LocalFunctionStatementSyntax)base
                .VisitLocalFunctionStatement(
                    node)!;

        if (PermutationForDeclaration(
                node) is not { } permutation)
        {
            return localFunctionStatementSyntax;
        }

        return localFunctionStatementSyntax
            .WithParameterList(
                localFunctionStatementSyntax
                    .ParameterList
                    .WithParameters(
                        ParameterReorder.Apply(
                            localFunctionStatementSyntax
                                .ParameterList
                                .Parameters,
                            permutation)));
    }

    // --- declarations ------------------------------------------------------------------
    public override SyntaxNode? VisitMethodDeclaration(
        MethodDeclarationSyntax node)
    {
        var methodDeclarationSyntax
            = (MethodDeclarationSyntax)base
                .VisitMethodDeclaration(
                    node)!;

        if (PermutationForDeclaration(
                node) is not { } permutation)
        {
            return methodDeclarationSyntax;
        }

        return methodDeclarationSyntax
            .WithParameterList(
                methodDeclarationSyntax
                    .ParameterList
                    .WithParameters(
                        ParameterReorder.Apply(
                            methodDeclarationSyntax
                                .ParameterList
                                .Parameters,
                            permutation)));
    }

    public override SyntaxNode? VisitObjectCreationExpression(
        ObjectCreationExpressionSyntax node)
    {
        var objectCreationExpressionSyntax
            = (ObjectCreationExpressionSyntax)base
                .VisitObjectCreationExpression(
                    node)!;

        if (objectCreationExpressionSyntax
                .ArgumentList is null)
        {
            return objectCreationExpressionSyntax;
        }

        if (PermutationForConstructorCall(
                node,
                out IMethodSymbol? constructor) is not { } permutation)
        {
            return objectCreationExpressionSyntax;
        }

        return objectCreationExpressionSyntax
            .WithArgumentList(
                objectCreationExpressionSyntax
                    .ArgumentList
                    .WithArguments(
                        RewriteArguments(
                            arguments: objectCreationExpressionSyntax
                                .ArgumentList
                                .Arguments,
                            callee: constructor!,
                            indexShift: 0,
                            permutation: permutation)));
    }

    // A primary-constructor base specifier `class Derived(...) : Base(args)` is
    // a PrimaryConstructorBaseTypeSyntax, NOT a ConstructorInitializerSyntax —
    // separate Roslyn node, separate visitor. Without this override the args of
    // the base call would not get rewritten when the base constructor's params
    // are reordered, leaving the derived class invoking the base with the OLD
    // argument order.
    public override SyntaxNode? VisitPrimaryConstructorBaseType(
        PrimaryConstructorBaseTypeSyntax node)
    {
        var primaryConstructorBaseTypeSyntax
            = (PrimaryConstructorBaseTypeSyntax)base
                .VisitPrimaryConstructorBaseType(
                    node)!;

        if (PermutationForConstructorCall(
                node,
                out IMethodSymbol? constructor) is not { } permutation)
        {
            return primaryConstructorBaseTypeSyntax;
        }

        return primaryConstructorBaseTypeSyntax
            .WithArgumentList(
                primaryConstructorBaseTypeSyntax
                    .ArgumentList
                    .WithArguments(
                        RewriteArguments(
                            arguments: primaryConstructorBaseTypeSyntax
                                .ArgumentList
                                .Arguments,
                            callee: constructor!,
                            indexShift: 0,
                            permutation: permutation)));
    }

    /// <summary>
    /// Rewrites an attribute's argument list. Constructor arguments (positional and
    /// <c>name:</c>) are reordered to match the constructor; property-initialiser
    /// arguments (<c>Name = value</c>) keep their place after the constructor run.
    /// </summary>
    private SeparatedSyntaxList<AttributeArgumentSyntax> RewriteAttributeArguments(
        SeparatedSyntaxList<AttributeArgumentSyntax> arguments,
        IMethodSymbol constructor,
        int[] permutation)
    {
        var constructorCount
            = 0;

        while (constructorCount < arguments.Count
            && arguments[constructorCount].NameEquals is null)
        {
            constructorCount++;
        }

        // A single constructor argument is NOT a no-op: if the parameter it binds to
        // was moved, a positional re-emit would silently rebind it — IsContiguous-
        // Permutation below rejects that single-slot case and forces named form.
        if (constructorCount < 1)
        {
            return arguments;
        }

        List<(AttributeArgumentSyntax Argument, int ParameterIndex, int NewIndex)> reorderable
            = new(
                constructorCount);

        for (
            int argIndex = 0;
            argIndex < constructorCount;
            argIndex++)
        {
            var attributeArgumentSyntax
                = arguments[argIndex];

            var parameterIndex
                = attributeArgumentSyntax
                    .NameColon is { } nameColon
                    ? ParameterIndexOfName(
                        constructor,
                        nameColon
                            .Name
                            .Identifier
                            .ValueText)
                    : argIndex;

            if (parameterIndex < 0)
            {
                return arguments;
            }

            var newIndex
                = parameterIndex < permutation.Length
                    ? permutation[parameterIndex]
                    : parameterIndex;

            reorderable
                .Add(
                    (
                        attributeArgumentSyntax,
                        parameterIndex,
                        newIndex));
        }

        var anyNamed
            = reorderable
                .Exists(entry => entry.Argument.NameColon is not null);

        if (!anyNamed
            && IsContiguousPermutation(reorderable))
        {
            var attributePermutation
                = new int[arguments.Count];

            for (
                int index = 0;
                index < arguments.Count;
                index++)
            {
                attributePermutation[index]
                    = index < constructorCount
                        ? reorderable[index]
                            .NewIndex
                        : index;
            }

            return ParameterReorder.Apply(
                arguments,
                attributePermutation);
        }

        reorderable
            .Sort(
                (left, right) =>
                    left
                        .NewIndex
                        .CompareTo(
                            right
                                .NewIndex));

        List<AttributeArgumentSyntax> rebuilt
            = new(
                arguments
                    .Count);

        foreach ((AttributeArgumentSyntax argument, int parameterIndex, int _) in reorderable)
        {
            rebuilt
                .Add(
                    WithAttributeNameColon(
                        argument,
                        constructor
                            .Parameters[parameterIndex]
                            .Name));
        }

        for (
            int argIndex = constructorCount;
            argIndex < arguments.Count;
            argIndex++)
        {
            rebuilt
                .Add(
                    arguments[argIndex]);
        }

        return RebuildPreservingTrivia(
            arguments,
            rebuilt);
    }

    private static AttributeArgumentSyntax WithAttributeNameColon(
        AttributeArgumentSyntax argument,
        string parameterName)
    {
        if (argument
                .NameColon is not null)
        {
            return argument;
        }

        var syntaxTriviaList
            = argument
                .GetLeadingTrivia();

        var attributeArgumentSyntax
            = argument
                .WithLeadingTrivia();

        var nameColonSyntax
            = SyntaxFactory
                .NameColon(
                    IdentifierNameEscapingKeyword(
                        parameterName))
                .WithTrailingTrivia(
                    SyntaxFactory.Space);

        return attributeArgumentSyntax
            .WithNameColon(
                nameColonSyntax)
            .WithLeadingTrivia(
                syntaxTriviaList);
    }

    // One written argument paired with the parameter index it binds to.
    private readonly record struct ArgumentBinding(
        ArgumentSyntax Argument,
        int ParameterIndex);
}
