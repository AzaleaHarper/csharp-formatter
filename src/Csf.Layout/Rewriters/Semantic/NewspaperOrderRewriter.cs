using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Applies spec § 4.7 step 3 — the <em>newspaper rule</em> — to the methods
/// section of each type. This is the deferred semantic sub-rule of
/// <see cref="RewriterPipeline"/>'s syntactic <c>MemberReorderRewriter</c>: it
/// runs <em>after</em> that pass and reorders only methods, leaving every other
/// member-kind group exactly where the syntactic reorder placed it.
/// </summary>
/// <remarks>
/// <para>
/// The rule: externally-visible (non-<c>private</c>) methods come first, in
/// their incoming order (already alphabetised by the syntactic reorder). A
/// private helper called by exactly one exposed method is placed immediately
/// after that method; a helper called by ≥ 2 follows the lexically-last caller;
/// the rule recurses so a helper's own private helpers trail it; orphan privates
/// (called by nobody) sort alphabetically at the end of the methods section.
/// </para>
/// <para>
/// PLAN-3 GUARD. The syntactic <c>MemberReorderRewriter</c> skips any type whose
/// field/property initializer references a sibling member (reordering could
/// change initializer evaluation order). This pass honours the same skip — a
/// type with a cross-referencing initializer is left untouched.
/// </para>
/// </remarks>
public sealed class NewspaperOrderRewriter : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public NewspaperOrderRewriter(SemanticModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        _model = model;
    }

    public override SyntaxNode? VisitClassDeclaration(ClassDeclarationSyntax node)
    {
        List<int> permutation = MethodPermutationFor(node.Members);
        var @class = (ClassDeclarationSyntax)base.VisitClassDeclaration(node)!;
        return @class.WithMembers(ApplyPermutation(@class.Members, permutation));
    }

    public override SyntaxNode? VisitStructDeclaration(StructDeclarationSyntax node)
    {
        List<int> permutation = MethodPermutationFor(node.Members);
        var @struct = (StructDeclarationSyntax)base.VisitStructDeclaration(node)!;
        return @struct.WithMembers(ApplyPermutation(@struct.Members, permutation));
    }

    public override SyntaxNode? VisitRecordDeclaration(RecordDeclarationSyntax node)
    {
        List<int> permutation = MethodPermutationFor(node.Members);
        var record = (RecordDeclarationSyntax)base.VisitRecordDeclaration(node)!;
        return record.WithMembers(ApplyPermutation(record.Members, permutation));
    }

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
        List<MethodDeclarationSyntax> methods =
            originalMembers.OfType<MethodDeclarationSyntax>().ToList();

        // No reorder when there is nothing to reorder, or when a sibling-
        // referencing initializer makes any reorder unsafe (Plan-3 guard).
        if (methods.Count < 2 || HasCrossReferencingInitializer(originalMembers))
        {
            return Enumerable.Range(0, methods.Count).ToList();
        }

        var indexOfMethod = new Dictionary<MethodDeclarationSyntax, int>();
        for (int methodIndex = 0; methodIndex < methods.Count; methodIndex++)
        {
            indexOfMethod[methods[methodIndex]] = methodIndex;
        }

        return NewspaperOrder(methods)
            .Select(method => indexOfMethod[method])
            .ToList();
    }

    /// <summary>
    /// Reorders the methods of <paramref name="members"/> by
    /// <paramref name="permutation"/>, leaving every non-method member in place.
    /// </summary>
    private static SyntaxList<MemberDeclarationSyntax> ApplyPermutation(
        SyntaxList<MemberDeclarationSyntax> members,
        List<int> permutation)
    {
        List<MethodDeclarationSyntax> methods =
            members.OfType<MethodDeclarationSyntax>().ToList();
        if (methods.Count != permutation.Count || IsIdentity(permutation))
        {
            return members;
        }

        List<MethodDeclarationSyntax> ordered =
            permutation.Select(originalIndex => methods[originalIndex]).ToList();
        return SpliceMethods(members, ordered);
    }

    private static bool IsIdentity(List<int> permutation)
    {
        for (int position = 0; position < permutation.Count; position++)
        {
            if (permutation[position] != position)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Produces the newspaper-ordered method sequence: exposed methods in their
    /// incoming order, each followed by the helper sub-tree rooted at it; orphan
    /// privates alphabetically at the end.
    /// </summary>
    private List<MethodDeclarationSyntax> NewspaperOrder(List<MethodDeclarationSyntax> methods)
    {
        var exposed = new List<MethodDeclarationSyntax>();
        var privates = new List<MethodDeclarationSyntax>();
        foreach (MethodDeclarationSyntax method in methods)
        {
            (IsExposed(method) ? exposed : privates).Add(method);
        }

        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax> privateBySymbol =
            IndexBySymbol(privates);
        Dictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> calleesOf =
            BuildCallGraph(methods, privateBySymbol);

        // The anchor of each private helper: the index of the lexically-last
        // exposed method that reaches it (directly or transitively). Orphans
        // get no anchor and fall to the tail.
        Dictionary<IMethodSymbol, int> anchorOf = AssignAnchors(exposed, calleesOf, privateBySymbol);

        var ordered = new List<MethodDeclarationSyntax>();
        var emitted = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);

        for (int exposedIndex = 0; exposedIndex < exposed.Count; exposedIndex++)
        {
            ordered.Add(exposed[exposedIndex]);
            EmitHelperSubtree(
                exposed[exposedIndex], exposedIndex, anchorOf, calleesOf,
                privateBySymbol, emitted, ordered);
        }

        AppendOrphans(privates, ordered);
        return ordered;
    }

    /// <summary>
    /// Depth-first emits the helpers anchored to <paramref name="exposedIndex"/>
    /// that <paramref name="caller"/> reaches, so a helper's own helpers trail it.
    /// </summary>
    private void EmitHelperSubtree(
        MethodDeclarationSyntax caller,
        int exposedIndex,
        IReadOnlyDictionary<IMethodSymbol, int> anchorOf,
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> calleesOf,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax> privateBySymbol,
        HashSet<IMethodSymbol> emitted,
        List<MethodDeclarationSyntax> ordered)
    {
        if (SymbolOf(caller) is not { } callerSymbol)
        {
            return;
        }

        foreach (IMethodSymbol calleeSymbol in CalleesOrEmpty(calleesOf, callerSymbol))
        {
            EmitHelperIfAnchored(
                calleeSymbol, exposedIndex, anchorOf, calleesOf,
                privateBySymbol, emitted, ordered);
        }
    }

    private void EmitHelperIfAnchored(
        IMethodSymbol calleeSymbol,
        int exposedIndex,
        IReadOnlyDictionary<IMethodSymbol, int> anchorOf,
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> calleesOf,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax> privateBySymbol,
        HashSet<IMethodSymbol> emitted,
        List<MethodDeclarationSyntax> ordered)
    {
        if (!privateBySymbol.TryGetValue(calleeSymbol, out MethodDeclarationSyntax? helper))
        {
            return;
        }

        if (!anchorOf.TryGetValue(calleeSymbol, out int anchor) || anchor != exposedIndex)
        {
            return;
        }

        if (!emitted.Add(calleeSymbol))
        {
            return;
        }

        ordered.Add(helper);
        EmitHelperSubtree(
            helper, exposedIndex, anchorOf, calleesOf,
            privateBySymbol, emitted, ordered);
    }

    /// <summary>
    /// For each private helper, the index of the lexically-last exposed method
    /// from which it is reachable. Helpers reachable from no exposed method are
    /// absent (orphans).
    /// </summary>
    private Dictionary<IMethodSymbol, int> AssignAnchors(
        List<MethodDeclarationSyntax> exposed,
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> calleesOf,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax> privateBySymbol)
    {
        var anchorOf = new Dictionary<IMethodSymbol, int>(SymbolEqualityComparer.Default);

        for (int exposedIndex = 0; exposedIndex < exposed.Count; exposedIndex++)
        {
            if (SymbolOf(exposed[exposedIndex]) is not { } exposedSymbol)
            {
                continue;
            }

            foreach (IMethodSymbol reachedPrivate in ReachablePrivates(
                exposedSymbol, calleesOf, privateBySymbol))
            {
                // A higher exposedIndex overwrites — the last caller wins.
                anchorOf[reachedPrivate] = exposedIndex;
            }
        }

        return anchorOf;
    }

    /// <summary>
    /// The set of private helpers transitively reachable from one exposed method.
    /// </summary>
    private static HashSet<IMethodSymbol> ReachablePrivates(
        IMethodSymbol exposedSymbol,
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> calleesOf,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax> privateBySymbol)
    {
        var reached = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var frontier = new Stack<IMethodSymbol>();
        frontier.Push(exposedSymbol);

        while (frontier.Count > 0)
        {
            IMethodSymbol current = frontier.Pop();
            foreach (IMethodSymbol callee in CalleesOrEmpty(calleesOf, current))
            {
                if (!privateBySymbol.ContainsKey(callee))
                {
                    continue;
                }

                if (reached.Add(callee))
                {
                    frontier.Push(callee);
                }
            }
        }

        return reached;
    }

    /// <summary>
    /// Maps each method symbol to the private helper symbols it directly invokes.
    /// </summary>
    private Dictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> BuildCallGraph(
        List<MethodDeclarationSyntax> methods,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax> privateBySymbol)
    {
        var calleesOf = new Dictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>>(
            SymbolEqualityComparer.Default);

        foreach (MethodDeclarationSyntax method in methods)
        {
            if (SymbolOf(method) is not { } methodSymbol)
            {
                continue;
            }

            calleesOf[methodSymbol] = DirectPrivateCallees(method, privateBySymbol);
        }

        return calleesOf;
    }

    private List<IMethodSymbol> DirectPrivateCallees(
        MethodDeclarationSyntax method,
        IReadOnlyDictionary<IMethodSymbol, MethodDeclarationSyntax> privateBySymbol)
    {
        var callees = new List<IMethodSymbol>();
        var seen = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);

        foreach (InvocationExpressionSyntax invocation in method.DescendantNodes()
            .OfType<InvocationExpressionSyntax>())
        {
            if (_model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol invoked)
            {
                continue;
            }

            IMethodSymbol definition = invoked.OriginalDefinition;
            if (privateBySymbol.ContainsKey(definition) && seen.Add(definition))
            {
                callees.Add(definition);
            }
        }

        return callees;
    }

    private static void AppendOrphans(
        List<MethodDeclarationSyntax> privates,
        List<MethodDeclarationSyntax> ordered)
    {
        IEnumerable<MethodDeclarationSyntax> orphans = privates
            .Where(method => !ordered.Contains(method))
            .OrderBy(method => method.Identifier.ValueText, StringComparer.Ordinal);
        ordered.AddRange(orphans);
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
        var result = new List<MemberDeclarationSyntax>(members.Count);
        int nextMethod = 0;
        foreach (MemberDeclarationSyntax member in members)
        {
            result.Add(member is MethodDeclarationSyntax ? ordered[nextMethod++] : member);
        }

        return SyntaxFactory.List(result);
    }

    /// <summary>
    /// Mirrors <c>MemberReorderRewriter.HasCrossReferencingInitializer</c>: true
    /// when any field/property initializer references a sibling member's name.
    /// </summary>
    private static bool HasCrossReferencingInitializer(
        SyntaxList<MemberDeclarationSyntax> members)
    {
        var siblingNames = new HashSet<string>(
            members.SelectMany(MemberNames), StringComparer.Ordinal);
        return members
            .SelectMany(InitializersOf)
            .SelectMany(initializer => initializer.DescendantNodesAndSelf()
                .OfType<IdentifierNameSyntax>())
            .Any(identifier => siblingNames.Contains(identifier.Identifier.ValueText));
    }

    private static IEnumerable<string> MemberNames(MemberDeclarationSyntax member) => member switch
    {
        FieldDeclarationSyntax field => field.Declaration.Variables
            .Select(variable => variable.Identifier.ValueText),
        EventFieldDeclarationSyntax @event => @event.Declaration.Variables
            .Select(variable => variable.Identifier.ValueText),
        EventDeclarationSyntax @event => [@event.Identifier.ValueText],
        PropertyDeclarationSyntax property => [property.Identifier.ValueText],
        MethodDeclarationSyntax method => [method.Identifier.ValueText],
        BaseTypeDeclarationSyntax type => [type.Identifier.ValueText],
        DelegateDeclarationSyntax @delegate => [@delegate.Identifier.ValueText],
        _ => [],
    };

    private static IEnumerable<ExpressionSyntax> InitializersOf(
        MemberDeclarationSyntax member) => member switch
    {
        FieldDeclarationSyntax field => field.Declaration.Variables
            .Where(variable => variable.Initializer is not null)
            .Select(variable => variable.Initializer!.Value),
        PropertyDeclarationSyntax { Initializer: not null } property =>
            [property.Initializer.Value],
        _ => [],
    };

    private static IEnumerable<IMethodSymbol> CalleesOrEmpty(
        IReadOnlyDictionary<IMethodSymbol, IReadOnlyList<IMethodSymbol>> calleesOf,
        IMethodSymbol caller)
        => calleesOf.TryGetValue(caller, out IReadOnlyList<IMethodSymbol>? callees)
            ? callees
            : [];

    private Dictionary<IMethodSymbol, MethodDeclarationSyntax> IndexBySymbol(
        List<MethodDeclarationSyntax> methods)
    {
        var index = new Dictionary<IMethodSymbol, MethodDeclarationSyntax>(
            SymbolEqualityComparer.Default);
        foreach (MethodDeclarationSyntax method in methods)
        {
            if (SymbolOf(method) is { } symbol)
            {
                index[symbol] = method;
            }
        }

        return index;
    }

    private static bool IsExposed(MethodDeclarationSyntax method)
        => !method.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.PrivateKeyword));

    private IMethodSymbol? SymbolOf(MethodDeclarationSyntax method)
        => _model.GetDeclaredSymbol(method);
}
