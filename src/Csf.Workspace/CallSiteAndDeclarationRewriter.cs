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
internal sealed class CallSiteAndDeclarationRewriter : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;
    private readonly IReadOnlyDictionary<ISymbol, int[]> _plan;

    public CallSiteAndDeclarationRewriter(
        SemanticModel model,
        IReadOnlyDictionary<ISymbol, int[]> plan)
    {
        _model = model;
        _plan = plan;
    }

    // --- declarations ------------------------------------------------------------------

    public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
    {
        var rewritten = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
        if (PermutationForDeclaration(node) is not { } permutation)
        {
            return rewritten;
        }
        return rewritten.WithParameterList(rewritten.ParameterList.WithParameters(
            ParameterReorder.Apply(rewritten.ParameterList.Parameters, permutation)));
    }

    public override SyntaxNode? VisitConstructorDeclaration(ConstructorDeclarationSyntax node)
    {
        var rewritten = (ConstructorDeclarationSyntax)base.VisitConstructorDeclaration(node)!;
        if (PermutationForDeclaration(node) is not { } permutation)
        {
            return rewritten;
        }
        return rewritten.WithParameterList(rewritten.ParameterList.WithParameters(
            ParameterReorder.Apply(rewritten.ParameterList.Parameters, permutation)));
    }

    public override SyntaxNode? VisitLocalFunctionStatement(LocalFunctionStatementSyntax node)
    {
        var rewritten = (LocalFunctionStatementSyntax)base.VisitLocalFunctionStatement(node)!;
        if (PermutationForDeclaration(node) is not { } permutation)
        {
            return rewritten;
        }
        return rewritten.WithParameterList(rewritten.ParameterList.WithParameters(
            ParameterReorder.Apply(rewritten.ParameterList.Parameters, permutation)));
    }

    public override SyntaxNode? VisitIndexerDeclaration(IndexerDeclarationSyntax node)
    {
        var rewritten = (IndexerDeclarationSyntax)base.VisitIndexerDeclaration(node)!;
        if (PermutationForDeclaration(node) is not { } permutation)
        {
            return rewritten;
        }
        return rewritten.WithParameterList(rewritten.ParameterList.WithParameters(
            ParameterReorder.Apply(rewritten.ParameterList.Parameters, permutation)));
    }

    private int[]? PermutationForDeclaration(SyntaxNode declaration)
    {
        ISymbol? symbol = _model.GetDeclaredSymbol(declaration);
        if (symbol is null)
        {
            return null;
        }
        return _plan.TryGetValue(symbol.OriginalDefinition, out int[]? permutation)
            ? permutation
            : null;
    }

    // --- call sites --------------------------------------------------------------------

    public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
    {
        var rewritten = (InvocationExpressionSyntax)base.VisitInvocationExpression(node)!;
        if (_model.GetSymbolInfo(node).Symbol is not IMethodSymbol method)
        {
            return rewritten;
        }
        if (PermutationForMethod(method, out IMethodSymbol declared) is not { } permutation)
        {
            return rewritten;
        }
        int indexShift = method.MethodKind == MethodKind.ReducedExtension ? 1 : 0;
        return rewritten.WithArgumentList(rewritten.ArgumentList.WithArguments(
            RewriteArguments(rewritten.ArgumentList.Arguments, permutation, declared, indexShift)));
    }

    public override SyntaxNode? VisitObjectCreationExpression(ObjectCreationExpressionSyntax node)
    {
        var rewritten = (ObjectCreationExpressionSyntax)base.VisitObjectCreationExpression(node)!;
        if (rewritten.ArgumentList is null)
        {
            return rewritten;
        }
        if (PermutationForConstructorCall(node, out IMethodSymbol? constructor) is not { } permutation)
        {
            return rewritten;
        }
        return rewritten.WithArgumentList(rewritten.ArgumentList.WithArguments(
            RewriteArguments(rewritten.ArgumentList.Arguments, permutation, constructor!, indexShift: 0)));
    }

    public override SyntaxNode? VisitImplicitObjectCreationExpression(
        ImplicitObjectCreationExpressionSyntax node)
    {
        var rewritten =
            (ImplicitObjectCreationExpressionSyntax)base.VisitImplicitObjectCreationExpression(node)!;
        if (PermutationForConstructorCall(node, out IMethodSymbol? constructor) is not { } permutation)
        {
            return rewritten;
        }
        return rewritten.WithArgumentList(rewritten.ArgumentList.WithArguments(
            RewriteArguments(rewritten.ArgumentList.Arguments, permutation, constructor!, indexShift: 0)));
    }

    public override SyntaxNode? VisitConstructorInitializer(ConstructorInitializerSyntax node)
    {
        var rewritten = (ConstructorInitializerSyntax)base.VisitConstructorInitializer(node)!;
        if (PermutationForConstructorCall(node, out IMethodSymbol? constructor) is not { } permutation)
        {
            return rewritten;
        }
        return rewritten.WithArgumentList(rewritten.ArgumentList.WithArguments(
            RewriteArguments(rewritten.ArgumentList.Arguments, permutation, constructor!, indexShift: 0)));
    }

    public override SyntaxNode? VisitAttribute(AttributeSyntax node)
    {
        var rewritten = (AttributeSyntax)base.VisitAttribute(node)!;
        if (rewritten.ArgumentList is null)
        {
            return rewritten;
        }
        if (PermutationForConstructorCall(node, out IMethodSymbol? constructor) is not { } permutation)
        {
            return rewritten;
        }
        return rewritten.WithArgumentList(rewritten.ArgumentList.WithArguments(
            RewriteAttributeArguments(rewritten.ArgumentList.Arguments, permutation, constructor!)));
    }

    public override SyntaxNode? VisitElementAccessExpression(ElementAccessExpressionSyntax node)
    {
        var rewritten = (ElementAccessExpressionSyntax)base.VisitElementAccessExpression(node)!;
        if (_model.GetSymbolInfo(node).Symbol is not IPropertySymbol indexer)
        {
            return rewritten;
        }
        if (!_plan.TryGetValue(indexer.OriginalDefinition, out int[]? permutation))
        {
            return rewritten;
        }
        IMethodSymbol? accessor = indexer.GetMethod ?? indexer.SetMethod;
        if (accessor is null)
        {
            return rewritten;
        }
        return rewritten.WithArgumentList(rewritten.ArgumentList.WithArguments(
            RewriteArguments(rewritten.ArgumentList.Arguments, permutation, accessor, indexShift: 0)));
    }

    private int[]? PermutationForMethod(IMethodSymbol method, out IMethodSymbol declared)
    {
        declared = method.ReducedFrom ?? method;
        ISymbol target = declared.AssociatedSymbol is IPropertySymbol indexer
            ? indexer.OriginalDefinition
            : declared.OriginalDefinition;
        return _plan.TryGetValue(target, out int[]? permutation) ? permutation : null;
    }

    private int[]? PermutationForConstructorCall(SyntaxNode callNode, out IMethodSymbol? constructor)
    {
        constructor = _model.GetSymbolInfo(callNode).Symbol as IMethodSymbol;
        if (constructor is null)
        {
            return null;
        }
        return _plan.TryGetValue(constructor.OriginalDefinition, out int[]? permutation)
            ? permutation
            : null;
    }

    // --- argument rewriting ------------------------------------------------------------

    /// <summary>
    /// Rewrites a call's argument list so every argument still binds to the same
    /// parameter after <paramref name="permutation"/> reorders <paramref name="callee"/>'s
    /// declaration. A contiguous all-positional call becomes a positional permutation;
    /// any other shape is re-emitted with every reordered argument named.
    /// </summary>
    private static SeparatedSyntaxList<ArgumentSyntax> RewriteArguments(
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        int[] permutation,
        IMethodSymbol callee,
        int indexShift)
    {
        // An empty list has nothing to rebind. A single argument is NOT a no-op: the
        // parameter it binds to may have been moved, in which case it must be re-emitted
        // as a named argument so it still binds correctly (see EmitNamed).
        if (arguments.Count < 1)
        {
            return arguments;
        }

        ArgumentBinding[]? bindings = BindArguments(arguments, callee, indexShift);
        if (bindings is null)
        {
            // A binding could not be resolved confidently — leave the call untouched.
            return arguments;
        }

        var positionalPermutation = TryPositionalPermutation(bindings, permutation, indexShift);
        if (positionalPermutation is not null)
        {
            return ParameterReorder.Apply(arguments, positionalPermutation);
        }
        return EmitNamed(arguments, bindings, permutation, callee, indexShift);
    }

    // One written argument paired with the parameter index it binds to.
    private readonly record struct ArgumentBinding(ArgumentSyntax Argument, int ParameterIndex);

    /// <summary>
    /// Maps every written argument to its parameter index. A named argument binds by
    /// name; a positional argument binds to the parameter at its own ordinal position
    /// (C#'s non-trailing-named-argument rule guarantees this). Returns <c>null</c> if
    /// any argument cannot be mapped.
    /// </summary>
    private static ArgumentBinding[]? BindArguments(
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        IMethodSymbol callee,
        int indexShift)
    {
        var bindings = new ArgumentBinding[arguments.Count];
        for (int argIndex = 0; argIndex < arguments.Count; argIndex++)
        {
            ArgumentSyntax argument = arguments[argIndex];
            int parameterIndex;
            if (argument.NameColon is { } nameColon)
            {
                parameterIndex = ParameterIndexOfName(callee, nameColon.Name.Identifier.ValueText);
                if (parameterIndex < 0)
                {
                    return null;
                }
            }
            else
            {
                parameterIndex = argIndex + indexShift;
            }
            bindings[argIndex] = new ArgumentBinding(argument, parameterIndex);
        }
        return bindings;
    }

    private static int ParameterIndexOfName(IMethodSymbol callee, string name)
    {
        for (int index = 0; index < callee.Parameters.Length; index++)
        {
            if (callee.Parameters[index].Name == name)
            {
                return index;
            }
        }
        return -1;
    }

    /// <summary>
    /// When every argument is positional and the reorder keeps them a contiguous run
    /// starting at the same slot, returns the slot permutation to apply directly to
    /// the argument list. Returns <c>null</c> when a positional re-emit would not bind
    /// correctly — the caller falls back to named arguments.
    /// </summary>
    private static int[]? TryPositionalPermutation(
        ArgumentBinding[] bindings, int[] permutation, int indexShift)
    {
        var argumentPermutation = new int[bindings.Length];
        for (int argIndex = 0; argIndex < bindings.Length; argIndex++)
        {
            if (bindings[argIndex].Argument.NameColon is not null)
            {
                return null;
            }
            int parameterIndex = bindings[argIndex].ParameterIndex;
            int newParameterIndex = parameterIndex < permutation.Length
                ? permutation[parameterIndex]
                : parameterIndex;
            int newArgIndex = newParameterIndex - indexShift;
            if (newArgIndex < 0 || newArgIndex >= bindings.Length)
            {
                return null;
            }
            argumentPermutation[argIndex] = newArgIndex;
        }
        return IsPermutation(argumentPermutation) ? argumentPermutation : null;
    }

    /// <summary>
    /// Re-emits the call's arguments in new-parameter order, naming every argument that
    /// is not a trailing <c>params</c> argument. Named binding is order-independent, so
    /// the call stays correct whatever the new declaration order is.
    /// </summary>
    private static SeparatedSyntaxList<ArgumentSyntax> EmitNamed(
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        ArgumentBinding[] bindings,
        int[] permutation,
        IMethodSymbol callee,
        int indexShift)
    {
        // Arguments feeding the trailing params array cannot be named individually and
        // never move (params is pinned); keep them positional at the tail in order.
        int paramsBoundary = bindings.Length;
        if (callee.Parameters.Length > 0 && callee.Parameters[^1].IsParams)
        {
            int paramsParameterIndex = callee.Parameters.Length - 1;
            while (paramsBoundary > 0
                && bindings[paramsBoundary - 1].ParameterIndex - indexShift >= paramsParameterIndex)
            {
                paramsBoundary--;
            }
        }

        var reorderable = new List<(ArgumentBinding Binding, int NewParameterIndex)>(paramsBoundary);
        for (int argIndex = 0; argIndex < paramsBoundary; argIndex++)
        {
            int parameterIndex = bindings[argIndex].ParameterIndex;
            int newParameterIndex = parameterIndex < permutation.Length
                ? permutation[parameterIndex]
                : parameterIndex;
            reorderable.Add((bindings[argIndex], newParameterIndex));
        }
        reorderable.Sort((left, right) => left.NewParameterIndex.CompareTo(right.NewParameterIndex));

        var rebuilt = new List<ArgumentSyntax>(arguments.Count);
        foreach ((ArgumentBinding binding, int _) in reorderable)
        {
            rebuilt.Add(WithNameColon(binding.Argument, callee.Parameters[binding.ParameterIndex].Name));
        }
        for (int argIndex = paramsBoundary; argIndex < arguments.Count; argIndex++)
        {
            rebuilt.Add(arguments[argIndex]);
        }
        return RebuildPreservingTrivia(arguments, rebuilt);
    }

    // Gives an argument an explicit `name:` prefix, keeping its leading/trailing trivia
    // so the surrounding layout (line breaks, indentation) is preserved. An argument
    // that is already named is returned unchanged.
    private static ArgumentSyntax WithNameColon(ArgumentSyntax argument, string parameterName)
    {
        if (argument.NameColon is not null)
        {
            return argument;
        }
        SyntaxTriviaList leadingTrivia = argument.GetLeadingTrivia();
        ArgumentSyntax bare = argument.WithLeadingTrivia();
        NameColonSyntax nameColon = SyntaxFactory
            .NameColon(SyntaxFactory.IdentifierName(parameterName))
            .WithTrailingTrivia(SyntaxFactory.Space);
        return bare.WithNameColon(nameColon).WithLeadingTrivia(leadingTrivia);
    }

    /// <summary>
    /// Rewrites an attribute's argument list. Constructor arguments (positional and
    /// <c>name:</c>) are reordered to match the constructor; property-initialiser
    /// arguments (<c>Name = value</c>) keep their place after the constructor run.
    /// </summary>
    private static SeparatedSyntaxList<AttributeArgumentSyntax> RewriteAttributeArguments(
        SeparatedSyntaxList<AttributeArgumentSyntax> arguments,
        int[] permutation,
        IMethodSymbol constructor)
    {
        int constructorCount = 0;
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

        var reorderable = new List<(AttributeArgumentSyntax Argument, int ParameterIndex, int NewIndex)>(
            constructorCount);
        for (int argIndex = 0; argIndex < constructorCount; argIndex++)
        {
            AttributeArgumentSyntax argument = arguments[argIndex];
            int parameterIndex = argument.NameColon is { } nameColon
                ? ParameterIndexOfName(constructor, nameColon.Name.Identifier.ValueText)
                : argIndex;
            if (parameterIndex < 0)
            {
                return arguments;
            }
            int newIndex = parameterIndex < permutation.Length
                ? permutation[parameterIndex]
                : parameterIndex;
            reorderable.Add((argument, parameterIndex, newIndex));
        }

        bool anyNamed = reorderable.Exists(entry => entry.Argument.NameColon is not null);
        if (!anyNamed && IsContiguousPermutation(reorderable))
        {
            var attributePermutation = new int[arguments.Count];
            for (int index = 0; index < arguments.Count; index++)
            {
                attributePermutation[index] = index < constructorCount
                    ? reorderable[index].NewIndex
                    : index;
            }
            return ParameterReorder.Apply(arguments, attributePermutation);
        }

        reorderable.Sort((left, right) => left.NewIndex.CompareTo(right.NewIndex));
        var rebuilt = new List<AttributeArgumentSyntax>(arguments.Count);
        foreach ((AttributeArgumentSyntax argument, int parameterIndex, int _) in reorderable)
        {
            rebuilt.Add(WithAttributeNameColon(argument, constructor.Parameters[parameterIndex].Name));
        }
        for (int argIndex = constructorCount; argIndex < arguments.Count; argIndex++)
        {
            rebuilt.Add(arguments[argIndex]);
        }
        return RebuildPreservingTrivia(arguments, rebuilt);
    }

    private static bool IsContiguousPermutation(
        List<(AttributeArgumentSyntax Argument, int ParameterIndex, int NewIndex)> entries)
    {
        var slots = new int[entries.Count];
        for (int index = 0; index < entries.Count; index++)
        {
            slots[index] = entries[index].NewIndex;
        }
        return IsPermutation(slots);
    }

    private static AttributeArgumentSyntax WithAttributeNameColon(
        AttributeArgumentSyntax argument, string parameterName)
    {
        if (argument.NameColon is not null)
        {
            return argument;
        }
        SyntaxTriviaList leadingTrivia = argument.GetLeadingTrivia();
        AttributeArgumentSyntax bare = argument.WithLeadingTrivia();
        NameColonSyntax nameColon = SyntaxFactory
            .NameColon(SyntaxFactory.IdentifierName(parameterName))
            .WithTrailingTrivia(SyntaxFactory.Space);
        return bare.WithNameColon(nameColon).WithLeadingTrivia(leadingTrivia);
    }

    // Rebuilds a separated list from reordered element nodes, keeping each separator
    // token (and its trivia) at its original slot. Even slots are element nodes.
    private static SeparatedSyntaxList<T> RebuildPreservingTrivia<T>(
        SeparatedSyntaxList<T> original, IReadOnlyList<T> reordered)
        where T : SyntaxNode
    {
        SyntaxNodeOrTokenList withSeparators = original.GetWithSeparators();
        var rebuilt = new List<SyntaxNodeOrToken>(withSeparators.Count);
        for (int slot = 0; slot < withSeparators.Count; slot++)
        {
            rebuilt.Add(slot % 2 == 0 ? reordered[slot / 2] : withSeparators[slot]);
        }
        return SyntaxFactory.SeparatedList<T>(rebuilt);
    }

    private static bool IsPermutation(int[] candidate)
    {
        var seen = new bool[candidate.Length];
        foreach (int value in candidate)
        {
            if (value < 0 || value >= candidate.Length || seen[value])
            {
                return false;
            }
            seen[value] = true;
        }
        return true;
    }
}
