using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Applies the newspaper rule (spec § 7 step 3) to the methods group of each type: methods that
/// are not strictly <c>private</c> first, alphabetically, each followed depth-first in first-use
/// order by the private helpers it is the last to reach; the helpers no method uses last,
/// alphabetically, each with its own helpers.
/// </summary>
/// <remarks>
/// <para>
/// This is the semantic refinement of the syntactic <see cref="MemberReorderRewriter"/>: it runs
/// after that kind-grouping pass and moves only methods, and it honours the same skip for a type
/// whose initializer references a sibling member.
/// </para>
/// <para>
/// A method that overrides or implements another is ordered like any other: moving a
/// declaration within its type changes no call and no override, and pinning such methods would
/// make the order depend on which references the compilation could resolve. A method whose
/// own symbol cannot be resolved keeps its slot.
/// </para>
/// <para>
/// So does a helper the compilation cannot tell from a namesake at some use (an overload chosen
/// by a type it does not know, a member of a receiver it cannot resolve), together with every
/// helper such a one reaches: a lone file binds against the base class library alone, and the
/// order of a file must not depend on how much of it the compilation can see (spec § 7 step 3).
/// A kept method stays at the slot it was written in, which the kind-grouping pass records on
/// it (<see cref="MemberReorderRewriter.WrittenMethodSlotKind"/>). The other methods order
/// around the kept ones and come out as they would with the whole project loaded, since no
/// kept helper leads to a free one.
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

    public override SyntaxNode? VisitClassDeclaration(
        ClassDeclarationSyntax node)
    {
        var permutation
            = MethodPermutationFor(
                node
                    .Members);

        var classDeclarationSyntax
            = (ClassDeclarationSyntax)base
                .VisitClassDeclaration(
                    node)!;

        return classDeclarationSyntax
            .WithMembers(
                ApplyPermutation(
                    classDeclarationSyntax
                        .Members,
                    permutation));
    }

    public override SyntaxNode? VisitExtensionBlockDeclaration(
        ExtensionBlockDeclarationSyntax node)
    {
        var permutation
            = MethodPermutationFor(
                node
                    .Members);

        var extensionBlockDeclarationSyntax
            = (ExtensionBlockDeclarationSyntax)base
                .VisitExtensionBlockDeclaration(
                    node)!;

        return extensionBlockDeclarationSyntax
            .WithMembers(
                ApplyPermutation(
                    extensionBlockDeclarationSyntax
                        .Members,
                    permutation));
    }

    public override SyntaxNode? VisitInterfaceDeclaration(
        InterfaceDeclarationSyntax node)
    {
        // Interface members have no private helpers and no entry-point split; only nested types
        // are visited.
        return base
            .VisitInterfaceDeclaration(
                node);
    }

    public override SyntaxNode? VisitRecordDeclaration(
        RecordDeclarationSyntax node)
    {
        var permutation
            = MethodPermutationFor(
                node
                    .Members);

        var recordDeclarationSyntax
            = (RecordDeclarationSyntax)base
                .VisitRecordDeclaration(
                    node)!;

        return recordDeclarationSyntax
            .WithMembers(
                ApplyPermutation(
                    recordDeclarationSyntax
                        .Members,
                    permutation));
    }

    public override SyntaxNode? VisitStructDeclaration(
        StructDeclarationSyntax node)
    {
        var permutation
            = MethodPermutationFor(
                node
                    .Members);

        var structDeclarationSyntax
            = (StructDeclarationSyntax)base
                .VisitStructDeclaration(
                    node)!;

        return structDeclarationSyntax
            .WithMembers(
                ApplyPermutation(
                    structDeclarationSyntax
                        .Members,
                    permutation));
    }

    public override SyntaxNode? VisitUnionDeclaration(
        UnionDeclarationSyntax node)
    {
        var permutation
            = MethodPermutationFor(
                node
                    .Members);

        var unionDeclarationSyntax
            = (UnionDeclarationSyntax)base
                .VisitUnionDeclaration(
                    node)!;

        return unionDeclarationSyntax
            .WithMembers(
                ApplyPermutation(
                    unionDeclarationSyntax
                        .Members,
                    permutation));
    }

    // Position i holds the original method index that takes the i-th method slot. The permutation
    // is computed from the original members, which the model is bound to, and applied to the
    // visited members, whose method count and non-method slots are unchanged.
    private List<int> MethodPermutationFor(
        SyntaxList<MemberDeclarationSyntax> originalMembers)
    {
        var methods
            = originalMembers
                .OfType<MethodDeclarationSyntax>()
                .ToList();

        if (methods.Count < 2
            || HasCrossReferencingInitializer(
                originalMembers)
            || PreprocessorTrivia
                .AnyMemberCarriesDirective(
                    originalMembers))
        {
            return Enumerable
                .Range(
                    0,
                    methods
                        .Count)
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
            .Select(
                method => indexOfMethod[method])
            .ToList();
    }

    // Must mirror MemberReorderRewriter.HasCrossReferencingInitializer: the two passes skip the
    // same types.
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
                initializer => initializer
                    .DescendantNodesAndSelf()
                    .OfType<IdentifierNameSyntax>())
            .Any(
                identifier => siblingNames
                    .Contains(
                        identifier
                            .Identifier
                            .ValueText));
    }

    private static IEnumerable<string> MemberNames(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field => field
                .Declaration
                .Variables
                .Select(
                    variable => variable
                        .Identifier
                        .ValueText),
            EventFieldDeclarationSyntax @event => @event
                .Declaration
                .Variables
                .Select(
                    variable => variable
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

    private static IEnumerable<ExpressionSyntax> InitializersOf(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field => field
                .Declaration
                .Variables
                .Where(
                    variable => variable
                        .Initializer is not null)
                .Select(
                    variable => variable
                        .Initializer!
                        .Value),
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

    // A method whose symbol cannot be resolved keeps its slot, as does a helper beyond the
    // compilation's judgement; the others fill the remaining slots in newspaper order.
    private List<MethodDeclarationSyntax> NewspaperOrder(
        List<MethodDeclarationSyntax> methods)
    {
        var callGraph
            = BuildCallGraph(
                methods,
                IndexBySymbol(
                    methods
                        .Where(
                            method => !IsExposed(
                                method))
                        .ToList()));

        var beyondJudgement
            = HelpersBeyondJudgement(
                callGraph);

        var writtenSlots
            = WrittenSlotsOf(
                methods);

        Dictionary<int, MethodDeclarationSyntax> pinnedAt
            = new();

        List<MethodDeclarationSyntax> free
            = new();

        for (
            int index = 0;
            index < methods.Count;
            index++)
        {
            if (SymbolOf(
                methods[index]) is not { } symbol
                || beyondJudgement
                    .Contains(
                        symbol))
            {
                pinnedAt[writtenSlots[index]]
                    = methods[index];
            }
            else
            {
                free
                    .Add(
                        methods[index]);
            }
        }

        var freeOrdered
            = NewspaperOrderOfFree(
                callGraph
                    .CalleesOf,
                free);

        List<MethodDeclarationSyntax> ordered
            = new(
                methods
                    .Count);

        var nextFree
            = 0;

        for (
            int slot = 0;
            slot < methods.Count;
            slot++)
        {
            if (pinnedAt
                .TryGetValue(
                    slot,
                    out MethodDeclarationSyntax? pinned))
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

    private CallGraph BuildCallGraph(
        List<MethodDeclarationSyntax> methods,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax> privateBySymbol)
    {
        Dictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> calleesOf
            = new(
                SymbolEqualityComparer.Default);

        Dictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>>
            possibleCalleesOf
                = new(
                    SymbolEqualityComparer.Default);

        var privatesNamed
            = PrivatesByName(
                privateBySymbol);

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
                    out List<IMethodSymbol> possibleCallees,
                    privateBySymbol,
                    privatesNamed);

            possibleCalleesOf[methodSymbol]
                = possibleCallees;
        }

        return new CallGraph(
            calleesOf,
            possibleCalleesOf);
    }

    // GetSymbolInfo binds the whole call around a name, overload resolution included, so a cheap
    // name check goes first: only a name in this index can refer to a helper.
    private static Dictionary<string, List<IMethodSymbol>> PrivatesByName(
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax> privateBySymbol)
    {
        Dictionary<string, List<IMethodSymbol>> privatesNamed
            = new(
                StringComparer.Ordinal);

        foreach (IMethodSymbol privateSymbol in privateBySymbol
            .Keys)
        {
            if (!privatesNamed
                .TryGetValue(
                    privateSymbol
                        .Name,
                    out List<IMethodSymbol>? namesakes))
            {
                namesakes
                    = new();

                privatesNamed[privateSymbol.Name]
                    = namesakes;
            }

            namesakes
                .Add(
                    privateSymbol);
        }

        return privatesNamed;
    }

    // A method group (`items.Where(IsValid)`, `Changed += OnChanged`) is a use; a name inside
    // `nameof` is not. A name bound to one method, or left with one candidate (an argument the
    // compilation cannot type), uses that method whatever the compilation knows. One left with
    // several candidates, or with none (a member of a receiver it cannot resolve), may use any
    // private method among them: those are the possible callees, which the order must not rest
    // on.
    private List<IMethodSymbol> DirectPrivateCallees(
        MethodDeclarationSyntax method,
        out List<IMethodSymbol> possibleCallees,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax> privateBySymbol,
        Dictionary<string, List<IMethodSymbol>> privatesNamed)
    {
        List<IMethodSymbol> callees
            = new();

        possibleCallees
            = new();

        HashSet<IMethodSymbol> seen
            = new(
                SymbolEqualityComparer.Default);

        foreach (SimpleNameSyntax name in method
            .DescendantNodes()
            .OfType<SimpleNameSyntax>())
        {
            if (!privatesNamed
                .TryGetValue(
                    name
                        .Identifier
                        .ValueText,
                    out List<IMethodSymbol>? namesakes)
                || IsInsideNameOf(
                    name))
            {
                continue;
            }

            var symbolInfo
                = _model
                    .GetSymbolInfo(
                        name);

            var candidates
                = symbolInfo
                    .CandidateSymbols;

            if (symbolInfo
                .Symbol is not null
                || candidates.Length == 1)
            {
                if ((symbolInfo
                    .Symbol
                    ?? candidates[0]) is IMethodSymbol used
                    && privateBySymbol
                        .ContainsKey(
                            DeclarationOf(
                                used))
                    && seen
                        .Add(
                            DeclarationOf(
                                used)))
                {
                    callees
                        .Add(
                            DeclarationOf(
                                used));
                }

                continue;
            }

            var possible
                = candidates.Length == 0
                    ? namesakes
                    : candidates
                        .OfType<IMethodSymbol>()
                        .Select(
                            DeclarationOf)
                        .Where(
                            privateBySymbol
                                .ContainsKey);

            foreach (IMethodSymbol possibleCallee in possible)
            {
                if (seen
                    .Add(
                        possibleCallee))
                {
                    possibleCallees
                        .Add(
                            possibleCallee);
                }
            }
        }

        return callees;
    }

    private static bool IsInsideNameOf(
        SimpleNameSyntax name)
        => name
            .Ancestors()
            .OfType<InvocationExpressionSyntax>()
            .Any(
                ExpressionShapes.IsNameOf);

    // An extension method called as `s.Helper()` binds to its reduced form, a symbol of its
    // own; the declaration is the method it was reduced from.
    private static IMethodSymbol DeclarationOf(
        IMethodSymbol used)
        => (used
            .ReducedFrom
            ?? used)
            .OriginalDefinition;

    // Every helper beyond judgement is reached from one, so the kept helpers' edges and the
    // edges into them drop out together with their symbols here: the free methods see the graph
    // the whole project would give them.
    private static HashSet<IMethodSymbol> HelpersBeyondJudgement(
        CallGraph callGraph)
    {
        HashSet<IMethodSymbol> beyondJudgement
            = new(
                SymbolEqualityComparer.Default);

        Stack<IMethodSymbol> pending
            = new();

        foreach (IMethodSymbol possible in callGraph
            .PossibleCalleesOf
            .Values
            .SelectMany(
                possibleCallees => possibleCallees))
        {
            if (beyondJudgement
                .Add(
                    possible))
            {
                pending
                    .Push(
                        possible);
            }
        }

        while (pending
            .TryPop(
                out IMethodSymbol? helper))
        {
            foreach (IMethodSymbol reached in CalleesOrEmpty(
                callGraph
                    .CalleesOf,
                helper)
                .Concat(
                    CalleesOrEmpty(
                        callGraph
                            .PossibleCalleesOf,
                        helper)))
            {
                if (beyondJudgement
                    .Add(
                        reached))
                {
                    pending
                        .Push(
                            reached);
                }
            }
        }

        return beyondJudgement;
    }

    // The kind-grouping pass sorts the methods and records each one's written slot; a tree that
    // did not pass through it, or whose slots do not make up a permutation, is in written order
    // already.
    private static int[] WrittenSlotsOf(
        List<MethodDeclarationSyntax> methods)
    {
        var slots
            = new int[methods.Count];

        HashSet<int> taken
            = new();

        for (
            int index = 0;
            index < methods.Count;
            index++)
        {
            if (methods[index]
                .GetAnnotations(
                    MemberReorderRewriter.WrittenMethodSlotKind)
                .FirstOrDefault() is not
            {
                Data: { } data
            }
                || !int
                    .TryParse(
                        data,
                        System
                            .Globalization
                            .NumberStyles
                            .None,
                        System
                            .Globalization
                            .CultureInfo
                            .InvariantCulture,
                        out int slot)
                || slot >= methods.Count
                || !taken
                    .Add(
                        slot))
            {
                return Enumerable
                    .Range(
                        0,
                        methods
                            .Count)
                    .ToArray();
            }

            slots[index]
                = slot;
        }

        return slots;
    }

    private List<MethodDeclarationSyntax> NewspaperOrderOfFree(
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> calleesOf,
        List<MethodDeclarationSyntax> free)
    {
        var exposed
            = free
                .Where(
                    IsExposed)
                .OrderBy(
                    method => method
                        .Identifier
                        .ValueText,
                    StringComparer.Ordinal)
                .ToList();

        var privates
            = free
                .Where(
                    method => !IsExposed(
                        method))
                .ToList();

        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax>
            privateBySymbol
                = IndexBySymbol(
                    privates);

        List<MethodDeclarationSyntax> ordered
            = new(
                free
                    .Count);

        HashSet<IMethodSymbol> emitted
            = new(
                SymbolEqualityComparer.Default);

        EmitEachWithItsHelpers(
            calleesOf,
            emitted,
            exposed,
            ordered,
            privateBySymbol);

        AppendOrphans(
            calleesOf,
            emitted,
            ordered,
            privateBySymbol,
            privates);

        return ordered;
    }

    private static bool IsExposed(
        MethodDeclarationSyntax method)
        => !method
            .Modifiers
            .Any(
                modifier => modifier
                    .IsKind(
                        SyntaxKind.PrivateKeyword));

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

    // An orphan is a helper no entry point reaches that no other such helper reaches either, or
    // the first member of a cycle nothing outside it reaches; the orphans come alphabetically, each
    // followed by the helpers it is the last to reach, as the entry points are. Every unreached
    // helper is reached from an orphan, so none is left behind.
    private void AppendOrphans(
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> calleesOf,
        HashSet<IMethodSymbol> emitted,
        List<MethodDeclarationSyntax> ordered,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax> privateBySymbol,
        List<MethodDeclarationSyntax> privates)
    {
        var unreached
            = privates
                .Where(
                    method => SymbolOf(
                        method) is { } symbol
                        && !emitted
                            .Contains(
                                symbol))
                .OrderBy(
                    method => method
                        .Identifier
                        .ValueText,
                    StringComparer.Ordinal)
                .ToList();

        Dictionary<IMethodSymbol, HashSet<IMethodSymbol>> reaches
            = new(
                SymbolEqualityComparer.Default);

        Dictionary<IMethodSymbol, HashSet<IMethodSymbol>> reachedBy
            = new(
                SymbolEqualityComparer.Default);

        foreach (MethodDeclarationSyntax method in unreached)
        {
            if (SymbolOf(
                    method) is not { } symbol)
            {
                continue;
            }

            reaches[symbol]
                = Reached(
                    calleesOf,
                    symbol,
                    privateBySymbol);

            foreach (IMethodSymbol helper in reaches[symbol])
            {
                if (!reachedBy
                    .TryGetValue(
                        helper,
                        out HashSet<IMethodSymbol>? reachers))
                {
                    reachers
                        = new(
                            SymbolEqualityComparer.Default);

                    reachedBy[helper]
                        = reachers;
                }

                reachers
                    .Add(
                        symbol);
            }
        }

        List<MethodDeclarationSyntax> orphans
            = new();

        HashSet<IMethodSymbol> inACycleTaken
            = new(
                SymbolEqualityComparer.Default);

        foreach (MethodDeclarationSyntax method in unreached)
        {
            if (SymbolOf(
                method) is not { } symbol
                || inACycleTaken
                    .Contains(
                        symbol))
            {
                continue;
            }

            var reachers
                = reachedBy
                    .TryGetValue(
                        symbol,
                        out HashSet<IMethodSymbol>? found)
                    ? found
                    : [];

            // Reached from nothing, or only from inside its own cycle (every reacher reached back).
            if (!reachers
                .All(
                    reacher => reaches[symbol]
                        .Contains(
                            reacher)))
            {
                continue;
            }

            orphans
                .Add(
                    method);

            inACycleTaken
                .UnionWith(
                    reachers);
        }

        EmitEachWithItsHelpers(
            calleesOf,
            emitted,
            orphans,
            ordered,
            privateBySymbol);

        foreach (MethodDeclarationSyntax rest in unreached)
        {
            if (SymbolOf(
                rest) is not { } restSymbol
                || !emitted
                    .Add(
                        restSymbol))
            {
                continue;
            }

            ordered
                .Add(
                    rest);

            EmitHelperSubtree(
                _ => true,
                calleesOf,
                rest,
                emitted,
                ordered,
                privateBySymbol);
        }
    }

    // Every helper on a path from an entry point to one it owns is owned by it too, so the walk
    // passes by none of its own. A helper several of those helpers use waits for the last of
    // them: the walk reaches it again from each and emits it from the last, so no method that
    // uses it sits below it.
    private void EmitEachWithItsHelpers(
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> calleesOf,
        HashSet<IMethodSymbol> emitted,
        List<MethodDeclarationSyntax> entryPoints,
        List<MethodDeclarationSyntax> ordered,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax> privateBySymbol)
    {
        var lastReacherOf
            = LastReacherOf(
                calleesOf,
                entryPoints,
                privateBySymbol);

        var usersOf
            = UsersOf(
                calleesOf);

        foreach (MethodDeclarationSyntax entryPoint in entryPoints)
        {
            Func<IMethodSymbol, bool> ownedHere
                = helper => lastReacherOf
                    .TryGetValue(
                        helper,
                        out MethodDeclarationSyntax? reacher)
                    && reacher == entryPoint;

            if (SymbolOf(
                    entryPoint) is { } entrySymbol)
            {
                emitted
                    .Add(
                        entrySymbol);
            }

            ordered
                .Add(
                    entryPoint);

            EmitHelperSubtree(
                helper => ownedHere(
                    helper)
                    && !HasUserStillToCome(
                        calleesOf,
                        emitted,
                        helper,
                        ownedHere,
                        privateBySymbol,
                        usersOf),
                calleesOf,
                entryPoint,
                emitted,
                ordered,
                privateBySymbol);
        }
    }

    private Dictionary<IMethodSymbol, MethodDeclarationSyntax> LastReacherOf(
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> calleesOf,
        List<MethodDeclarationSyntax> entryPoints,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax> privateBySymbol)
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

            foreach (IMethodSymbol helper in Reached(
                calleesOf,
                entrySymbol,
                privateBySymbol))
            {
                lastReacherOf[helper]
                    = entryPoint;
            }
        }

        return lastReacherOf;
    }

    private static Dictionary<IMethodSymbol, List<IMethodSymbol>> UsersOf(
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> calleesOf)
    {
        Dictionary<IMethodSymbol, List<IMethodSymbol>> usersOf
            = new(
                SymbolEqualityComparer.Default);

        foreach (var (caller, callees) in calleesOf)
        {
            foreach (IMethodSymbol callee in callees)
            {
                if (!usersOf
                    .TryGetValue(
                        callee,
                        out List<IMethodSymbol>? users))
                {
                    users
                        = new();

                    usersOf[callee]
                        = users;
                }

                users
                    .Add(
                        caller);
            }
        }

        return usersOf;
    }

    private void EmitHelperSubtree(
        Func<IMethodSymbol, bool> belongsHere,
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> calleesOf,
        MethodDeclarationSyntax caller,
        HashSet<IMethodSymbol> emitted,
        List<MethodDeclarationSyntax> ordered,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax> privateBySymbol)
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
                || !belongsHere(
                    calleeSymbol))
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

    private IMethodSymbol? SymbolOf(
        MethodDeclarationSyntax method)
        => _model
            .GetDeclaredSymbol(
                method);

    // Only helpers are owned, so an exposed caller is never waited for: it is the entry point
    // that owns the helper or one emitted before it. A user the helper itself reaches shares a
    // cycle with it and is not waited for either, so a cycle never waits on itself.
    private static bool HasUserStillToCome(
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> calleesOf,
        HashSet<IMethodSymbol> emitted,
        IMethodSymbol helper,
        Func<IMethodSymbol, bool> ownedHere,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax> privateBySymbol,
        Dictionary<IMethodSymbol, List<IMethodSymbol>> usersOf)
    {
        if (!usersOf
            .TryGetValue(
                helper,
                out List<IMethodSymbol>? users))
        {
            return false;
        }

        var stillToCome
            = users
                .Where(
                    user => !emitted
                        .Contains(
                            user)
                        && ownedHere(
                            user))
                .ToList();

        if (stillToCome.Count == 0)
        {
            return false;
        }

        var reachedFromHelper
            = Reached(
                calleesOf,
                helper,
                privateBySymbol);

        return stillToCome
            .Any(
                user => !reachedFromHelper
                    .Contains(
                        user));
    }

    // The method is among its own reached set only when a call leads back to it.
    private static HashSet<IMethodSymbol> Reached(
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> calleesOf,
        IMethodSymbol method,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax> privateBySymbol)
    {
        HashSet<IMethodSymbol> reached
            = new(
                SymbolEqualityComparer.Default);

        Stack<IMethodSymbol> pending
            = new();

        pending
            .Push(
                method);

        while (pending
            .TryPop(
                out IMethodSymbol? caller))
        {
            foreach (IMethodSymbol callee in CalleesOrEmpty(
                calleesOf,
                caller))
            {
                if (privateBySymbol
                    .ContainsKey(
                        callee)
                    && reached
                        .Add(
                            callee))
                {
                    pending
                        .Push(
                            callee);
                }
            }
        }

        return reached;
    }

    private static IEnumerable<IMethodSymbol> CalleesOrEmpty(
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> calleesOf,
        IMethodSymbol caller)
        => calleesOf
            .TryGetValue(
                caller,
                out IReadOnlyList<IMethodSymbol>? callees)
            ? callees
            : [];

    private static SyntaxList<MemberDeclarationSyntax> ApplyPermutation(
        SyntaxList<MemberDeclarationSyntax> members,
        List<int> permutation)
    {
        var methods
            = members
                .OfType<MethodDeclarationSyntax>()
                .ToList();

        if (methods.Count != permutation.Count
            || IsIdentity(
                permutation))
        {
            return members;
        }

        var ordered
            = permutation
                .Select(
                    originalIndex => methods[originalIndex])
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

    private static SyntaxList<MemberDeclarationSyntax> SpliceMethods(
        SyntaxList<MemberDeclarationSyntax> members,
        List<MethodDeclarationSyntax> ordered)
    {
        List<MemberDeclarationSyntax> result
            = new(
                members
                    .Count);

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

    // The certain callees of each method, and the private namesakes of a name the compilation
    // could not bind to one method, which the method may call.
    private readonly record struct CallGraph(
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> CalleesOf,
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> PossibleCalleesOf);
}
