using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Whole-compilation REACHABILITY over <c>private</c> methods — the analysis that lets
/// <see cref="UnusedPrivateMemberRewriter"/> remove a dead private method (the compiler has no
/// "unused private method" diagnostic, unlike the <c>CS0169</c>/<c>CS0414</c> it leans on for
/// fields). One symbol-reference walk over EVERY <see cref="Compilation.SyntaxTrees"/> — the
/// hand-written siblings AND the #150 SDK-pre-emitted generated trees — so a private method used
/// only by a generated partial is seen and KEPT.
/// </summary>
/// <remarks>
/// <para>
/// WHY REACHABILITY, NOT A FLAT "is it referenced" SET. A flat presence index is unsound for
/// dead clusters: a dead method <c>A</c> that calls dead <c>B</c> makes <c>B</c> look
/// referenced, so a single-pass formatter (csf does NOT re-run rules — the semantic pipeline is
/// one linear pass) would remove <c>A</c> but keep the now-orphaned <c>B</c>, and a SECOND
/// format pass would differ (non-idempotent, <c>--check</c> unstable). Instead this is
/// mark-and-sweep: a private method is LIVE only when reachable from an ANCHOR — a reference
/// whose enclosing member is NOT itself a removal-candidate private method (a public-member
/// body, a field initializer, a top-level statement, an attribute, an expression-bodied
/// non-candidate member, …). A reference whose enclosing member IS a removal candidate records
/// an EDGE (encloser → referenced) instead, so a use that exists only between two dead methods
/// does not anchor anything. <see cref="IsLive"/> is the transitive closure of the anchors over
/// the edges, so the WHOLE dead cluster — including cross-file / cross-partial clusters — is
/// dead, and the rewriter removes every file's own dead members in ONE invocation (re-running
/// is a no-op → idempotent).
/// </para>
/// <para>
/// CONSERVATIVE. csf's per-project compilation is BEST-EFFORT
/// (<see cref="incomplete-compilation-dont-trust-absent-usage">positive proof only</see>): a
/// reference that does not resolve to a single symbol still contributes its
/// <see cref="SymbolInfo.CandidateSymbols"/> (an overload-resolution failure under an incomplete
/// bind, the MediatR <c>NextWrapper</c> class), an extension call's <c>ReducedFrom</c> is
/// unwrapped to the declared method, and a generic call binds via <c>OriginalDefinition</c> — so
/// every shape that could be a use counts as a use. A method is reported DEAD only on POSITIVE
/// absence of any reaching reference; <see cref="IsLive"/> is biased to KEEP.
/// </para>
/// <para>
/// NAMED BY A STRING. A member reached by reflection is used by its NAME, which no symbol
/// reference shows: <c>typeof(T).GetMethod("Secret", …)</c>,
/// <c>[UnsafeAccessor(UnsafeAccessorKind.Method, Name = "Secret")]</c>, xunit's
/// <c>[MemberData("Cases")]</c>. So the walk also collects the value of every string literal in
/// every tree (an interpolated string with no holes counts by its text, an attribute argument is
/// a literal like any other), and a removal-candidate private method whose name equals one is
/// ANCHORED: it stays live, and so does everything it reaches. <see cref="IsNamedByAString"/>
/// answers the same question for a field. A string that only resembles a name (another case, a
/// longer text, an interpolated string with a hole) keeps nothing. In a workspace the strings of
/// every compilation of the run count too (<c>stringValuesOfTheRun</c>): a test project's
/// <c>GetMethod("Secret")</c> reaches the product's private <c>Secret</c>.
/// </para>
/// <para>
/// NAMED IN DISABLED TEXT. csf compiles one preprocessor configuration, so a call in an
/// inactive <c>#if</c> branch is text, not a reference. A removal-candidate private method
/// whose name is a whole word of the disabled text of ANY tree of the compilation (another
/// file of a partial type included) is ANCHORED as one named by a string is: the rewriter keeps
/// it, and what it calls must stay too, or the kept method no longer compiles (CS0103).
/// <see cref="IsNamedInDisabledText"/> answers the same question for a field.
/// </para>
/// <para>
/// MEMOIZED per <see cref="Compilation"/> (immutable, so the result is stable) via a
/// <see cref="ConditionalWeakTable{TKey,TValue}"/> — the reference walk is the expensive part
/// and is shared across every file of the project. The table holds a weak key, so a compilation
/// that falls out of use is collected with its index. When the semantic pipeline re-binds a
/// rewritten tree it produces a NEW compilation, so a fresh index is computed for it (correct:
/// the dead set must reflect the post-removal trees).
/// </para>
/// </remarks>
internal sealed class CompilationUsageIndex
{
    private static readonly ConditionalWeakTable<
        Compilation,
        CompilationUsageIndex>
            Cache
                = new();

