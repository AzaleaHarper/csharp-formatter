using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Whole-compilation reachability over private methods, the analysis that lets
/// <see cref="UnusedPrivateMemberRewriter"/> remove a dead private method: the compiler has no
/// "unused private method" diagnostic to lean on as it has <c>CS0169</c>/<c>CS0414</c> for fields.
/// </summary>
/// <remarks>
/// <para>
/// A flat "is it referenced" set would be unsound for dead clusters: a dead <c>A</c> that calls
/// dead <c>B</c> makes <c>B</c> look referenced, so one pass would remove <c>A</c> and a second
/// format would differ. The index is therefore mark-and-sweep: a reference from a member that is
/// not itself a removal candidate anchors its target, a reference from a candidate records an
/// edge, and a method is live only when reachable from an anchor, so a whole cluster dies in one
/// invocation.
/// </para>
/// <para>
/// csf's compilation is best-effort, so every shape that could be a use counts as one: an
/// unresolved reference contributes its <see cref="SymbolInfo.CandidateSymbols"/>, an extension
/// call is unwrapped to its declared method, a generic call to its <c>OriginalDefinition</c>. A
/// member reached by reflection is used by its name alone (<c>GetMethod("Secret")</c>,
/// <c>[UnsafeAccessor(Name = "Secret")]</c>, <c>[MemberData("Cases")]</c>), so a candidate whose
/// name equals any string literal of the compilation, or of the run's other compilations, is
/// anchored; so is one named as a whole word in any tree's inactive <c>#if</c> text, which a
/// configuration csf does not compile may call, and what it calls stays with it or the kept
/// method no longer compiles.
/// </para>
/// <para>
/// The walk over every tree is the expensive part, so the index is memoized per
/// <see cref="Compilation"/> (immutable, so stable) in a weak table; a rebound tree yields a new
/// compilation and so a fresh index, as the dead set must reflect the post-removal trees.
/// </para>
/// </remarks>
internal sealed class CompilationUsageIndex
{
    private static readonly ConditionalWeakTable<
        Compilation,
        CompilationUsageIndex>
            Cache
                = new();

    // Each index remembers the run's string set it was computed with, so another set recomputes.
    private static readonly ConditionalWeakTable<
        Compilation,
        CompilationUsageIndex>
            CacheWithTheRun
                = new();

    private readonly DisabledTextGuard _disabledText;

    // Keyed on DeclaredDefinitionOf: a constructed or reduced reference is unwrapped before lookup.
    private readonly HashSet<IMethodSymbol> _liveMethods;

    private readonly HashSet<string> _stringValues;

    private readonly IReadOnlySet<string>? _stringValuesOfTheRun;

    private CompilationUsageIndex(
        DisabledTextGuard disabledText,
        HashSet<IMethodSymbol> liveMethods,
        HashSet<string> stringValues,
        IReadOnlySet<string>? stringValuesOfTheRun)
    {
        _liveMethods
            = liveMethods;

        _disabledText
            = disabledText;

        _stringValues
            = stringValues;

        _stringValuesOfTheRun
            = stringValuesOfTheRun;
    }

    /// <summary>
    /// Gets the memoized index for <paramref name="compilation"/>, computing it on first use.
    /// </summary>
    /// <param name="stringValuesOfTheRun">
    /// The string values of the run's other compilations, which also keep what they name; a test
    /// project's <c>GetMethod("Secret")</c> reaches the product's private <c>Secret</c>.
    /// </param>
    public static CompilationUsageIndex ForCompilation(
        Compilation compilation,
        IReadOnlySet<string>? stringValuesOfTheRun = null)
    {
        ArgumentNullException
            .ThrowIfNull(
                compilation);

        if (stringValuesOfTheRun is null)
        {
            return Cache
                .GetValue(
                    compilation,
                    computedCompilation => Compute(
                        computedCompilation,
                        stringValuesOfTheRun: null));
        }

        if (CacheWithTheRun
            .TryGetValue(
                compilation,
                out var compilationUsageIndex)
            && ReferenceEquals(
                compilationUsageIndex
                    ._stringValuesOfTheRun,
                stringValuesOfTheRun))
        {
            return compilationUsageIndex;
        }

        var computedIndex
            = Compute(
                compilation,
                stringValuesOfTheRun);

        CacheWithTheRun
            .AddOrUpdate(
                compilation,
                computedIndex);

        return computedIndex;
    }

