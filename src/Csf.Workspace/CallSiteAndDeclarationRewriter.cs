using System.Globalization;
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
    private const string ElementAnchor
        = "csf-reorder-element";

    private readonly ArgumentSlots _argumentSlots
        = new();

    private readonly SemanticModel _model;

    private readonly WholeSetReorderPlan _plan;

    // Descends into structured trivia (the base-call flag): explicit-parameter
    // crefs (`<see cref="M(int, string)"/>`) live in XML doc comments and must
    // reorder with the declaration they name, or they go stale (CS1574, a
    // build break under TreatWarningsAsErrors with doc generation on).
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
                            node.ArgumentList!.Arguments,
                            attributeSyntax
                                .ArgumentList
                                .Arguments,
                            plannedReorder,
                            (arguments, permutation) =>
                                RewriteAttributeArguments(
                                    arguments,
                                    constructor!,
                                    permutation))));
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

            return ParameterReorder
                .Apply(
                    arguments,
                    attributePermutation);
        }

        reorderable
            .Sort(
                (left, right) =>
                    left
                        .NewIndex
                        .CompareTo(
                            right.NewIndex));

        List<AttributeArgumentSyntax> rebuilt
            = new(
                arguments.Count);

        foreach ((AttributeArgumentSyntax argument, int parameterIndex, int _) in reorderable)
        {
            rebuilt
                .Add(
                    WithAttributeNameColon(
                        argument,
                        constructor.Parameters[parameterIndex].Name));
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
                constructorInitializerSyntax
                    .ArgumentList
                    .WithArguments(
                        Reordered(
                            node
                                .ArgumentList
                                .Arguments,
                            constructorInitializerSyntax
                                .ArgumentList
                                .Arguments,
                            plannedReorder,
                            (arguments, permutation) =>
                                RewriteArguments(
                                    arguments: arguments,
                                    callee: constructor!,
                                    indexShift: 0,
                                    permutation: permutation))));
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
                elementAccessExpressionSyntax
                    .ArgumentList
                    .WithArguments(
                        Reordered(
                            node
                                .ArgumentList
                                .Arguments,
                            elementAccessExpressionSyntax
                                .ArgumentList
                                .Arguments,
                            plannedReorder,
                            (arguments, permutation) =>
                                RewriteArguments(
                                    arguments: arguments,
                                    callee: accessor!,
                                    indexShift: 0,
                                    permutation: permutation))));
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

        if (ReorderForIndexerReference(
                out IMethodSymbol? accessor,
                node) is not { } plannedReorder)
        {
            return elementBindingExpressionSyntax;
        }

        return elementBindingExpressionSyntax
            .WithArgumentList(
                elementBindingExpressionSyntax
                    .ArgumentList
                    .WithArguments(
                        Reordered(
                            node
                                .ArgumentList
                                .Arguments,
                            elementBindingExpressionSyntax
                                .ArgumentList
                                .Arguments,
                            plannedReorder,
                            (arguments, permutation) =>
                                RewriteArguments(
                                    arguments: arguments,
                                    callee: accessor!,
                                    indexShift: 0,
                                    permutation: permutation))));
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

        if (ReorderForIndexerReference(
                out IMethodSymbol? accessor,
                node) is not { } plannedReorder)
        {
            return implicitElementAccessSyntax;
        }

        return implicitElementAccessSyntax
            .WithArgumentList(
                implicitElementAccessSyntax
                    .ArgumentList
                    .WithArguments(
                        Reordered(
                            node
                                .ArgumentList
                                .Arguments,
                            implicitElementAccessSyntax
                                .ArgumentList
                                .Arguments,
                            plannedReorder,
                            (arguments, permutation) =>
                                RewriteArguments(
                                    arguments: arguments,
                                    callee: accessor!,
                                    indexShift: 0,
                                    permutation: permutation))));
    }

    // The planned reorder for a node that binds to an indexer, with the get/set
    // accessor RewriteArguments needs for parameter names — null when the node
    // does not resolve to a planned indexer.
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
                    indexer.OriginalDefinition);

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
                implicitObjectCreationExpressionSyntax
                    .ArgumentList
                    .WithArguments(
                        Reordered(
                            node
                                .ArgumentList
                                .Arguments,
                            implicitObjectCreationExpressionSyntax
                                .ArgumentList
                                .Arguments,
                            plannedReorder,
                            (arguments, permutation) =>
                                RewriteArguments(
                                    arguments: arguments,
                                    callee: constructor!,
                                    indexShift: 0,
                                    permutation: permutation))));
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

    // --- doc-comment crefs -------------------------------------------------------------
    // An explicit-parameter cref names ONE member by its full parameter-type
    // list, so the list must permute exactly like the declaration's. A bare
    // cref (`<see cref="M"/>`) carries no list and needs no rewrite. The
    // doc-comment binder resolves crefs through GetSymbolInfo like any other
    // reference; an unresolved cref (already CS1574 before the reorder) is
    // left untouched.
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
                            node.Parameters!.Parameters,
                            indexerMemberCrefSyntax
                                .Parameters
                                .Parameters,
                            plannedReorder,
                            PermutedCrefParameters)));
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
                invocationExpressionSyntax
                    .ArgumentList
                    .WithArguments(
                        Reordered(
                            node
                                .ArgumentList
                                .Arguments,
                            invocationExpressionSyntax
                                .ArgumentList
                                .Arguments,
                            plannedReorder,
                            (arguments, permutation) =>
                                RewriteArguments(
                                    arguments,
                                    declared,
                                    indexShift,
                                    permutation))));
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
                            (arguments, permutation) =>
                                RewriteArguments(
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

    // --- declarations ------------------------------------------------------------------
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
                iSymbol.OriginalDefinition);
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
                            node.Parameters!.Parameters,
                            nameMemberCrefSyntax
                                .Parameters
                                .Parameters,
                            plannedReorder,
                            PermutedCrefParameters)));
    }

    // The plan permutation for the member a cref names — a method, constructor,
    // or indexer. Same family-root resolution as call sites, so a cref to an
    // override or interface member reorders with its family. The parameter is
    // typed CrefSyntax so the cref-aware GetSymbolInfo overload binds — the
    // SyntaxNode-typed ModelExtensions overload reports no symbol for crefs.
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
                iSymbol.OriginalDefinition);
    }

    // ParameterReorder.Apply moves each element WITH its trivia — right for
    // declarations, where attached comments must travel with their parameter.
    // Inside a cref the space after each comma lexes as LEADING trivia of the
    // next type (doc-comment lexing, not normal code), so a moved element
    // would drag its slot's whitespace along: `(int, string)` reordering to
    // `( string,int)`. Cref trivia is whitespace-only (XML admits no comments
    // there), so each moved element instead ADOPTS the trivia of the slot it
    // lands in, keeping the list's spacing exactly as written.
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
                        parameters[slot].GetLeadingTrivia())
                    .WithTrailingTrivia(
                        parameters[slot].GetTrailingTrivia());
        }

        return SyntaxFactory
            .SeparatedList(
                slotted,
                parameters.GetSeparators());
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
                objectCreationExpressionSyntax
                    .ArgumentList
                    .WithArguments(
                        Reordered(
                            node.ArgumentList!.Arguments,
                            objectCreationExpressionSyntax
                                .ArgumentList
                                .Arguments,
                            plannedReorder,
                            (arguments, permutation) =>
                                RewriteArguments(
                                    arguments: arguments,
                                    callee: constructor!,
                                    indexShift: 0,
                                    permutation: permutation))));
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

        if (ReorderForConstructorCall(
                node,
                out IMethodSymbol? constructor) is not { } plannedReorder)
        {
            return primaryConstructorBaseTypeSyntax;
        }

        return primaryConstructorBaseTypeSyntax
            .WithArgumentList(
                primaryConstructorBaseTypeSyntax
                    .ArgumentList
                    .WithArguments(
                        Reordered(
                            node
                                .ArgumentList
                                .Arguments,
                            primaryConstructorBaseTypeSyntax
                                .ArgumentList
                                .Arguments,
                            plannedReorder,
                            (arguments, permutation) =>
                                RewriteArguments(
                                    arguments: arguments,
                                    callee: constructor!,
                                    indexShift: 0,
                                    permutation: permutation))));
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
                withElementSyntax
                    .ArgumentList
                    .WithArguments(
                        Reordered(
                            node
                                .ArgumentList
                                .Arguments,
                            withElementSyntax
                                .ArgumentList
                                .Arguments,
                            plannedReorder,
                            (arguments, permutation) =>
                                RewriteArguments(
                                    arguments: arguments,
                                    callee: constructor!,
                                    indexShift: 0,
                                    permutation: permutation))));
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
                constructor.OriginalDefinition);
    }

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
                plannedReorder.Permutation);

        var text
            = writtenReordered
                .ToFullString();

        if (!string
            .Equals(
                text,
                written.ToFullString(),
                StringComparison.Ordinal))
        {
            Edits
                .Add(
                    new ReorderEdit(
                        written.FullSpan,
                        plannedReorder.FamilyKey,
                        text,
                        MovedElements(
                            written,
                            writtenReordered)));
        }

        return reorder(
            visited,
            plannedReorder.Permutation);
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
                        (element, index) =>
                            element
                                .ReplaceToken(
                                    element.GetFirstToken(),
                                    element
                                        .GetFirstToken()
                                        .WithAdditionalAnnotations(
                                            new SyntaxAnnotation(
                                                ElementAnchor,
                                                index
                                                    .ToString(
                                                        CultureInfo.InvariantCulture))))),
                written.GetSeparators());

    private static List<MovedElement> MovedElements<T>(
        SeparatedSyntaxList<T> written,
        SeparatedSyntaxList<T> writtenReordered)
        where T : SyntaxNode
        => writtenReordered
            .SelectMany(element => element.GetAnnotatedTokens(ElementAnchor))
            .Select(
                anchor =>
                    new MovedElement(
                        written[int.Parse(anchor.GetAnnotations(ElementAnchor).Single().Data!, CultureInfo.InvariantCulture)].Span,
                        anchor.SpanStart - writtenReordered.FullSpan.Start))
            .ToList();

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
            = _argumentSlots
                .Bind(
                    arguments,
                    callee,
                    indexShift);

        if (bindings is null)
        {
            // A binding could not be resolved confidently — leave the call untouched.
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

    /// <summary>
    /// Re-emits the call's arguments in new-parameter order, naming every argument that
    /// is not a trailing <c>params</c> argument. Named binding is order-independent, so
    /// the call stays correct whatever the new declaration order is.
    /// </summary>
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
                        bindings[argIndex].Argument,
                        callee.Parameters[bindings[argIndex].ParameterIndex].Name)
                    : arguments[argIndex];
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
                syntaxNodeOrTokenList.Count);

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
