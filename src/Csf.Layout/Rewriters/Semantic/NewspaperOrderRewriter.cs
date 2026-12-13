using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Applies spec § 4.7 step 3 — the <em>newspaper rule</em> — to the methods
/// section of each type. This is the semantic refinement of the syntactic
/// <see cref="MemberReorderRewriter"/>: it runs <em>after</em> that kind-grouping
/// pass and reorders only the methods group, leaving every other member-kind
/// group exactly where the syntactic reorder placed it.
/// </summary>
/// <remarks>
/// <para>
/// THE RULE. Non-<c>private</c> methods (public / protected / internal /
/// protected internal) are the newspaper "entry points"; they are ordered
/// <em>alphabetically</em>. Walking the entry points in that alphabetical order,
/// each is emitted, then — depth-first, in <em>first-use order</em> (the order
/// calls appear in the body) — every <c>private</c> method it transitively calls
/// that has not yet been emitted. So each public method is immediately followed
/// by the private helper(s) it uses, caller-before-callee. A private helper
/// reachable from several entry points is emitted under the <em>first</em>
/// (alphabetically-first) entry point that reaches it. Private methods reachable
/// from no entry point are emitted at the end of the methods group,
/// alphabetically (each still trailed by its own not-yet-emitted callees).
/// </para>
/// <para>
/// FAMILY AWARENESS. A method that overrides / implements / is virtual /
/// abstract — i.e. a signature-family member — is reordered only when the family
/// is <em>owned</em>: its family root is itself in the formatted source set. A
/// method whose family root lives in metadata (e.g. an <c>override</c> of
/// <see cref="object.ToString"/>) is <em>pinned</em> to its original method slot;
/// the freely-owned methods are newspaper-ordered around it. A <c>partial</c>
/// method is always owned — <c>partial</c> is a source-only concept.
/// </para>
/// <para>
/// INITIALIZER GUARD. The syntactic <see cref="MemberReorderRewriter"/> skips any
/// type whose field/property initializer references a sibling member (reordering
/// could change initializer evaluation order). This pass honours the same skip.
/// </para>
/// </remarks>
public sealed class NewspaperOrderRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public NewspaperOrderRewriter(
        SemanticModel model)
    {
        ArgumentNullException
            .ThrowIfNull(
                model);

        _model
            = model;
    }

    /// <summary>
    /// Appends the private helpers reachable from no entry point — alphabetically,
    /// each still trailed by its own not-yet-emitted private callees.
    /// </summary>
    private void AppendOrphans(
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>>
            calleesOf,
        HashSet<IMethodSymbol> emitted,
        List<MethodDeclarationSyntax> ordered,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax>
            privateBySymbol,
        List<MethodDeclarationSyntax> privates)
    {
        IEnumerable<MethodDeclarationSyntax> orphanRoots
            = privates
                .Where(
                    method =>
                        SymbolOf(
                            method) is { } symbol
                        && !emitted
                            .Contains(
                                symbol))
                .OrderBy(
                    method =>
                        method
                            .Identifier
                            .ValueText,
                    StringComparer.Ordinal);

        foreach (MethodDeclarationSyntax orphan in orphanRoots)
        {
            if (SymbolOf(orphan) is not { } orphanSymbol
                || !emitted
                    .Add(
                        orphanSymbol))
            {
                continue;
            }

            ordered
                .Add(
                    orphan);

            EmitHelperSubtree(
                calleesOf,
                orphan,
                emitted,
                ordered,
                privateBySymbol);
        }
    }

    private IMethodSymbol? SymbolOf(
        MethodDeclarationSyntax method)
        => _model
            .GetDeclaredSymbol(
                method);

    /// <summary>
    /// Depth-first emits the not-yet-emitted private helpers <paramref name="caller"/>
    /// reaches, in the first-use order they appear in <paramref name="caller"/>'s
    /// body, so a helper's own helpers trail it.
    /// </summary>
    private void EmitHelperSubtree(
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>>
            calleesOf,
        MethodDeclarationSyntax caller,
        HashSet<IMethodSymbol> emitted,
        List<MethodDeclarationSyntax> ordered,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax>
            privateBySymbol)
    {
        if (SymbolOf(
                caller) is not { } callerSymbol)
        {
            return;
        }

        foreach (IMethodSymbol calleeSymbol in CalleesOrEmpty(
                calleesOf,
                callerSymbol))
        {
            if (!privateBySymbol
                .TryGetValue(
                    calleeSymbol,
                    out MethodDeclarationSyntax? helper))
            {
                continue;
            }

            if (!emitted
                .Add(
                    calleeSymbol))
            {
                continue;
            }

            ordered
                .Add(
                    helper);

            EmitHelperSubtree(
                calleesOf,
                helper,
                emitted,
                ordered,
                privateBySymbol);
        }
    }

    private static IEnumerable<IMethodSymbol> CalleesOrEmpty(
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>>
            calleesOf,
        IMethodSymbol caller)
        => calleesOf
            .TryGetValue(
                caller,
                out IReadOnlyList<IMethodSymbol>? callees)
            ? callees
            : [];

    /// <summary>
    /// Reorders the methods of <paramref name="members"/> by
    /// <paramref name="permutation"/>, leaving every non-method member in place.
    /// </summary>
    private static SyntaxList<MemberDeclarationSyntax> ApplyPermutation(
        SyntaxList<MemberDeclarationSyntax> members,
        List<int> permutation)
    {
        var methods
            = members
                .OfType<MethodDeclarationSyntax>()
                .ToList();

        if (methods.Count != permutation.Count
            || IsIdentity(permutation))
        {
            return members;
        }

        var ordered
            = permutation
                .Select(originalIndex => methods[originalIndex])
                .ToList();

        return SpliceMethods(
            members,
            ordered);
    }

    private static bool IsIdentity(
        List<int> permutation)
    {
        for (
            int position = 0;
            position < permutation.Count;
            position++)
        {
            if (permutation[position] != position)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Replaces the methods in <paramref name="members"/> — in their original
    /// slot positions — with <paramref name="ordered"/>, leaving non-method
    /// members exactly where they were.
    /// </summary>
    private static SyntaxList<MemberDeclarationSyntax> SpliceMethods(
        SyntaxList<MemberDeclarationSyntax> members,
        List<MethodDeclarationSyntax> ordered)
    {
        List<MemberDeclarationSyntax> result
            = new(
                members.Count);

        var nextMethod
            = 0;

        foreach (MemberDeclarationSyntax member in members)
        {
            result
                .Add(
                    member is MethodDeclarationSyntax
                        ? ordered[nextMethod++]
                        : member);
        }

        return SyntaxFactory
            .List(
                result);
    }

    /// <summary>
    /// Maps each method symbol to the private helper symbols it directly invokes,
    /// in the first-use order those calls appear in the method body.
    /// </summary>
    private Dictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> BuildCallGraph(
        List<MethodDeclarationSyntax> methods,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax>
            privateBySymbol)
    {
        Dictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> calleesOf
            = new(
                SymbolEqualityComparer.Default);

        // The simple names of the private sibling helpers. An invocation can only
        // resolve to one of them when its invoked name is in this set — pre-filtering
        // on that cheap string check skips the costly per-invocation GetSymbolInfo
        // (which binds the whole call, doing overload resolution) for every call to
        // anything other than a private sibling.
        HashSet<string> privateNames
            = new(
                StringComparer.Ordinal);

        foreach (IMethodSymbol privateSymbol in privateBySymbol
                .Keys)
        {
            privateNames
                .Add(
                    privateSymbol.Name);
        }

        foreach (MethodDeclarationSyntax method in methods)
        {
            if (SymbolOf(
                    method) is not { } methodSymbol)
            {
                continue;
            }

            calleesOf[methodSymbol]
                = DirectPrivateCallees(
                    method,
                    privateBySymbol,
                    privateNames);
        }

        return calleesOf;
    }

    /// <summary>
    /// The private helpers <paramref name="method"/> directly invokes, in the
    /// document order the calls appear in the body — i.e. first-use order.
    /// </summary>
    private List<IMethodSymbol> DirectPrivateCallees(
        MethodDeclarationSyntax method,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax>
            privateBySymbol,
        HashSet<string> privateNames)
    {
        List<IMethodSymbol> callees
            = new();

        HashSet<IMethodSymbol> seen
            = new(
                SymbolEqualityComparer.Default);

        foreach (InvocationExpressionSyntax invocation in method
                .DescendantNodes()
                .OfType<InvocationExpressionSyntax>())
        {
            if (!InvokedNameCouldBePrivate(
                invocation,
                privateNames))
            {
                continue;
            }

            if (_model
                    .GetSymbolInfo(
                        invocation)
                    .Symbol is not IMethodSymbol invoked)
            {
                continue;
            }

            var iMethodSymbol
                = invoked
                    .OriginalDefinition;

            if (privateBySymbol
                    .ContainsKey(
                        iMethodSymbol)
                && seen
                    .Add(
                        iMethodSymbol))
            {
                callees
                    .Add(
                        iMethodSymbol);
            }
        }

        return callees;
    }

    /// <summary>
    /// True when the invoked call <em>could</em> resolve to one of the private
    /// sibling helpers — the cheap syntactic pre-check that gates the semantic
    /// <c>GetSymbolInfo</c>. This is a deliberate strict <em>superset</em> of the
    /// real condition: it may only ever let through a call the semantic check
    /// would also process, never exclude one. So the only calls it filters out
    /// are those whose invoked simple name is <em>definitely known</em> and
    /// definitely not a private sibling. When the invoked simple name cannot be
    /// determined from syntax (an unusual receiver shape), the call is kept and
    /// <c>GetSymbolInfo</c> still runs — correctness over the prefilter speedup.
    /// A private sibling helper may be invoked bare (<c>Foo()</c>), instance-
    /// qualified (<c>this.Foo()</c>, <c>a.b.Foo()</c>) or — for a
    /// <c>private static</c> helper — type-qualified (<c>C.Foo()</c>,
    /// <c>X.Y.Foo()</c>); every one of those carries the simple name in a
    /// determinable position.
    /// </summary>
    private static bool InvokedNameCouldBePrivate(
        InvocationExpressionSyntax invocation,
        HashSet<string> privateNames)
    {
        var simpleName
            = InvokedSimpleName(
                invocation.Expression);

        // Undeterminable name → keep the call (conservative); a definite name
        // not among the private siblings → safe to skip GetSymbolInfo.
        return simpleName is null
            || privateNames
                .Contains(
                    simpleName);
    }

    /// <summary>
    /// The simple (unqualified) method name an invocation expression names, when
    /// it can be determined from syntax alone — the identifier of a bare call
    /// (<c>Foo()</c> / <c>Foo&lt;T&gt;()</c>), the trailing <c>.Name</c> segment
    /// of any member access (<c>a.b.Foo</c>, <c>this.Foo</c>, <c>C.Foo</c>,
    /// <c>X.Y.Foo</c>) regardless of receiver shape, or the <c>.Name</c> of a
    /// conditional-access member binding (<c>?.Foo()</c>). Returns
    /// <see langword="null"/> only when the invoked name cannot be determined —
    /// e.g. a parenthesized or invocation-result receiver, or a delegate value —
    /// in which case the caller must fall back to the semantic check.
    /// </summary>
    private static string? InvokedSimpleName(
        ExpressionSyntax expression)
        => expression switch
        {
            SimpleNameSyntax simpleName =>
                simpleName
                    .Identifier
                    .ValueText,
            MemberAccessExpressionSyntax
            {
                Name: SimpleNameSyntax memberAccessName
            } =>
                memberAccessName
                    .Identifier
                    .ValueText,
            MemberBindingExpressionSyntax
            {
                Name: SimpleNameSyntax memberBindingName
            } =>
                memberBindingName
                    .Identifier
                    .ValueText,
            _ => null,
        };

    /// <summary>
    /// Mirrors <c>MemberReorderRewriter.HasCrossReferencingInitializer</c>: true
    /// when any field/property initializer references a sibling member's name.
    /// </summary>
    private static bool HasCrossReferencingInitializer(
        SyntaxList<MemberDeclarationSyntax> members)
    {
        HashSet<string> siblingNames
            = new(
                members
                    .SelectMany(
                        MemberNames),
                StringComparer.Ordinal);

        return members
            .SelectMany(
                InitializersOf)
            .SelectMany(
                initializer =>
                    initializer
                        .DescendantNodesAndSelf()
                        .OfType<IdentifierNameSyntax>())
            .Any(
                identifier =>
                    siblingNames
                        .Contains(
                            identifier
                                .Identifier
                                .ValueText));
    }

    private static bool ImplementsAnInterfaceMember(
        IMethodSymbol method)
    {
        var iNamedTypeSymbol
            = method
                .ContainingType;

        foreach (INamedTypeSymbol interfaceType in iNamedTypeSymbol
                .AllInterfaces)
        {
            // Only an interface member of the SAME NAME can be implicitly
            // implemented by this method — pre-filtering on the cheap name check
            // avoids the costly FindImplementationForInterfaceMember call for the
            // overwhelming majority of interface members.
            foreach (ISymbol interfaceMember in interfaceType
                    .GetMembers(
                        method.Name))
            {
                if (interfaceMember is IMethodSymbol interfaceMethod
                    && SymbolEqualityComparer
                        .Default
                        .Equals(
                            iNamedTypeSymbol
                                .FindImplementationForInterfaceMember(
                                    interfaceMethod),
                            method))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private Dictionary<IMethodSymbol, MethodDeclarationSyntax> IndexBySymbol(
        List<MethodDeclarationSyntax> methods)
    {
        Dictionary<IMethodSymbol, MethodDeclarationSyntax> index
            = new(
                SymbolEqualityComparer.Default);

        foreach (MethodDeclarationSyntax method in methods)
        {
            if (SymbolOf(
                    method) is { } symbol)
            {
                index[symbol]
                    = method;
            }
        }

        return index;
    }

    private static IEnumerable<ExpressionSyntax> InitializersOf(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field =>
                field
                    .Declaration
                    .Variables
                    .Where(variable => variable.Initializer is not null)
                    .Select(variable => variable.Initializer!.Value),
            PropertyDeclarationSyntax
            {
                Initializer: not null
            } property => [
                property
                    .Initializer
                    .Value
            ],
            _ => [],
        };

    private static bool IsExposed(
        MethodDeclarationSyntax method)
        => !method
            .Modifiers
            .Any(modifier => modifier.IsKind(SyntaxKind.PrivateKeyword));

    // A signature-family member: it overrides, is overridable (virtual/abstract),
    // or implements an interface member (implicitly or explicitly).
    private static bool IsFamilyMember(
        IMethodSymbol method)
        => method
            .IsOverride
            || method
                .IsVirtual
            || method
                .IsAbstract
            || method.ExplicitInterfaceImplementations.Length > 0
            || ImplementsAnInterfaceMember(
                method);

    /// <summary>
    /// True when <paramref name="method"/> belongs to a signature family the
    /// formatted set does not fully own — its family root lives in metadata.
    /// Such a method is pinned to its original slot. A <c>partial</c> method is
    /// never pinned (<c>partial</c> is a source-only concept, so both parts are
    /// always in the set).
    /// </summary>
    private bool IsFamilyPinned(
        MethodDeclarationSyntax method)
    {
        if (SymbolOf(
                method) is not { } symbol)
        {
            // An unresolved symbol cannot be reasoned about — pin it, the safe
            // choice (correctness over coverage).
            return true;
        }

        if (!IsFamilyMember(
            symbol))
        {
            return false;
        }

        var iMethodSymbol
            = ParameterReorder
                .FamilyRootOf(
                    symbol);

        return !ParameterReorder
            .IsInSource(
                iMethodSymbol);
    }

    private static IEnumerable<string> MemberNames(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field =>
                field
                    .Declaration
                    .Variables
                    .Select(
                        variable =>
                            variable
                                .Identifier
                                .ValueText),
            EventFieldDeclarationSyntax @event =>
                @event
                    .Declaration
                    .Variables
                    .Select(
                        variable =>
                            variable
                                .Identifier
                                .ValueText),
            EventDeclarationSyntax @event => [
                @event
                    .Identifier
                    .ValueText
            ],
            PropertyDeclarationSyntax property => [
                property
                    .Identifier
                    .ValueText
            ],
            MethodDeclarationSyntax method => [
                method
                    .Identifier
                    .ValueText
            ],
            BaseTypeDeclarationSyntax type => [
                type
                    .Identifier
                    .ValueText
            ],
            DelegateDeclarationSyntax @delegate => [
                @delegate
                    .Identifier
                    .ValueText
            ],
            _ => [],
        };

    /// <summary>
    /// Computes the newspaper ordering as a permutation of method indices —
    /// position <c>i</c> holds the original method index that should occupy the
    /// <c>i</c>-th method slot. The permutation is derived from the <em>original</em>
    /// members so all symbol queries hit the tree the model is bound to; it is
    /// then applied to the post-<c>base.Visit</c> members, whose method count and
    /// non-method slot positions are unchanged.
    /// </summary>
    private List<int> MethodPermutationFor(
        SyntaxList<MemberDeclarationSyntax> originalMembers)
    {
        var methods
            = originalMembers
                .OfType<MethodDeclarationSyntax>()
                .ToList();

        // No reorder when there is nothing to reorder, or when a sibling-
        // referencing initializer makes any reorder unsafe (the § 4.7 guard).
        if (methods.Count < 2
            || HasCrossReferencingInitializer(originalMembers)
            || PreprocessorTrivia
                .AnyMemberCarriesDirective(
                    originalMembers))
        {
            return Enumerable
                .Range(
                    0,
                    methods.Count)
                .ToList();
        }

        Dictionary<MethodDeclarationSyntax, int> indexOfMethod
            = new();

        for (
            int methodIndex = 0;
            methodIndex < methods.Count;
            methodIndex++)
        {
            indexOfMethod[methods[methodIndex]]
                = methodIndex;
        }

        return NewspaperOrder(
            methods)
            .Select(method => indexOfMethod[method])
            .ToList();
    }

    /// <summary>
    /// Produces the newspaper-ordered method sequence. Family-pinned methods (a
    /// signature family the formatted set does not fully own) stay at their
    /// original method-slot index; the freely-owned methods are newspaper-ordered
    /// — exposed methods alphabetically, each trailed by its private helper
    /// sub-tree in first-use order — and fill the remaining slots in that order.
    /// </summary>
    private List<MethodDeclarationSyntax> NewspaperOrder(
        List<MethodDeclarationSyntax> methods)
    {
        Dictionary<int, MethodDeclarationSyntax> pinnedAt
            = new();

        List<MethodDeclarationSyntax> free
            = new();

        for (
            int slot = 0;
            slot < methods.Count;
            slot++)
        {
            if (IsFamilyPinned(methods[slot]))
            {
                pinnedAt[slot]
                    = methods[slot];
            }
            else
            {
                free
                    .Add(
                        methods[slot]);
            }
        }

        var freeOrdered
            = NewspaperOrderOfFree(
                free);

        // Splice the free sequence around the pinned methods' fixed slots.
        List<MethodDeclarationSyntax> ordered
            = new(
                methods.Count);

        var nextFree
            = 0;

        for (
            int slot = 0;
            slot < methods.Count;
            slot++)
        {
            if (pinnedAt.TryGetValue(slot, out MethodDeclarationSyntax? pinned))
            {
                ordered
                    .Add(
                        pinned);
            }
            else
            {
                ordered
                    .Add(
                        freeOrdered[nextFree++]);
            }
        }

        return ordered;
    }

    /// <summary>
    /// The newspaper ordering of the freely-orderable methods: exposed methods
    /// alphabetically, each trailed by the private-helper sub-tree it reaches,
    /// then orphan privates alphabetically at the tail.
    /// </summary>
    private List<MethodDeclarationSyntax> NewspaperOrderOfFree(
        List<MethodDeclarationSyntax> free)
    {
        var exposed
            = free
                .Where(
                    IsExposed)
                .OrderBy(
                    method =>
                        method
                            .Identifier
                            .ValueText,
                    StringComparer.Ordinal)
                .ToList();

        var privates
            = free
                .Where(method => !IsExposed(method))
                .ToList();

        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax>
            privateBySymbol
                = IndexBySymbol(
                    privates);

        var calleesOf
            = BuildCallGraph(
                free,
                privateBySymbol);

        List<MethodDeclarationSyntax> ordered
            = new(
                free.Count);

        HashSet<IMethodSymbol> emitted
            = new(
                SymbolEqualityComparer.Default);

        // Walk entry points alphabetically; each is emitted, then the not-yet-
        // emitted private helpers it transitively reaches, depth-first in
        // first-use order. The first entry point to reach a helper claims it.
        foreach (MethodDeclarationSyntax entryPoint in exposed)
        {
            ordered
                .Add(
                    entryPoint);

            EmitHelperSubtree(
                calleesOf,
                entryPoint,
                emitted,
                ordered,
                privateBySymbol);
        }

        AppendOrphans(
            calleesOf,
            emitted,
            ordered,
            privateBySymbol,
            privates);

        return ordered;
    }

    public override SyntaxNode? VisitClassDeclaration(
        ClassDeclarationSyntax node)
    {
        var permutation
            = MethodPermutationFor(
                node.Members);

        var classDeclarationSyntax
            = (ClassDeclarationSyntax)base
                .VisitClassDeclaration(
                    node)!;

        return classDeclarationSyntax
            .WithMembers(
                ApplyPermutation(
                    classDeclarationSyntax.Members,
                    permutation));
    }

    public override SyntaxNode? VisitExtensionBlockDeclaration(
        ExtensionBlockDeclarationSyntax node)
    {
        var permutation
            = MethodPermutationFor(
                node.Members);

        var extensionBlockDeclarationSyntax
            = (ExtensionBlockDeclarationSyntax)base
                .VisitExtensionBlockDeclaration(
                    node)!;

        return extensionBlockDeclarationSyntax
            .WithMembers(
                ApplyPermutation(
                    extensionBlockDeclarationSyntax.Members,
                    permutation));
    }

    public override SyntaxNode? VisitInterfaceDeclaration(
        InterfaceDeclarationSyntax node)
    {
        // An interface's members are all part of a family rooted in the interface
        // itself; they have no private helpers and no entry-point split, so the
        // newspaper rule never reorders them — recurse for nested types only.
        return base
            .VisitInterfaceDeclaration(
                node);
    }

    public override SyntaxNode? VisitRecordDeclaration(
        RecordDeclarationSyntax node)
    {
        var permutation
            = MethodPermutationFor(
                node.Members);

        var recordDeclarationSyntax
            = (RecordDeclarationSyntax)base
                .VisitRecordDeclaration(
                    node)!;

        return recordDeclarationSyntax
            .WithMembers(
                ApplyPermutation(
                    recordDeclarationSyntax.Members,
                    permutation));
    }

    public override SyntaxNode? VisitStructDeclaration(
        StructDeclarationSyntax node)
    {
        var permutation
            = MethodPermutationFor(
                node.Members);

        var structDeclarationSyntax
            = (StructDeclarationSyntax)base
                .VisitStructDeclaration(
                    node)!;

        return structDeclarationSyntax
            .WithMembers(
                ApplyPermutation(
                    structDeclarationSyntax.Members,
                    permutation));
    }

    public override SyntaxNode? VisitUnionDeclaration(
        UnionDeclarationSyntax node)
    {
        var permutation
            = MethodPermutationFor(
                node.Members);

        var unionDeclarationSyntax
            = (UnionDeclarationSyntax)base
                .VisitUnionDeclaration(
                    node)!;

        return unionDeclarationSyntax
            .WithMembers(
                ApplyPermutation(
                    unionDeclarationSyntax.Members,
                    permutation));
    }
}
