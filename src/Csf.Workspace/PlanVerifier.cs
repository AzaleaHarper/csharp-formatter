using System.Collections.Concurrent;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Workspace;

/// <summary>
/// Final safety net: build a shadow compilation with every plan rewrite applied,
/// diff its diagnostics against the unmodified compilation's, and identify any
/// family whose reorder introduces a new compile error. Returns the set of
/// family keys to drop from the plan.
/// </summary>
/// <remarks>
/// <para>
/// The per-compilation safety gate in <see cref="ReorderPlanner"/> + the
/// cross-compilation gate in <see cref="WholeSetReorderPlanBuilder"/> together
/// cover the local correctness checks: unrewritable references (method group,
/// <c>nameof</c>, dynamic dispatch), half-included signature families, exact
/// param-type collisions. They cannot anticipate every subtle interaction —
/// especially with <c>params</c> overloads where alphabetical reorder can
/// silently make a sibling overload applicable at an EXISTING call site
/// (CS0121 ambiguity surfaced in the corpus at <c>ApiControllerBase.IsAuthorizedAsync</c>).
/// </para>
/// <para>
/// This verifier is the catch-all: any new error that compilation diagnostics
/// surface, regardless of root cause, blocks the family that introduced it.
/// The cost is one shadow-compilation diagnostic walk per universe; for the
/// id corpus this is single-digit seconds.
/// </para>
/// </remarks>
internal static class PlanVerifier
{
    /// <summary>
    /// Returns every family key whose reorder, when applied to
    /// <paramref name="compilations"/>, introduces a new compile diagnostic of
    /// severity <see cref="DiagnosticSeverity.Error"/>. Callers (<see cref="WholeSetReorderPlanBuilder"/>)
    /// remove these families from the plan and emit a final
    /// <see cref="WholeSetReorderPlan"/> that has been proven not to break the
    /// build.
    /// </summary>
    public static HashSet<string> FamiliesIntroducingNewErrors(
        IReadOnlyList<ProjectCompilation> compilations,
        WholeSetReorderPlan plan)
    {
        if (plan.IsEmpty)
        {
            return [];
        }

        var blockedFamilyKeys
            = new ConcurrentBag<string>();

        Parallel.ForEach(
            compilations,
            projectCompilation => CollectIntroducedFailures(blockedFamilyKeys, plan, projectCompilation));

        return blockedFamilyKeys
            .ToHashSet(
                StringComparer.Ordinal);
    }

    private static (CSharpCompilation ShadowCompilation, Dictionary<string, SyntaxTree> ShadowTreeBySourcePath) BuildShadowCompilation(
        WholeSetReorderPlan plan,
        ProjectCompilation projectCompilation)
    {
        var shadowTreeBySourcePath
            = new Dictionary<string, SyntaxTree>(
                StringComparer.Ordinal);

        var cSharpCompilation
            = projectCompilation
                .Compilation;

        foreach (var originalTree in projectCompilation.Compilation.SyntaxTrees)
        {
            if (SyntaxTreeErrors.HasError(originalTree))
            {
                continue;
            }

            var callSiteAndDeclarationRewriter
                = new CallSiteAndDeclarationRewriter(
                    projectCompilation
                        .Compilation
                        .GetSemanticModel(
                            originalTree),
                    plan);

            var syntaxNode
                = callSiteAndDeclarationRewriter
                    .Visit(
                        originalTree
                            .GetRoot());

            if (syntaxNode is null
                || ReferenceEquals(syntaxNode, originalTree.GetRoot()))
            {
                continue;
            }

            var syntaxTree
                = originalTree
                    .WithRootAndOptions(
                        syntaxNode,
                        originalTree
                            .Options);

            cSharpCompilation
                = cSharpCompilation
                    .ReplaceSyntaxTree(
                        originalTree,
                        syntaxTree);

            shadowTreeBySourcePath[originalTree.FilePath]
                = syntaxTree;
        }

        return (
            cSharpCompilation,
            shadowTreeBySourcePath);
    }

    // Build a shadow compilation by rewriting every tree in the project
    // compilation with the plan's reorders. Compare error fingerprints
    // (location-stable: file, code, message — line/col stripped because the
    // rewrites shift positions). Every error in the shadow that did not exist
    // in the original is a regression; trace each back to the family it
    // names and block that family.
    private static void CollectIntroducedFailures(
        ConcurrentBag<string> blockedFamilyKeys,
        WholeSetReorderPlan plan,
        ProjectCompilation projectCompilation)
    {
        var (
            shadowCompilation,
            treeBySourcePath)
            = BuildShadowCompilation(
                plan,
                projectCompilation);

        if (treeBySourcePath.Count == 0)
        {
            return;
        }

        var baselineErrors
            = ErrorFingerprints(
                projectCompilation
                    .Compilation);

        var introducedErrors
            = shadowCompilation
                .GetDiagnostics()
                .Where(
                    IsError)
                .Where(diagnostic => !baselineErrors.Contains(Fingerprint(diagnostic)))
                .ToList();

        if (introducedErrors.Count == 0)
        {
            return;
        }

        foreach (var diagnostic in introducedErrors)
        {
            foreach (var familyKey in CulpritFamilyKeys(diagnostic, plan, shadowCompilation))
            {
                blockedFamilyKeys
                    .Add(
                        familyKey);
            }
        }
    }

