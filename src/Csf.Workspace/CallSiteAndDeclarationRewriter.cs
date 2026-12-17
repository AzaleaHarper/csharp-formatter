using System.Globalization;
using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Workspace;

/// <summary>
/// Applies a <see cref="WholeSetReorderPlan"/> to one tree: permutes the parameters of
/// every planned declaration and the arguments of every call that binds to a planned
/// member, so each argument still binds to the same parameter. Positional arguments are
/// permuted in place where that binds the same; otherwise (a named argument among them,
/// an omitted optional) the arguments are named, which binds whatever the order.
/// </summary>
internal sealed class CallSiteAndDeclarationRewriter
    : CSharpSyntaxRewriter
{
    private const string ElementAnchor
        = "csf-reorder-element";

    private readonly ArgumentSlots _argumentSlots
        = new();

    private readonly SemanticModel _model;

    private readonly WholeSetReorderPlan _plan;

    // Structured trivia is visited because a cref with a parameter list
    // (`<see cref="M(int, string)"/>`) must reorder with the declaration it names, or it
    // goes stale (CS1574, a build break where documentation warnings are errors).
    public CallSiteAndDeclarationRewriter(
        SemanticModel model,
        WholeSetReorderPlan plan)
        : base(
            visitIntoStructuredTrivia: true)
    {
        _model
            = model;

        _plan
            = plan;
    }

    /// <summary>
    /// The lists this rewriter reordered, one edit each (#308): two parses of a file compare
    /// them list by list, and the file's new text is made of them.
    /// </summary>
    public List<ReorderEdit> Edits { get; }
        = new();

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

        if (ReorderForConstructorCall(
                node,
                out IMethodSymbol? constructor) is not { } plannedReorder)
        {
            return attributeSyntax;
        }

        return attributeSyntax
            .WithArgumentList(
                attributeSyntax
                    .ArgumentList
                    .WithArguments(
                        Reordered(
                            node
                                .ArgumentList!
                                .Arguments,
                            attributeSyntax
                                .ArgumentList
                                .Arguments,
                            plannedReorder,
                            (
                                arguments,
                                permutation) => RewriteAttributeArguments(
                                arguments,
                                constructor!,
                                permutation))));
    }

    // Property-initialiser arguments (`Name = value`) keep their place after the
    // constructor arguments.
    private SeparatedSyntaxList<AttributeArgumentSyntax> RewriteAttributeArguments(
        SeparatedSyntaxList<AttributeArgumentSyntax> arguments,
        IMethodSymbol constructor,
        int[] permutation)
    {
        var constructorCount
            = 0;

        while (constructorCount < arguments.Count
            && arguments[constructorCount]
                .NameEquals is null)
        {
            constructorCount++;
        }

        // One argument is not a no-op: its parameter may have moved, and then it must be
        // named.
        if (constructorCount < 1)
        {
            return arguments;
        }

        List<(
            AttributeArgumentSyntax Argument,
            int ParameterIndex,
            int NewIndex)>
                reorderable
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
                    ? _argumentSlots
                        .ParameterIndexOfName(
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
                .Exists(
                    entry => entry
                        .Argument
                        .NameColon is not null);

        if (!anyNamed
            && IsContiguousPermutation(
                reorderable))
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

            return ParameterReorder
                .Apply(
                    arguments,
                    attributePermutation);
        }

        reorderable
            .Sort(
                (left, right) => left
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

    private static bool IsContiguousPermutation(
        List<(
            AttributeArgumentSyntax Argument,
            int ParameterIndex,
            int NewIndex)> entries)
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

        return ArgumentSlots
            .IsPermutation(
                slots);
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

    public override SyntaxNode? VisitConstructorDeclaration(
        ConstructorDeclarationSyntax node)
    {
        var constructorDeclarationSyntax
            = (ConstructorDeclarationSyntax)base
                .VisitConstructorDeclaration(
                    node)!;

        if (ReorderForDeclaration(
                node) is not { } plannedReorder)
        {
            return constructorDeclarationSyntax;
        }

        return constructorDeclarationSyntax
            .WithParameterList(
                constructorDeclarationSyntax
                    .ParameterList
                    .WithParameters(
                        Reordered(
                            node
                                .ParameterList
                                .Parameters,
                            constructorDeclarationSyntax
                                .ParameterList
                                .Parameters,
                            plannedReorder,
                            ParameterReorder.Apply)));
    }

    public override SyntaxNode? VisitConstructorInitializer(
        ConstructorInitializerSyntax node)
    {
        var constructorInitializerSyntax
            = (ConstructorInitializerSyntax)base
                .VisitConstructorInitializer(
                    node)!;

        if (ReorderForConstructorCall(
                node,
                out IMethodSymbol? constructor) is not { } plannedReorder)
        {
            return constructorInitializerSyntax;
        }

        return constructorInitializerSyntax
            .WithArgumentList(
                WithReorderedArguments(
                    node
                        .ArgumentList,
                    constructorInitializerSyntax
                        .ArgumentList,
                    plannedReorder,
                    constructor!));
    }

    public override SyntaxNode? VisitElementAccessExpression(
        ElementAccessExpressionSyntax node)
    {
        var elementAccessExpressionSyntax
            = (ElementAccessExpressionSyntax)base
                .VisitElementAccessExpression(
                    node)!;

        if (ReorderForIndexerReference(
                out IMethodSymbol? accessor,
                node) is not { } plannedReorder)
        {
            return elementAccessExpressionSyntax;
        }

        return elementAccessExpressionSyntax
            .WithArgumentList(
                WithReorderedArguments(
                    node
                        .ArgumentList,
                    elementAccessExpressionSyntax
                        .ArgumentList,
                    plannedReorder,
                    accessor!));
    }

    // `g?[1, "x"]`: the element access of a conditional-access chain.
    public override SyntaxNode? VisitElementBindingExpression(
        ElementBindingExpressionSyntax node)
    {
        var elementBindingExpressionSyntax
            = (ElementBindingExpressionSyntax)base
                .VisitElementBindingExpression(
                    node)!;

        if (ReorderForIndexerReference(
                out IMethodSymbol? accessor,
                node) is not { } plannedReorder)
        {
            return elementBindingExpressionSyntax;
        }

        return elementBindingExpressionSyntax
            .WithArgumentList(
                WithReorderedArguments(
                    node
                        .ArgumentList,
                    elementBindingExpressionSyntax
                        .ArgumentList,
                    plannedReorder,
                    accessor!));
    }

    // `new T { [1, "x"] = 5 }`: an indexer assignment in an object initializer.
    public override SyntaxNode? VisitImplicitElementAccess(
        ImplicitElementAccessSyntax node)
    {
        var implicitElementAccessSyntax
            = (ImplicitElementAccessSyntax)base
                .VisitImplicitElementAccess(
                    node)!;

        if (ReorderForIndexerReference(
                out IMethodSymbol? accessor,
                node) is not { } plannedReorder)
        {
            return implicitElementAccessSyntax;
        }

        return implicitElementAccessSyntax
            .WithArgumentList(
                WithReorderedArguments(
                    node
                        .ArgumentList,
                    implicitElementAccessSyntax
                        .ArgumentList,
                    plannedReorder,
                    accessor!));
    }

    // The accessor supplies the parameter names RewriteArguments needs.
    private PlannedReorder? ReorderForIndexerReference(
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

        var plannedReorder
            = _plan
                .ReorderFor(
                    indexer
                        .OriginalDefinition);

        if (plannedReorder is null)
        {
            return null;
        }

        accessor
            = indexer
                .GetMethod
                ?? indexer
                    .SetMethod;

        return accessor is null
            ? null
            : plannedReorder;
    }

    public override SyntaxNode? VisitImplicitObjectCreationExpression(
        ImplicitObjectCreationExpressionSyntax node)
    {
        var implicitObjectCreationExpressionSyntax
            = (ImplicitObjectCreationExpressionSyntax)base
                .VisitImplicitObjectCreationExpression(
                    node)!;

        if (ReorderForConstructorCall(
                node,
                out IMethodSymbol? constructor) is not { } plannedReorder)
        {
            return implicitObjectCreationExpressionSyntax;
        }

        return implicitObjectCreationExpressionSyntax
            .WithArgumentList(
                WithReorderedArguments(
                    node
                        .ArgumentList,
                    implicitObjectCreationExpressionSyntax
                        .ArgumentList,
                    plannedReorder,
                    constructor!));
    }

    public override SyntaxNode? VisitIndexerDeclaration(
        IndexerDeclarationSyntax node)
    {
        var indexerDeclarationSyntax
            = (IndexerDeclarationSyntax)base
                .VisitIndexerDeclaration(
                    node)!;

        if (ReorderForDeclaration(
                node) is not { } plannedReorder)
        {
            return indexerDeclarationSyntax;
        }

        return indexerDeclarationSyntax
            .WithParameterList(
                indexerDeclarationSyntax
                    .ParameterList
                    .WithParameters(
                        Reordered(
                            node
                                .ParameterList
                                .Parameters,
                            indexerDeclarationSyntax
                                .ParameterList
                                .Parameters,
                            plannedReorder,
                            ParameterReorder.Apply)));
    }

    // A cref with a parameter list names one member by it, so the list permutes like the
    // declaration's; a bare cref needs no rewrite.
    public override SyntaxNode? VisitIndexerMemberCref(
        IndexerMemberCrefSyntax node)
    {
        var indexerMemberCrefSyntax
            = (IndexerMemberCrefSyntax)base
                .VisitIndexerMemberCref(
                    node)!;

        if (indexerMemberCrefSyntax
                .Parameters is null)
        {
            return indexerMemberCrefSyntax;
        }

        if (ReorderForCref(
                node) is not { } plannedReorder)
        {
            return indexerMemberCrefSyntax;
        }

        return indexerMemberCrefSyntax
            .WithParameters(
                indexerMemberCrefSyntax
                    .Parameters
                    .WithParameters(
                        Reordered(
                            node
                                .Parameters!
                                .Parameters,
                            indexerMemberCrefSyntax
                                .Parameters
                                .Parameters,
                            plannedReorder,
                            PermutedCrefParameters)));
    }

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

        if (ExtensionImplementation
                .DeclaredMemberOf(
                    method) is { } extensionMember)
        {
            return RewriteStaticFormExtensionCall(
                extensionMember,
                method,
                invocationExpressionSyntax,
                node);
        }

        if (ReorderForMethod(
                out IMethodSymbol declared,
                method) is not { } plannedReorder)
        {
            return invocationExpressionSyntax;
        }

        var indexShift
            = method.MethodKind == MethodKind.ReducedExtension
                ? 1
                : 0;

        return invocationExpressionSyntax
            .WithArgumentList(
                WithReorderedArguments(
                    node
                        .ArgumentList,
                    invocationExpressionSyntax
                        .ArgumentList,
                    plannedReorder,
                    declared,
                    indexShift));
    }

    // `Exts.Pick(receiver, …)` passes the receiver ahead of the declared member's parameters.
    private InvocationExpressionSyntax RewriteStaticFormExtensionCall(
        IMethodSymbol extensionMember,
        IMethodSymbol implementation,
        InvocationExpressionSyntax visited,
        InvocationExpressionSyntax written)
    {
        if (ReorderForMethod(
                out _,
                extensionMember) is not { } plannedReorder)
        {
            return visited;
        }

        return visited
            .WithArgumentList(
                visited
                    .ArgumentList
                    .WithArguments(
                        Reordered(
                            written
                                .ArgumentList
                                .Arguments,
                            visited
                                .ArgumentList
                                .Arguments,
                            plannedReorder,
                            (arguments, permutation) => RewriteArguments(
                                arguments,
                                implementation,
                                0,
                                ExtensionImplementation
                                    .ReceiverFirst(
                                        permutation)))));
    }

    private PlannedReorder? ReorderForMethod(
        out IMethodSymbol declared,
        IMethodSymbol method)
    {
        declared
            = method
                .ReducedFrom
                ?? method;

        ISymbol iSymbol
            = declared
                .AssociatedSymbol is IPropertySymbol indexer
                ? indexer
                    .OriginalDefinition
                : declared
                    .OriginalDefinition;

        return _plan
            .ReorderFor(
                iSymbol);
    }

    public override SyntaxNode? VisitLocalFunctionStatement(
        LocalFunctionStatementSyntax node)
    {
        var localFunctionStatementSyntax
            = (LocalFunctionStatementSyntax)base
                .VisitLocalFunctionStatement(
                    node)!;

        if (ReorderForDeclaration(
                node) is not { } plannedReorder)
        {
            return localFunctionStatementSyntax;
        }

        return localFunctionStatementSyntax
            .WithParameterList(
                localFunctionStatementSyntax
                    .ParameterList
                    .WithParameters(
                        Reordered(
                            node
                                .ParameterList
                                .Parameters,
                            localFunctionStatementSyntax
                                .ParameterList
                                .Parameters,
                            plannedReorder,
                            ParameterReorder.Apply)));
    }

    public override SyntaxNode? VisitMethodDeclaration(
        MethodDeclarationSyntax node)
    {
        var methodDeclarationSyntax
            = (MethodDeclarationSyntax)base
                .VisitMethodDeclaration(
                    node)!;

        if (ReorderForDeclaration(
                node) is not { } plannedReorder)
        {
            return methodDeclarationSyntax;
        }

        return methodDeclarationSyntax
            .WithParameterList(
                methodDeclarationSyntax
                    .ParameterList
                    .WithParameters(
                        Reordered(
                            node
                                .ParameterList
                                .Parameters,
                            methodDeclarationSyntax
                                .ParameterList
                                .Parameters,
                            plannedReorder,
                            ParameterReorder.Apply)));
    }

    private PlannedReorder? ReorderForDeclaration(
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
            .ReorderFor(
                iSymbol
                    .OriginalDefinition);
    }

    public override SyntaxNode? VisitNameMemberCref(
        NameMemberCrefSyntax node)
    {
        var nameMemberCrefSyntax
            = (NameMemberCrefSyntax)base
                .VisitNameMemberCref(
                    node)!;

        if (nameMemberCrefSyntax
                .Parameters is null)
        {
            return nameMemberCrefSyntax;
        }

        if (ReorderForCref(
                node) is not { } plannedReorder)
        {
            return nameMemberCrefSyntax;
        }

        return nameMemberCrefSyntax
            .WithParameters(
                nameMemberCrefSyntax
                    .Parameters
                    .WithParameters(
                        Reordered(
                            node
                                .Parameters!
                                .Parameters,
                            nameMemberCrefSyntax
                                .Parameters
                                .Parameters,
                            plannedReorder,
                            PermutedCrefParameters)));
    }

    // The parameter is typed CrefSyntax so the cref-aware GetSymbolInfo overload binds;
    // the SyntaxNode overload reports no symbol for a cref.
    private PlannedReorder? ReorderForCref(
        CrefSyntax cref)
    {
        var iSymbol
            = _model
                .GetSymbolInfo(
                    cref)
                .Symbol;

        if (iSymbol is null)
        {
            return null;
        }

        if (iSymbol is IMethodSymbol
            {
                AssociatedSymbol: IPropertySymbol owningIndexer
            })
        {
            iSymbol
                = owningIndexer;
        }

        return _plan
            .ReorderFor(
                iSymbol
                    .OriginalDefinition);
    }

    // Not ParameterReorder.Apply, which moves each element with its trivia: inside a cref
    // the space after a comma lexes as leading trivia of the next type, so a moved element
    // would drag it along (`(int, string)` to `( string,int)`). Cref trivia is whitespace
    // only, so each element adopts the trivia of the slot it lands in instead.
    private static SeparatedSyntaxList<CrefParameterSyntax> PermutedCrefParameters(
        SeparatedSyntaxList<CrefParameterSyntax> parameters,
        int[] permutation)
    {
        if (parameters.Count != permutation.Length)
        {
            return parameters;
        }

        var slotted
            = new CrefParameterSyntax[parameters.Count];

        for (
            int oldIndex = 0;
            oldIndex < parameters.Count;
            oldIndex++)
        {
            var slot
                = permutation[oldIndex];

            slotted[slot]
                = parameters[oldIndex]
                    .WithLeadingTrivia(
                        parameters[slot]
                            .GetLeadingTrivia())
                    .WithTrailingTrivia(
                        parameters[slot]
                            .GetTrailingTrivia());
        }

        return SyntaxFactory
            .SeparatedList(
                slotted,
                parameters
                    .GetSeparators());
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

        if (ReorderForConstructorCall(
                node,
                out IMethodSymbol? constructor) is not { } plannedReorder)
        {
            return objectCreationExpressionSyntax;
        }

        return objectCreationExpressionSyntax
            .WithArgumentList(
                WithReorderedArguments(
                    node
                        .ArgumentList!,
                    objectCreationExpressionSyntax
                        .ArgumentList,
                    plannedReorder,
                    constructor!));
    }

    // `class Derived(...) : Base(args)`: a constructor call that is no
    // ConstructorInitializerSyntax.
    public override SyntaxNode? VisitPrimaryConstructorBaseType(
        PrimaryConstructorBaseTypeSyntax node)
    {
        var primaryConstructorBaseTypeSyntax
            = (PrimaryConstructorBaseTypeSyntax)base
                .VisitPrimaryConstructorBaseType(
                    node)!;

        if (ReorderForConstructorCall(
                node,
                out IMethodSymbol? constructor) is not { } plannedReorder)
        {
            return primaryConstructorBaseTypeSyntax;
        }

        return primaryConstructorBaseTypeSyntax
            .WithArgumentList(
                WithReorderedArguments(
                    node
                        .ArgumentList,
                    primaryConstructorBaseTypeSyntax
                        .ArgumentList,
                    plannedReorder,
                    constructor!));
    }

    public override SyntaxNode? VisitWithElement(
        WithElementSyntax node)
    {
        var withElementSyntax
            = (WithElementSyntax)base
                .VisitWithElement(
                    node)!;

        if (ReorderForConstructorCall(
                node,
                out IMethodSymbol? constructor) is not { } plannedReorder)
        {
            return withElementSyntax;
        }

        return withElementSyntax
            .WithArgumentList(
                WithReorderedArguments(
                    node
                        .ArgumentList,
                    withElementSyntax
                        .ArgumentList,
                    plannedReorder,
                    constructor!));
    }

    private PlannedReorder? ReorderForConstructorCall(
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
            .ReorderFor(
                constructor
                    .OriginalDefinition);
    }

    private T WithReorderedArguments<T>(
        T written,
        T visited,
        PlannedReorder plannedReorder,
        IMethodSymbol callee,
        int indexShift = 0)
        where T : BaseArgumentListSyntax
        => (T)visited
            .WithArguments(
                Reordered(
                    written
                        .Arguments,
                    visited
                        .Arguments,
                    plannedReorder,
                    (arguments, permutation) => RewriteArguments(
                        arguments,
                        callee,
                        indexShift,
                        permutation)));

    // Reorders a list as visited, the calls inside it already rewritten, and records the edit:
    // the list as written reordered alone, which another parse of the file must agree with, so
    // a call inside it that the two bind apart is told apart from the list's own order.
    private SeparatedSyntaxList<T> Reordered<T>(
        SeparatedSyntaxList<T> written,
        SeparatedSyntaxList<T> visited,
        PlannedReorder plannedReorder,
        Func<SeparatedSyntaxList<T>, int[], SeparatedSyntaxList<T>> reorder)
        where T : SyntaxNode
    {
        var writtenReordered
            = reorder(
                Anchored(
                    written),
                plannedReorder
                    .Permutation);

        var text
            = writtenReordered
                .ToFullString();

        if (!string
            .Equals(
                text,
                written
                    .ToFullString(),
                StringComparison.Ordinal))
        {
            Edits
                .Add(
                    new ReorderEdit(
                        written
                            .FullSpan,
                        plannedReorder
                            .FamilyKey,
                        text,
                        MovedElements(
                            written,
                            writtenReordered)));
        }

        return reorder(
            visited,
            plannedReorder
                .Permutation);
    }

    // The list with the first token of each element marked by its index, to be found after the
    // reorder: the lists inside an element are placed in the new text through it.
    private static SeparatedSyntaxList<T> Anchored<T>(
        SeparatedSyntaxList<T> written)
        where T : SyntaxNode
        => SyntaxFactory
            .SeparatedList(
                written
                    .Select(
                        (element, index) => element
                            .ReplaceToken(
                                element
                                    .GetFirstToken(),
                                element
                                    .GetFirstToken()
                                    .WithAdditionalAnnotations(
                                        new SyntaxAnnotation(
                                            ElementAnchor,
                                            index
                                                .ToString(
                                                    CultureInfo.InvariantCulture))))),
                written
                    .GetSeparators());

    private static List<MovedElement> MovedElements<T>(
        SeparatedSyntaxList<T> written,
        SeparatedSyntaxList<T> writtenReordered)
        where T : SyntaxNode
        => writtenReordered
            .SelectMany(
                element => element
                    .GetAnnotatedTokens(
                        ElementAnchor))
            .Select(
                anchor => new MovedElement(
                    written[int.Parse(anchor.GetAnnotations(ElementAnchor).Single().Data!, CultureInfo.InvariantCulture)]
                        .Span,
                    anchor.SpanStart - writtenReordered.FullSpan.Start))
            .ToList();

    private SeparatedSyntaxList<ArgumentSyntax> RewriteArguments(
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        IMethodSymbol callee,
        int indexShift,
        int[] permutation)
    {
        // One argument is not a no-op: its parameter may have moved, and then it must be
        // named.
        if (arguments.Count < 1)
        {
            return arguments;
        }

        var bindings
            = _argumentSlots
                .Bind(
                    arguments,
                    callee,
                    indexShift);

        if (bindings is null)
        {
            return arguments;
        }

        var positionalPermutation
            = ArgumentSlots
                .Positional(
                    bindings,
                    indexShift,
                    permutation);

        if (positionalPermutation is not null)
        {
            return ParameterReorder
                .Apply(
                    arguments,
                    positionalPermutation);
        }

        return EmitNamed(
            arguments,
            bindings,
            callee,
            permutation);
    }

    // Every argument but a trailing `params` one is named, so the call binds whatever the
    // declaration order.
    private static SeparatedSyntaxList<ArgumentSyntax> EmitNamed(
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        ArgumentBinding[] bindings,
        IMethodSymbol callee,
        int[] permutation)
    {
        var slots
            = ArgumentSlots
                .Named(
                    bindings,
                    callee,
                    permutation);

        var paramsBoundary
            = ArgumentSlots
                .ParamsBoundary(
                    bindings,
                    callee);

        var rebuilt
            = new ArgumentSyntax[arguments.Count];

        for (
            int argIndex = 0;
            argIndex < arguments.Count;
            argIndex++)
        {
            rebuilt[slots[argIndex]]
                = argIndex < paramsBoundary
                    ? WithNameColon(
                        bindings[argIndex]
                            .Argument,
                        callee
                            .Parameters[bindings[argIndex].ParameterIndex]
                            .Name)
                    : arguments[argIndex];
        }

        return RebuildPreservingTrivia(
            arguments,
            rebuilt);
    }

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

    // IParameterSymbol.Name drops the `@` of a parameter named `@implicit`; emitted bare,
    // the name lexes as the keyword and the call stops parsing.
    private static IdentifierNameSyntax IdentifierNameEscapingKeyword(
        string name)
    {
        if (SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None)
        {
            return SyntaxFactory
                .IdentifierName(
                    name);
        }

        return SyntaxFactory
            .IdentifierName(
                SyntaxFactory
                    .Identifier(
                        contextualKind: SyntaxKind.None,
                        leading: default,
                        text: $"@{name}",
                        trailing: default,
                        valueText: name));
    }

    // Each separator token keeps its slot and trivia; the even slots are the elements.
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
                    slot % 2
                        == 0
                        ? reordered[slot / 2]
                        : syntaxNodeOrTokenList[slot]);
        }

        return SyntaxFactory
            .SeparatedList<T>(
                rebuilt);
    }
}