    private static CompilationUsageIndex Compute(
        Compilation compilation,
        IReadOnlySet<string>? stringValuesOfTheRun)
    {
        // Strings and disabled text come from every tree before any tree is walked: a method in
        // one tree may be named in another.
        var stringValues
            = StringLiteralValues
                .In(
                    compilation
                        .SyntaxTrees);

        var disabledText
            = DisabledTextGuard
                .ForTrees(
                    compilation
                        .SyntaxTrees);

        ReachabilityGraph reachabilityGraph
            = new();

        foreach (var syntaxTree in compilation
            .SyntaxTrees)
        {
            CollectReferencesInTree(
                compilation,
                reachabilityGraph,
                syntaxTree);

            AnchorMethodsNamedOutsideTheCode(
                compilation,
                name => IsNamedIn(
                    name,
                    stringValues,
                    stringValuesOfTheRun)
                    || disabledText
                        .MightReference(
                            name),
                reachabilityGraph,
                syntaxTree);
        }

        return new CompilationUsageIndex(
            disabledText,
            reachabilityGraph
                .LiveClosure(),
            stringValues,
            stringValuesOfTheRun);
    }

    private static void CollectReferencesInTree(
        Compilation compilation,
        ReachabilityGraph reachabilityGraph,
        SyntaxTree syntaxTree)
    {
        var semanticModel
            = compilation
                .GetSemanticModel(
                    syntaxTree);

        foreach (var reference in ReferenceNodes(
            syntaxTree))
        {
            RecordReference(
                reachabilityGraph,
                reference,
                semanticModel);
        }
    }

    // The simple names inside a cref do not bind through GetSymbolInfo (only the CrefSyntax does),
    // so crefs are gathered whole and their inner names excluded, or an unresolved hit would count
    // as a reference.
    private static IEnumerable<SyntaxNode> ReferenceNodes(
        SyntaxTree syntaxTree)
    {
        var syntaxNode
            = syntaxTree
                .GetRoot();

        var crefs
            = syntaxNode
                .DescendantNodes(
                    descendIntoTrivia: true)
                .OfType<CrefSyntax>()
                .ToList();

        var simpleNames
            = syntaxNode
                .DescendantNodes(
                    descendIntoTrivia: true)
                .OfType<SimpleNameSyntax>()
                .Where(
                    simpleName => !IsInsideCref(
                        simpleName));

        return crefs
            .Concat<SyntaxNode>(
                simpleNames);
    }

    private static bool IsInsideCref(
        SyntaxNode node)
        => node
            .Ancestors(
                ascendOutOfTrivia: false)
            .OfType<CrefSyntax>()
            .Any();

    private static void RecordReference(
        ReachabilityGraph reachabilityGraph,
        SyntaxNode reference,
        SemanticModel semanticModel)
    {
        var referencedMethods
            = ReferencedCandidateMethods(
                reference,
                semanticModel)
                .ToList();

        if (referencedMethods.Count == 0)
        {
            return;
        }

        var iMethodSymbol
            = EnclosingRemovalCandidateMethod(
                reference,
                semanticModel);

        foreach (var referencedMethod in referencedMethods)
        {
            reachabilityGraph
                .Record(
                    iMethodSymbol,
                    referencedMethod);
        }
    }

    private static IEnumerable<IMethodSymbol> ReferencedCandidateMethods(
        SyntaxNode reference,
        SemanticModel semanticModel)
        => CandidateMethodSymbols(
            semanticModel
                .GetSymbolInfo(
                    reference))
            .Where(
                IsRemovalCandidateMethod);

    private static IEnumerable<IMethodSymbol> CandidateMethodSymbols(
        SymbolInfo symbolInfo)
        => ResolvedSymbols(
            symbolInfo)
            .OfType<IMethodSymbol>()
            .Select(
                DeclaredDefinitionOf);

    private static ImmutableArray<ISymbol> ResolvedSymbols(
        SymbolInfo symbolInfo)
        => symbolInfo
            .Symbol is { } resolved
            ? [
                resolved
            ]
            : symbolInfo
                .CandidateSymbols;

    // Null means the reference anchors its target: anything not provably a removable private
    // method (a field initializer, an attribute, a top-level statement) is live code.
    private static IMethodSymbol? EnclosingRemovalCandidateMethod(
        SyntaxNode reference,
        SemanticModel semanticModel)
    {
        var memberDeclarationSyntax
            = EnclosingMemberDeclaration(
                reference);

        if (memberDeclarationSyntax is null)
        {
            return null;
        }

        if (semanticModel
                .GetDeclaredSymbol(
                    memberDeclarationSyntax) is not IMethodSymbol enclosingMethod)
        {
            return null;
        }

        return EncloserIsRemovalCandidate(
            enclosingMethod)
            ? DeclaredDefinitionOf(
                enclosingMethod)
            : null;
    }