    private static HashSet<string> ErrorFingerprints(
        Compilation compilation)
        => compilation
            .GetDiagnostics()
            .Where(
                IsError)
            .Select(
                Fingerprint)
            .ToHashSet(
                StringComparer.Ordinal);

    // The set of family keys (from the plan) that the diagnostic's
    // surrounding syntax names. For an invocation / object-creation the
    // candidate symbols ARE the culprits; one of them is always in the plan
    // (otherwise the diagnostic could not be a reorder regression). For a
    // member-access / identifier reference, fall through to GetSymbolInfo
    // which still surfaces the related symbol via CandidateSymbols.
    private static IEnumerable<string> CulpritFamilyKeys(
        Diagnostic diagnostic,
        WholeSetReorderPlan plan,
        CSharpCompilation shadowCompilation)
    {
        var location
            = diagnostic
                .Location;

        if (location
                .SourceTree is not { } tree)
        {
            yield break;
        }

        var syntaxNode
            = tree
                .GetRoot()
                .FindNode(
                    location
                        .SourceSpan,
                    getInnermostNodeForTie: true);

        // Walk UP to the outermost bindable enclosing node — for a CS0121 the
        // diagnostic span lands on the called identifier ("IsAuthorizedAsync"),
        // but the SymbolInfo we want is on the surrounding InvocationExpression
        // (which carries the candidate-overload list).
        var bindingNode
            = OutermostBindable(
                syntaxNode);

        if (bindingNode is null)
        {
            yield break;
        }

        var symbolInfo
            = shadowCompilation
                .GetSemanticModel(
                    tree)
                .GetSymbolInfo(
                    bindingNode);

        foreach (var familyKey in FamilyKeysIn(plan, symbolInfo))
        {
            yield return familyKey;
        }
    }

    // Walks up from `node` collecting all bindable ancestors; returns the
    // OUTERMOST one that wraps the original location (typically the
    // InvocationExpression or ObjectCreationExpression that owns the
    // candidate-overload list a CS0121/CS1503/etc diagnostic refers to).
    // Stops at any statement/declaration boundary.
    private static SyntaxNode? OutermostBindable(
        SyntaxNode node)
    {
        SyntaxNode? syntaxNode
            = null;

        for (
            SyntaxNode? cursor = node;
            cursor is not null;
            cursor = cursor.Parent)
        {
            if (IsBindable(cursor))
            {
                syntaxNode
                    = cursor;
            }

            if (cursor is StatementSyntax
                or MemberDeclarationSyntax)
            {
                break;
            }
        }

        return syntaxNode;
    }

    private static bool IsBindable(
        SyntaxNode node)
        => node is InvocationExpressionSyntax or ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax or ConstructorInitializerSyntax or PrimaryConstructorBaseTypeSyntax or MemberAccessExpressionSyntax or IdentifierNameSyntax or ElementAccessExpressionSyntax;

    // Every plan family key the Symbol or CandidateSymbols of this binding
    // could name. Both the resolved symbol and the unresolved candidates count
    // because Roslyn lists the candidate overloads when an ambiguity arises;
    // one of those candidates is always the reordered method.
    private static IEnumerable<string> FamilyKeysIn(
        WholeSetReorderPlan plan,
        SymbolInfo symbolInfo)
    {
        if (symbolInfo.Symbol is { } resolvedSymbol
            && plan.PermutationFor(resolvedSymbol)is not null)
        {
            yield return FamilyKey.Of(FamilyRootOrSelf(resolvedSymbol));
        }

        foreach (var candidate in symbolInfo.CandidateSymbols)
        {
            if (plan
                    .PermutationFor(
                        candidate) is not null)
            {
                yield return FamilyKey.Of(FamilyRootOrSelf(candidate));
            }
        }
    }

    private static ISymbol FamilyRootOrSelf(
        ISymbol symbol)
        => symbol is IMethodSymbol method
            ? Csf
                .Layout
                .Rewriters
                .Semantic
                .ParameterReorder
                .FamilyRootOf(
                    method)
            : symbol;

    // A position-stable fingerprint: file + error code + message. Line/col are
    // stripped because the rewrites shift them — the SAME logical error
    // (e.g. a pre-existing CS0103 in the corpus) appears at different
    // coordinates in the original vs the shadow.
    private static string Fingerprint(
        Diagnostic diagnostic)
        => $"{diagnostic.Location.SourceTree?.FilePath ?? "<no-tree>"}|{diagnostic.Id}|{diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}";

    private static bool IsError(
        Diagnostic diagnostic)
        => diagnostic.Severity == DiagnosticSeverity.Error;
}
