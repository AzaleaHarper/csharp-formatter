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
/// uses appear in the body) — every <c>private</c> method it transitively uses (calls,
/// or passes as a method group) that has not yet been emitted. So each public method is immediately followed
/// by the private helper(s) it uses, caller-before-callee. A private helper
/// reachable from several entry points is emitted under the <em>last</em> of them,
/// so every method that uses it sits above it (spec § 4.7: "after the lexically last
/// exposed caller"; one that reaches it through other helpers counts as a caller). Private methods reachable
/// from no entry point are emitted at the end of the methods group,
/// alphabetically (each still trailed by its own not-yet-emitted callees).
/// </para>
/// <para>
/// FAMILIES DO NOT MATTER. A method that overrides or implements another (an
/// <c>override</c> of <see cref="object.ToString"/>, an interface method) is ordered
/// like any other method: moving a declaration within its type changes no call and no
/// override. Such methods used to keep their slot whenever the compilation could
/// resolve the member they override or implement, which made the order depend on the
/// references at hand: the same class came out in one order on .NET 9 and in another on
/// .NET 11, whose shared framework carries the Microsoft.Extensions abstractions, and
/// the private helpers of a method kept in its slot lost their place after it. Only a
/// method whose own symbol cannot be resolved keeps its original slot.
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
                _ => true,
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
    /// reaches that <paramref name="belongsHere"/> accepts, in the first-use order they
    /// appear in <paramref name="caller"/>'s body, so a helper's own helpers trail it.
    /// </summary>
    private void EmitHelperSubtree(
        Func<IMethodSymbol, bool> belongsHere,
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
                        out MethodDeclarationSyntax? helper)
                || !belongsHere(calleeSymbol))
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
                belongsHere,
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
    /// Maps each method symbol to the private helper symbols it directly uses (calls
    /// or passes as a method group), in the first-use order they appear in the method.
    /// </summary>
    private Dictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> BuildCallGraph(
        List<MethodDeclarationSyntax> methods,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax>
            privateBySymbol)
    {
        Dictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> calleesOf
            = new(
                SymbolEqualityComparer.Default);

        // The simple names of the private sibling helpers. A name can only refer to
        // one of them when it is in this set — checking that cheap string first skips
        // the costly GetSymbolInfo (which binds the whole call around the name, doing
        // overload resolution) for every other name.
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
    /// The private helpers <paramref name="method"/> uses, in the document order they
    /// first appear in it: first-use order. A helper is used when the method names it,
    /// whether it calls it (<c>Foo()</c>, <c>this.Foo()</c>, <c>x?.Foo()</c>) or passes it as
    /// a method group (<c>items.Where(IsValid)</c>, <c>Changed += OnChanged</c>); a name
    /// inside <c>nameof</c> is not a use. A name the compiler cannot bind to one method (a
    /// call whose argument has a type that does not resolve, or a compilation without
    /// references) counts for each private method it could be, so what the compilation
    /// can resolve does not decide where a helper goes.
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

        foreach (SimpleNameSyntax name in method
                .DescendantNodes()
                .OfType<SimpleNameSyntax>())
        {
            if (!privateNames
                    .Contains(
                        name
                            .Identifier
                            .ValueText)
                || IsInsideNameOf(name))
            {
                continue;
            }

            foreach (IMethodSymbol used in MethodsNamed(
                    _model
                        .GetSymbolInfo(
                            name)))
            {
                var iMethodSymbol
                    = used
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
        }

        return callees;
    }

    /// <summary>
    /// True when <paramref name="name"/> is inside a <c>nameof</c>, which names a method
    /// without using it.
    /// </summary>
    private static bool IsInsideNameOf(
        SimpleNameSyntax name)
        => name
            .Ancestors()
            .OfType<InvocationExpressionSyntax>()
            .Any(
                invocation =>
                    invocation
                        .Expression is IdentifierNameSyntax
                    {
                        Identifier.ValueText: "nameof"
                    });

    /// <summary>
    /// The method a name binds to or, when the compiler cannot bind it to one, each
    /// method it could be.
    /// </summary>
    private static IEnumerable<IMethodSymbol> MethodsNamed(
        SymbolInfo symbolInfo)
        => symbolInfo
            .Symbol is IMethodSymbol method
            ? [
                method
            ]
            : symbolInfo
                .CandidateSymbols
                .OfType<IMethodSymbol>();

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

    /// <summary>
    /// Maps each private helper an entry point reaches, directly or through other
    /// helpers, to the last of <paramref name="entryPoints"/> that reaches it.
    /// </summary>
    private Dictionary<IMethodSymbol, MethodDeclarationSyntax> LastReacherOf(
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>>
            calleesOf,
        List<MethodDeclarationSyntax> entryPoints,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax>
            privateBySymbol)
    {
        Dictionary<IMethodSymbol, MethodDeclarationSyntax> lastReacherOf
            = new(
                SymbolEqualityComparer.Default);

        foreach (MethodDeclarationSyntax entryPoint in entryPoints)
        {
            if (SymbolOf(
                    entryPoint) is not { } entrySymbol)
            {
                continue;
            }

            HashSet<IMethodSymbol> reached
                = new(
                    SymbolEqualityComparer.Default);

            Stack<IMethodSymbol> pending
                = new();

            pending
                .Push(
                    entrySymbol);

            while (pending.TryPop(out IMethodSymbol? method))
            {
                foreach (IMethodSymbol callee in CalleesOrEmpty(
                        calleesOf,
                        method))
                {
                    if (privateBySymbol
                            .ContainsKey(
                                callee)
                        && reached
                            .Add(
                                callee))
                    {
                        lastReacherOf[callee]
                            = entryPoint;

                        pending
                            .Push(
                                callee);
                    }
                }
            }
        }

        return lastReacherOf;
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
    /// Produces the newspaper-ordered method sequence. A method whose symbol cannot be
    /// resolved stays at its original method-slot index; every other method is
    /// newspaper-ordered — exposed methods alphabetically, each trailed by its private
    /// helper sub-tree in first-use order — and they fill the remaining slots in that
    /// order.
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
            if (SymbolOf(
                    methods[slot]) is null)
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

        // Walk entry points alphabetically; each is emitted, then the private
        // helpers it is the last entry point to reach, depth-first in first-use
        // order. Every helper on a path from an entry point to one it owns is
        // owned by it too, so the walk passes by no helper of its own.
        var lastReacherOf
            = LastReacherOf(
                calleesOf,
                exposed,
                privateBySymbol);

        foreach (MethodDeclarationSyntax entryPoint in exposed)
        {
            ordered
                .Add(
                    entryPoint);

            EmitHelperSubtree(
                helper =>
                    lastReacherOf
                        .TryGetValue(
                            helper,
                            out MethodDeclarationSyntax? reacher)
                    && reacher == entryPoint,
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