    // A reference inside a local function is attributed to the containing member: a local function
    // cannot be a removal candidate.
    private static MemberDeclarationSyntax? EnclosingMemberDeclaration(
        SyntaxNode reference)
        => reference
            .Ancestors(
                ascendOutOfTrivia: true)
            .OfType<MemberDeclarationSyntax>()
            .FirstOrDefault(
                member => member is not BaseTypeDeclarationSyntax);

    // An attribute-protected private method (`[Fact]`, `[ModuleInitializer]`) is never removed, so
    // a reference inside it is a real use and must anchor its target. Disabled text cannot enclose
    // a parsed node, so that guard is not needed here.
    private static bool EncloserIsRemovalCandidate(
        IMethodSymbol enclosingMethod)
        => IsRemovalCandidateMethod(
            enclosingMethod)
            && !UnusedMemberSafety
                .IsProtectedByAttribute(
                    enclosingMethod);

    private static void AnchorMethodsNamedOutsideTheCode(
        Compilation compilation,
        Func<string, bool> isNamed,
        ReachabilityGraph reachabilityGraph,
        SyntaxTree syntaxTree)
    {
        SemanticModel? semanticModel
            = null;

        foreach (var method in syntaxTree
            .GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>())
        {
            if (!isNamed(
                method
                    .Identifier
                    .ValueText))
            {
                continue;
            }

            semanticModel
                ??= compilation
                    .GetSemanticModel(
                        syntaxTree);

            if (semanticModel
                .GetDeclaredSymbol(
                    method) is not { } methodSymbol
                || !IsRemovalCandidateMethod(
                    methodSymbol))
            {
                continue;
            }

            reachabilityGraph
                .Record(
                    null,
                    DeclaredDefinitionOf(
                        methodSymbol));
        }
    }

    // Shape alone, without the attribute and disabled-text guards: those decide whether a method
    // is removed, not whether it is a node of the graph, and the encloser side applies them.
    private static bool IsRemovalCandidateMethod(
        IMethodSymbol method)
        => UnusedMemberSafety
            .IsRemovableShape(
                method,
                model: null);

    /// <summary>
    /// Returns true when <paramref name="method"/> is reachable from a live anchor; false only for
    /// a candidate private method unreferenced across the whole compilation.
    /// </summary>
    public bool IsLive(
        IMethodSymbol method)
    {
        ArgumentNullException
            .ThrowIfNull(
                method);

        return _liveMethods
            .Contains(
                DeclaredDefinitionOf(
                    method));
    }

    // Every shape that denotes one method must collapse to one node, on the recording side and the
    // lookup side alike. A reduced extension call's OriginalDefinition is the reduced form, not the
    // declared static method; a partial method has two symbols (a call binds the definition,
    // GetDeclaredSymbol on the implementation yields the implementation) whose OriginalDefinitions
    // differ; a constructed generic call must match its declared definition.
    private static IMethodSymbol DeclaredDefinitionOf(
        IMethodSymbol method)
    {
        var iMethodSymbol
            = method
                .ReducedFrom
                ?? method;

        iMethodSymbol
            = iMethodSymbol
                .PartialDefinitionPart
                ?? iMethodSymbol;

        return iMethodSymbol
            .OriginalDefinition;
    }

    /// <summary>
    /// Returns true when a string literal of the compilation, or of the run's other compilations,
    /// equals <paramref name="name"/>, so a member of that name may be reached by reflection.
    /// </summary>
    public bool IsNamedByAString(
        string name)
        => IsNamedIn(
            name,
            _stringValues,
            _stringValuesOfTheRun);

    private static bool IsNamedIn(
        string name,
        HashSet<string> stringValues,
        IReadOnlySet<string>? stringValuesOfTheRun)
        => stringValues
            .Contains(
                name)
            || stringValuesOfTheRun?.Contains(name) == true;

    /// <summary>
    /// Returns true when <paramref name="name"/> is a whole word of the inactive <c>#if</c> text of
    /// any tree of the compilation, so a member of that name may be used by a configuration csf
    /// does not compile.
    /// </summary>
    public bool IsNamedInDisabledText(
        string name)
        => _disabledText
            .MightReference(
                name);
}
