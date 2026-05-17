using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Workspace;

/// <summary>
/// Applies a whole-set reorder plan to one syntax tree: it permutes the parameter list
/// of every planned declaration and the argument list of every call site that binds to
/// a planned method / constructor / indexer.
/// </summary>
/// <remarks>
/// The plan's permutation is computed on a declaration's parameter list. A call site's
/// arguments line up with the callee's parameters one-to-one, except a reduced extension
/// invocation (<c>value.Extension(args)</c>) drops the <c>this</c> receiver — its args
/// are params shifted by one. Because the required-block-only permutation never touches
/// index 0 of a non-extension method nor the <c>this</c> slot of an extension method,
/// the call-site permutation is the plan permutation restricted (and, for reduced calls,
/// shifted) onto the argument slots; omitted trailing optionals fall outside the
/// required block and stay in place.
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
        if (PermutationForMethod(method) is not { } permutation)
        {
            return rewritten;
        }
        bool isReducedExtension = method.MethodKind == MethodKind.ReducedExtension;
        return rewritten.WithArgumentList(rewritten.ArgumentList.WithArguments(
            ApplyToArguments(
                rewritten.ArgumentList.Arguments,
                permutation,
                indexShift: isReducedExtension ? 1 : 0)));
    }

    public override SyntaxNode? VisitObjectCreationExpression(ObjectCreationExpressionSyntax node)
    {
        var rewritten = (ObjectCreationExpressionSyntax)base.VisitObjectCreationExpression(node)!;
        if (rewritten.ArgumentList is null)
        {
            return rewritten;
        }
        if (PermutationForConstructorCall(node) is not { } permutation)
        {
            return rewritten;
        }
        return rewritten.WithArgumentList(rewritten.ArgumentList.WithArguments(
            ApplyToArguments(rewritten.ArgumentList.Arguments, permutation, indexShift: 0)));
    }

    public override SyntaxNode? VisitImplicitObjectCreationExpression(
        ImplicitObjectCreationExpressionSyntax node)
    {
        var rewritten =
            (ImplicitObjectCreationExpressionSyntax)base.VisitImplicitObjectCreationExpression(node)!;
        if (PermutationForConstructorCall(node) is not { } permutation)
        {
            return rewritten;
        }
        return rewritten.WithArgumentList(rewritten.ArgumentList.WithArguments(
            ApplyToArguments(rewritten.ArgumentList.Arguments, permutation, indexShift: 0)));
    }

    public override SyntaxNode? VisitConstructorInitializer(ConstructorInitializerSyntax node)
    {
        var rewritten = (ConstructorInitializerSyntax)base.VisitConstructorInitializer(node)!;
        if (PermutationForConstructorCall(node) is not { } permutation)
        {
            return rewritten;
        }
        return rewritten.WithArgumentList(rewritten.ArgumentList.WithArguments(
            ApplyToArguments(rewritten.ArgumentList.Arguments, permutation, indexShift: 0)));
    }

    public override SyntaxNode? VisitAttribute(AttributeSyntax node)
    {
        var rewritten = (AttributeSyntax)base.VisitAttribute(node)!;
        if (rewritten.ArgumentList is null)
        {
            return rewritten;
        }
        if (PermutationForConstructorCall(node) is not { } permutation)
        {
            return rewritten;
        }
        return rewritten.WithArgumentList(rewritten.ArgumentList.WithArguments(
            ReorderAttributeArguments(rewritten.ArgumentList.Arguments, permutation)));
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
        return rewritten.WithArgumentList(rewritten.ArgumentList.WithArguments(
            ApplyToArguments(rewritten.ArgumentList.Arguments, permutation, indexShift: 0)));
    }

    private int[]? PermutationForMethod(IMethodSymbol method)
    {
        IMethodSymbol declared = method.ReducedFrom ?? method;
        ISymbol target = declared.AssociatedSymbol is IPropertySymbol indexer
            ? indexer.OriginalDefinition
            : declared.OriginalDefinition;
        return _plan.TryGetValue(target, out int[]? permutation) ? permutation : null;
    }

    private int[]? PermutationForConstructorCall(SyntaxNode callNode)
    {
        if (_model.GetSymbolInfo(callNode).Symbol is not IMethodSymbol constructor)
        {
            return null;
        }
        return _plan.TryGetValue(constructor.OriginalDefinition, out int[]? permutation)
            ? permutation
            : null;
    }

    // --- argument permutation ----------------------------------------------------------

    /// <summary>
    /// Applies <paramref name="permutation"/> (a declaration-parameter permutation,
    /// offset by <paramref name="indexShift"/>) to a call's positional arguments. A
    /// call that omits trailing optionals has fewer arguments than parameters; those
    /// missing slots fall outside the required block, so the permutation restricted to
    /// the present argument indices is still a complete permutation of them. A list
    /// that would not permute cleanly is returned untouched.
    /// </summary>
    /// <remarks>
    /// A call that uses any named argument is left entirely untouched: named binding
    /// is order-independent, so the reordered declaration still binds it correctly and
    /// there is no positional change to make.
    /// </remarks>
    private static SeparatedSyntaxList<ArgumentSyntax> ApplyToArguments(
        SeparatedSyntaxList<ArgumentSyntax> arguments, int[] permutation, int indexShift)
    {
        int count = arguments.Count;
        if (count < 2)
        {
            return arguments;
        }
        if (arguments.Any(argument => argument.NameColon is not null))
        {
            return arguments;
        }

        var argumentPermutation = new int[count];
        for (int argIndex = 0; argIndex < count; argIndex++)
        {
            int paramIndex = argIndex + indexShift;
            int newParamIndex = paramIndex < permutation.Length
                ? permutation[paramIndex]
                : paramIndex;
            int newArgIndex = newParamIndex - indexShift;
            if (newArgIndex < 0 || newArgIndex >= count)
            {
                return arguments;
            }
            argumentPermutation[argIndex] = newArgIndex;
        }
        if (!IsPermutation(argumentPermutation))
        {
            return arguments;
        }
        return ParameterReorder.Apply(arguments, argumentPermutation);
    }

    // An attribute argument list mixes positional and named arguments; only the
    // positional run maps to constructor parameters, so the permutation applies to
    // that run alone. Named arguments keep their slots.
    private static SeparatedSyntaxList<AttributeArgumentSyntax> ReorderAttributeArguments(
        SeparatedSyntaxList<AttributeArgumentSyntax> arguments, int[] permutation)
    {
        int positionalCount = 0;
        while (positionalCount < arguments.Count
            && arguments[positionalCount].NameEquals is null
            && arguments[positionalCount].NameColon is null)
        {
            positionalCount++;
        }
        if (positionalCount < 2)
        {
            return arguments;
        }

        var fullPermutation = new int[arguments.Count];
        for (int index = 0; index < arguments.Count; index++)
        {
            fullPermutation[index] = index < positionalCount && index < permutation.Length
                ? permutation[index]
                : index;
        }
        if (!IsPermutation(fullPermutation))
        {
            return arguments;
        }
        return ParameterReorder.Apply(arguments, fullPermutation);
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