    // The indexes computed with the strings of a run's other compilations, one per compilation;
    // each remembers the set it was computed with, so another run's set computes afresh.
    private static readonly ConditionalWeakTable<
        Compilation,
        CompilationUsageIndex>
            CacheWithTheRun
                = new();

    // The inactive-#if text of every tree of the compilation: a private member it names may be
    // used by a configuration csf does not compile.
    private readonly DisabledTextGuard _disabledText;

    // The transitive closure of the anchors over the encloser → referenced edges: every private
    // method reachable from a live reference. A candidate private method ABSENT from this set is
    // dead. Keyed on the method's OriginalDefinition (a constructed/reduced reference is unwrapped
    // to it before lookup).
    private readonly HashSet<IMethodSymbol> _liveMethods;

    // The value of every string literal in the compilation, computed once with the walk: a
    // private member a string names may be reached by reflection.
    private readonly HashSet<string> _stringValues;

    // The values of the string literals of every compilation of the run (a test project's
    // `GetMethod("Secret")` names the product's private Secret), or null when the caller has none.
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
    /// The memoized reachability for <paramref name="compilation"/>. Computed once (one walk over
    /// every tree) and reused for every file of the project; the same instance is returned for the
    /// same compilation. <paramref name="stringValuesOfTheRun"/>, the string values of every
    /// compilation of the run, also keep what they name.
    /// </summary>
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
                    computedCompilation =>
                        Compute(
                            computedCompilation,
                            stringValuesOfTheRun: null));
        }

        if (CacheWithTheRun
                .TryGetValue(
                    compilation,
                    out var compilationUsageIndex)
            && ReferenceEquals(
                compilationUsageIndex._stringValuesOfTheRun,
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
        // The strings first: a method in one tree may be named by a string in another.
        var stringValues
            = StringLiteralValues
                .In(
                    compilation.SyntaxTrees);

        // And the disabled text, for the same reason: a partial type's other file may call.
        var disabledText
            = DisabledTextGuard
                .ForTrees(
                    compilation.SyntaxTrees);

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
                name =>
                    IsNamedIn(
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
            reachabilityGraph.LiveClosure(),
            stringValues,
            stringValuesOfTheRun);
    }

    // One walk of a tree: every simple-name reference (identifier / generic name — covers calls,
    // method-groups, nameof, attribute args) and every doc-comment cref is resolved to the private
    // method(s) it could mean, and recorded as an edge (if its enclosing member is itself a
    // removal-candidate private method) or an anchor (otherwise).
    private static void CollectReferencesInTree(
        Compilation compilation,
        ReachabilityGraph reachabilityGraph,
        SyntaxTree syntaxTree)
    {
        var semanticModel
            = compilation
                .GetSemanticModel(
                    syntaxTree);

        foreach (var reference in ReferenceNodes(syntaxTree))
        {
            RecordReference(
                reachabilityGraph,
                reference,
                semanticModel);
        }
    }

    // The reference-bearing nodes of a tree: simple names (IdentifierName + GenericName) and
    // doc-comment crefs. A cref's own NameMemberCref/QualifiedCref contains SimpleNames, but those
    // do NOT bind to the referenced symbol via GetSymbolInfo (only the CrefSyntax does), so crefs
    // are gathered separately and the simple names INSIDE a cref are excluded to avoid a spurious
    // unresolved hit being treated as a real reference.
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
                .Where(simpleName => !IsInsideCref(simpleName));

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

    // The removal-candidate private methods a reference could mean. Resolves Symbol, falling back
    // to CandidateSymbols on an unresolved/ambiguous bind (positive-proof: every plausible use
    // counts), unwraps an extension call's ReducedFrom and a constructed generic to its
    // OriginalDefinition, and keeps only those whose definition is a removable private-method shape
    // — references to public methods, fields, ctors, operators, etc. are not closure nodes.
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

    // The reference site's enclosing member, resolved to a removal-candidate private method when
    // the member IS one — meaning the reference is "inside dead-eligible code" and should be an
    // EDGE, not an anchor. Returns null when the enclosing member is anything else (a public/
    // non-private member, a field initializer, an attribute, a top-level statement, OR a private
    // method the attribute/disabled guard protects) — in which case the reference ANCHORS its
    // target live. Conservative: anything not provably a removable private-method encloser anchors.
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

    // The nearest enclosing member declaration (method / property / field / event / ctor / …) of
    // the reference, or null when the reference is not inside one (a type-level attribute, a
    // top-level statement's synthetic context). A LocalFunctionStatement is intentionally NOT a
    // member declaration — a reference inside a local function is attributed to the containing
    // member, which is correct (a local function cannot be a removal candidate).
    private static MemberDeclarationSyntax? EnclosingMemberDeclaration(
        SyntaxNode reference)
        => reference
            .Ancestors(
                ascendOutOfTrivia: true)
            .OfType<MemberDeclarationSyntax>()
            .FirstOrDefault(member => member is not BaseTypeDeclarationSyntax);

    // An ENCLOSER is "dead-eligible" (its references are edges, not anchors) only when it is a
    // removable private-method shape AND not protected by an attribute. An attribute-protected
    // private method (`[Fact]`, `[ModuleInitializer]`, …) is never removed, so a reference inside
    // it is a real use that must anchor its target. (Disabled-#if text cannot enclose a parsed
    // reference node, so no disabled-text check is needed for the encloser.)
    private static bool EncloserIsRemovalCandidate(
        IMethodSymbol enclosingMethod)
        => IsRemovalCandidateMethod(
            enclosingMethod)
            && !UnusedMemberSafety
                .IsProtectedByAttribute(
                    enclosingMethod);

    // Anchors every removal-candidate private method of the tree whose name isNamed accepts: a
    // string of the compilation or the run holds it (reflection may call it), or the disabled
    // text does (a configuration csf does not compile may). It and what it reaches stay live.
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

            if (semanticModel.GetDeclaredSymbol(method) is not { } methodSymbol
                || !IsRemovalCandidateMethod(methodSymbol))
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

    // True when the symbol is a private method of a removable SHAPE — the same structural gate the
    // rewriter applies (private; not a ctor / partial-def / extern / operator / entry point). The
    // attribute and disabled-text guards are deliberately NOT applied here: an attributed private
    // method is never removed, but a reference FROM it must still anchor its callees (a `[Fact]`
    // test calling a helper keeps the helper). Treating an attributed/disabled method as a
    // non-candidate ENCLOSER (so its references anchor) is handled in
    // EnclosingRemovalCandidateMethod; here we classify the REFERENCED method, where shape alone
    // decides whether it is a closure node at all.
    private static bool IsRemovalCandidateMethod(
        IMethodSymbol method)
        => UnusedMemberSafety
            .IsRemovableShape(
                method,
                model: null);

    /// <summary>
    /// <c>true</c> when <paramref name="method"/> is reachable from a live anchor (a real use, or
    /// a use by another live method) — so removing it would orphan that use. A candidate private
    /// method for which this is <c>false</c> is provably unreferenced across the whole
    /// compilation. Always <c>true</c> for a non-candidate method (one that is not a removable
    /// private-method shape), since reachability is irrelevant to a method the floor never removes.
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

    // The single canonical graph node for a method symbol, so every shape that denotes the same
    // method collapses to ONE node. An extension method invoked with reduced syntax (`x.M(y)`)
    // resolves to the REDUCED symbol whose OriginalDefinition is the reduced form, not the declared
    // static method — so unwrap ReducedFrom first (mirrors MemberRenameRewriter). A PARTIAL method
    // has two symbols: a call binds to the DEFINITION (`partial void M();`) while GetDeclaredSymbol
    // on the impl decl yields the IMPLEMENTATION, and their OriginalDefinitions differ — so fold the
    // impl onto its PartialDefinitionPart, picking the definition as canonical (the def has no
    // PartialDefinitionPart, so it is unchanged). Finally take OriginalDefinition so a constructed
    // generic call (`M<int>()`) matches the declared definition. Applied EVERYWHERE a method symbol
    // becomes a node (anchors, both edge endpoints, candidate collection, and the IsLive lookup) so
    // the recording side and the lookup side agree.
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
    /// <c>true</c> when a string literal of the compilation, or of the run's other compilations,
    /// equals <paramref name="name"/>, so a member of that name may be reached by reflection and
    /// is kept.
    /// </summary>
    public bool IsNamedByAString(
        string name)
        => IsNamedIn(name, _stringValues, _stringValuesOfTheRun);

    private static bool IsNamedIn(
        string name,
        HashSet<string> stringValues,
        IReadOnlySet<string>? stringValuesOfTheRun)
        => stringValues
            .Contains(
                name)
            || stringValuesOfTheRun?.Contains(name) == true;

    /// <summary>
    /// <c>true</c> when <paramref name="name"/> is a whole word of the inactive-<c>#if</c> text of
    /// any tree of the compilation, so a member of that name may be used by a configuration csf
    /// does not compile and is kept.
    /// </summary>
    public bool IsNamedInDisabledText(
        string name)
        => _disabledText
            .MightReference(
                name);
}
