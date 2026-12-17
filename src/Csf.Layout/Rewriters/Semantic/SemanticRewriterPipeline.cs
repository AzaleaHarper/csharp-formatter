using System.Collections.Frozen;
using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Composes the project's <em>semantic</em> <see cref="CSharpSyntaxRewriter"/> passes —
/// the spec § 12 rewrites that need a <see cref="SemanticModel"/> to be sound.
/// </summary>
/// <remarks>
/// Runs before <see cref="RewriterPipeline.Default"/>. A <see cref="SemanticModel"/> is
/// bound to one <see cref="SyntaxTree"/> and throws when asked about a node of another, and
/// every rewriter produces a new tree, so <see cref="Run"/> rebinds a fresh model against the
/// rewritten tree before each pass.
/// </remarks>
public sealed class SemanticRewriterPipeline
{
    /// <summary>
    /// Rule id of <see cref="VarVsExplicitRewriter"/>, shared with
    /// <see cref="Csf.Layout.CSharpDocBuilder"/> so that disabling the rule also suppresses
    /// <see cref="RunVarVsExplicitSettlePass"/>.
    /// </summary>
    public const string VarVsExplicitRuleId
        = "var_vs_explicit";

    // These rules delete code together with the comments on it (a removed member's doc
    // comment, a removed using's trailing note); every other rewrite must keep each comment
    // exactly once.
    private static readonly FrozenSet<string> CommentDroppingRuleIds
        = new[]
        {
            "unused_private_member",
            "unused_using",
        }
            .ToFrozenSet(
                StringComparer.Ordinal);

    private readonly SemanticModel _initialModel;

    // Factories rather than rewriters: each rewriter is built per pass against the rebound
    // model, so its symbol queries hit the tree it is visiting. Factory order is pass order.
    private readonly IReadOnlyList<RuleFactory> _ruleFactories;

    private readonly List<string> _warnings
        = [];

    public SemanticRewriterPipeline(
        SemanticModel initialModel,
        IReadOnlyList<RuleFactory> ruleFactories)
    {
        ArgumentNullException
            .ThrowIfNull(
                initialModel);

        ArgumentNullException
            .ThrowIfNull(
                ruleFactories);

        _initialModel
            = initialModel;

        _ruleFactories
            = ruleFactories;
    }

    /// <summary>
    /// Gets the advisory messages <see cref="Run"/> collected from every
    /// <see cref="IWarningSource"/> pass.
    /// </summary>
    public IReadOnlyList<string> Warnings
        => _warnings;

    /// <summary>
    /// Returns the rule factories for the given language-version gates, in pass order.
    /// </summary>
    /// <remarks>
    /// The order is load-bearing for the output.
    /// </remarks>
    internal static IReadOnlyList<RuleFactory> AllRuleFactories(
        bool notPatternAllowed,
        bool rawStringLiteralsAllowed,
        bool switchExpressionAllowed,
        bool targetTypedDefaultAllowed,
        bool targetTypedNewAllowed,
        ConcatMergeLedger? concatMergeLedger = null,
        IReadOnlyList<SemanticModel>? extraTfmModels = null,
        bool fileHasDeadMemberCandidates = true,
        bool projectHasApproximateTfmReferences = false,
        Func<IReadOnlySet<string>?>? stringValuesOfTheRun = null,
        bool workspaceIsFullySound = false)
    {
        // Raw string literals need C# 11 (spec § 12): under an older version they are
        // CS8936/CS8967.
        RuleFactory[] longStringToRaw
            = rawStringLiteralsAllowed
                ? [
                    new RuleFactory(
                        Create: _ => new LongStringToRawRewriter(),
                        Id: "long_string_to_raw")
                ]
                : [];

        // The bare `default` literal is a C# 7.1 feature (CS8107 before it); csf gates it at
        // major 8 because CSharpVersion carries only the major version (spec § 12).
        RuleFactory[] targetTypedDefault
            = targetTypedDefaultAllowed
                ? [
                    new RuleFactory(
                        Create: semanticModel =>
                            new TargetTypedDefaultRewriter(
                                semanticModel),
                        Id: "target_typed_default")
                ]
                : [];

        // Switch expressions need C# 8 (spec § 12): under an older version they are
        // CS8400/CS8370.
        RuleFactory[] switchToExpression
            = switchExpressionAllowed
                ? [
                    new RuleFactory(
                        Create: semanticModel =>
                            new SwitchToExpressionRewriter(
                                semanticModel),
                        Id: "switch_to_expression",
                        PrefilterKind: SyntaxKind.SwitchStatement)
                ]
                : [];

        // Target-typed `new()` needs C# 9 (spec § 12): under an older version it is CS8400.
        RuleFactory[] targetTypedNew
            = targetTypedNewAllowed
                ? [
                    new RuleFactory(
                        Create: semanticModel =>
                            new TargetTypedNewRewriter(
                                semanticModel),
                        Id: "target_typed_new")
                ]
                : [];

        return [
            new RuleFactory(
                Create: semanticModel =>
                    new CompoundAssignmentRewriter(
                        semanticModel),
                Id: "compound_assignment"),
            new RuleFactory(
                Create: semanticModel =>
                    new ConcatToInterpolationRewriter(
                        semanticModel,
                        concatMergeLedger),
                Id: "concat_to_interpolation",
                PrefilterKind: SyntaxKind.AddExpression),
            new RuleFactory(
                Create: semanticModel => new InvertIfRewriter(semanticModel),
                Id: "invert_if"),
            new RuleFactory(
                Create: semanticModel =>
                    new LinqQueryToMethodRewriter(
                        semanticModel),
                Id: "linq_query_to_method",
                PrefilterKind: SyntaxKind.QueryExpression),
            ..longStringToRaw,
            new RuleFactory(
                Create: semanticModel =>
                    new NullCheckToPatternRewriter(
                        semanticModel,
                        notPatternAllowed),
                Id: "null_check_to_pattern"),
            new RuleFactory(
                Create: semanticModel =>
                    new RedundantBaseQualifierRewriter(
                        semanticModel),
                Id: "redundant_base_qualifier"),
            new RuleFactory(
                // A cast that is an identity under the newest framework may narrow or change
                // nullability under an older one, so the rule folds over every framework's model;
                // with approximate references the models carry the host framework's nullable
                // annotations, so reference-type casts are kept outright.
                Create: semanticModel =>
                    new RedundantCastRewriter(
                        WithExtraTfmModels(
                            extraTfmModels,
                            semanticModel),
                        projectHasApproximateTfmReferences),
                Id: "redundant_cast"),
            new RuleFactory(
                Create: semanticModel =>
                    new RedundantElseRewriter(
                        semanticModel),
                Id: "redundant_else"),
            new RuleFactory(
                // A `!` redundant under the newest framework may be load-bearing under an older
                // one, so the rule folds over every framework's model; with approximate references
                // the annotations cannot be trusted and every `!` is kept.
                Create: semanticModel =>
                    new RedundantNullForgivingRewriter(
                        WithExtraTfmModels(
                            extraTfmModels,
                            semanticModel),
                        projectHasApproximateTfmReferences),
                Id: "redundant_null_forgiving",
                PrefilterKind: SyntaxKind.SuppressNullableWarningExpression),
            new RuleFactory(
                Create: semanticModel =>
                    new StripRedundantParensRewriter(
                        semanticModel),
                Id: "strip_redundant_parens"),
            ..switchToExpression,
            ..targetTypedDefault,
            ..targetTypedNew,
            new RuleFactory(
                Create: semanticModel =>
                    new ThisQualifierStripRewriter(
                        semanticModel),
                Id: "this_qualifier_strip"),
            new RuleFactory(
                // The extra models are passed only so the rule can tell the project targets several
                // frameworks, in which case it removes nothing (the rewriter remarks say why).
                Create: semanticModel =>
                    new UnusedPrivateMemberRewriter(
                        WithExtraTfmModels(
                            extraTfmModels,
                            semanticModel),
                        workspaceIsFullySound,
                        fileHasDeadMemberCandidates,
                        stringValuesOfTheRun),
                Id: "unused_private_member"),
            new RuleFactory(
                // No approximate-references gate here: approximate references resolve more names,
                // never fewer, so they can only keep a using.
                Create: semanticModel =>
                    new UnusedUsingRewriter(
                        WithExtraTfmModels(
                            extraTfmModels,
                            semanticModel)),
                Id: "unused_using"),
            new RuleFactory(
                Create: semanticModel =>
                    new VarVsExplicitRewriter(
                        semanticModel),
                Id: VarVsExplicitRuleId),
            new RuleFactory(
                // Last: it reads the final arguments and values, after every rule that rewrites
                // them (a cast dropped, a concatenation turned into an interpolation).
                Create: semanticModel =>
                    new AlphabetizeCallSiteRewriter(
                        semanticModel),
                Id: "alphabetize_call_sites"),
        ];
    }

    private static IReadOnlyList<SemanticModel> WithExtraTfmModels(
        IReadOnlyList<SemanticModel>? extraTfmModels,
        SemanticModel primaryModel)
        => extraTfmModels is not
        {
            Count: > 0
        }
            ? [
                primaryModel
            ]
            : [
                primaryModel,
                ..extraTfmModels
            ];

    /// <summary>
    /// Builds the pipeline of semantic rewriters for <paramref name="model"/>, minus the
    /// disabled rules.
    /// </summary>
    /// <remarks>
    /// <see cref="NewspaperOrderRewriter"/> is not in it: the syntactic
    /// <c>MemberReorderRewriter</c> would re-alphabetise the methods section and undo it, so
    /// <see cref="RunNewspaperOrder"/> runs after <see cref="RewriterPipeline.Default"/>.
    /// </remarks>
    public static SemanticRewriterPipeline Build(
        IReadOnlySet<string> disabledRuleIds,
        SemanticModel model,
        ConcatMergeLedger? concatMergeLedger = null,
        IReadOnlyList<SemanticModel>? extraTfmModels = null,
        bool fileHasDeadMemberCandidates = true,
        bool notPatternAllowed = true,
        bool projectHasApproximateTfmReferences = false,
        bool rawStringLiteralsAllowed = true,
        Func<IReadOnlySet<string>?>? stringValuesOfTheRun = null,
        bool switchExpressionAllowed = true,
        bool targetTypedDefaultAllowed = true,
        bool targetTypedNewAllowed = true,
        bool workspaceIsFullySound = false)
    {
        ArgumentNullException
            .ThrowIfNull(
                disabledRuleIds);

        ArgumentNullException
            .ThrowIfNull(
                model);

        var ruleFactories
            = AllRuleFactories(
                notPatternAllowed,
                rawStringLiteralsAllowed,
                switchExpressionAllowed,
                targetTypedDefaultAllowed,
                targetTypedNewAllowed,
                concatMergeLedger: concatMergeLedger,
                extraTfmModels: extraTfmModels,
                fileHasDeadMemberCandidates: fileHasDeadMemberCandidates,
                projectHasApproximateTfmReferences: projectHasApproximateTfmReferences,
                stringValuesOfTheRun: stringValuesOfTheRun,
                workspaceIsFullySound: workspaceIsFullySound)
                .Where(
                    ruleFactory =>
                        !disabledRuleIds
                            .Contains(
                                ruleFactory.Id))
                .ToList();

        return new SemanticRewriterPipeline(
            model,
            ruleFactories);
    }

    /// <summary>
    /// Returns the ids of the rules the pipeline would run for the given disabled set, with
    /// every language-version gate open.
    /// </summary>
    public static IReadOnlyList<string> RuleIds(
        IReadOnlySet<string> disabledRuleIds)
        => AllRuleFactories(
            notPatternAllowed: true,
            rawStringLiteralsAllowed: true,
            switchExpressionAllowed: true,
            targetTypedDefaultAllowed: true,
            targetTypedNewAllowed: true)
            .Where(
                ruleFactory =>
                    !disabledRuleIds
                        .Contains(
                            ruleFactory.Id))
            .Select(ruleFactory => ruleFactory.Id)
            .ToList();

    public CompilationUnitSyntax Run(
        CompilationUnitSyntax compilationUnit,
        out SemanticModel finalModel)
    {
        SyntaxNode syntaxNode
            = compilationUnit;

        var semanticModel
            = _initialModel;

        // A rule whose PrefilterKind is absent from the tree has nothing to do, so skipping it
        // saves its rebind, construction and visit.
        var kindsPresent
            = CollectSyntaxKinds(
                syntaxNode);

        List<CommentConservation.RewriteStep> steps
            = [];

        foreach (RuleFactory ruleFactory in _ruleFactories)
        {
            if (RuleSkippedByPrefilter(kindsPresent, ruleFactory))
            {
                continue;
            }

            var tsRule
                = PerfTimers.Now();

            (
                semanticModel,
                syntaxNode)
                = Rebind(
                    syntaxNode,
                    semanticModel);

            var cSharpSyntaxRewriter
                = ruleFactory
                    .Create(
                        semanticModel);

            var rewritten
                = cSharpSyntaxRewriter
                    .Visit(
                        syntaxNode);

            if (!ReferenceEquals(
                rewritten,
                syntaxNode))
            {
                steps
                    .Add(
                        new CommentConservation.RewriteStep(
                            MayDropComments: CommentDroppingRuleIds
                                .Contains(
                                    ruleFactory.Id),
                            Name: $"the {ruleFactory
                                .Id} rewrite",
                            Output: rewritten));
            }

            syntaxNode
                = rewritten;

            PerfTimers
                .AddRule(
                    ruleFactory.Id,
                    tsRule);

            CollectWarnings(
                cSharpSyntaxRewriter);
        }

        // The later, syntactic case-brace rule may hoist a local shared by switch sections only
        // when splitting its declaration cannot change what compiles; for a named type that
        // means knowing it is not a ref struct, which only binding tells.
        if (kindsPresent
                .Contains(
                    SyntaxKind.SwitchStatement)
            && CaseBodyBraceRewriter
                .HasLocalsToProve(
                    syntaxNode))
        {
            (
                semanticModel,
                syntaxNode)
                = Rebind(
                    syntaxNode,
                    semanticModel);

            syntaxNode
                = CaseBodyBraceRewriter
                    .MarkLocalsSafeToSplit(
                        semanticModel,
                        syntaxNode);
        }

        // The round-trip check compares the output with this rewritten tree, so a rewrite that
        // lost or duplicated a comment would pass it.
        CommentConservation
            .Verify(
                compilationUnit,
                steps);

        finalModel
            = semanticModel;

        return (CompilationUnitSyntax)syntaxNode;
    }

    private static HashSet<SyntaxKind> CollectSyntaxKinds(
        SyntaxNode root)
    {
        HashSet<SyntaxKind> kindsPresent
            = new();

        foreach (var node in root
                .DescendantNodesAndSelf())
        {
            kindsPresent
                .Add(
                    node.Kind());
        }

        return kindsPresent;
    }

    private static bool RuleSkippedByPrefilter(
        HashSet<SyntaxKind> kindsPresent,
        RuleFactory ruleFactory)
        => ruleFactory
            .PrefilterKind is { } prefilterKind
            && !kindsPresent
                .Contains(
                    prefilterKind);

    private void CollectWarnings(
        CSharpSyntaxRewriter rewriter)
    {
        if (!(rewriter is IWarningSource warningSource))
        {
            return;
        }

        _warnings
            .AddRange(
                warningSource.Warnings);
    }

    /// <summary>
    /// Runs the newspaper method ordering (spec § 7, step 3) on a tree that has been through
    /// <see cref="RewriterPipeline.Default"/>.
    /// </summary>
    /// <param name="finalModel">Null when the pass was skipped and no rebind happened.</param>
    public static CompilationUnitSyntax RunNewspaperOrder(
        out SemanticModel? finalModel,
        SemanticModel modelForOriginalTree,
        CompilationUnitSyntax syntacticallyRewritten)
    {
        ArgumentNullException
            .ThrowIfNull(
                modelForOriginalTree);

        ArgumentNullException
            .ThrowIfNull(
                syntacticallyRewritten);

        // The rule reorders only a type with two or more methods; with none the costly rebind
        // is skipped.
        if (!HasReorderableMethodSection(
            syntacticallyRewritten))
        {
            finalModel
                = null;

            return syntacticallyRewritten;
        }

        var (
            semanticModel,
            root)
            = Rebind(
                syntacticallyRewritten,
                modelForOriginalTree);

        finalModel
            = semanticModel;

        return (CompilationUnitSyntax)new NewspaperOrderRewriter(
            semanticModel)
            .Visit(
                root);
    }

    private static bool HasReorderableMethodSection(
        CompilationUnitSyntax compilationUnit)
        => compilationUnit
            .DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .Any(
                type =>
                    type
                        .Members
                        .OfType<MethodDeclarationSyntax>()
                        .Count()
                        >= 2);

    /// <summary>
    /// Re-runs <see cref="VarVsExplicitRewriter"/> on a tree that has been through
    /// <see cref="RewriterPipeline.Default"/>, so that one format pass is a fixed point.
    /// </summary>
    /// <remarks>
    /// <see cref="VarVsExplicitRewriter"/> leaves a local declared directly in a switch
    /// section explicit for <c>CaseBodyBraceRewriter</c>, which runs later and braces every
    /// case body. Once braced, the local's parent is a block and it is no longer protected,
    /// so a second format pass would convert it. Settling those declarations here keeps
    /// <c>format(format(x)) == format(x)</c>; the rewriter leaves everything else alone.
    /// </remarks>
    /// <param name="finalModel">Null when the pass was skipped and no rebind happened.</param>
    public static CompilationUnitSyntax RunVarVsExplicitSettlePass(
        out SemanticModel? finalModel,
        SemanticModel modelForOriginalTree,
        CompilationUnitSyntax syntacticallyRewritten)
    {
        ArgumentNullException
            .ThrowIfNull(
                modelForOriginalTree);

        ArgumentNullException
            .ThrowIfNull(
                syntacticallyRewritten);

        // Only a switch statement can have produced a section-protected local; with none the
        // costly rebind is skipped.
        if (!HasSwitchStatement(
            syntacticallyRewritten))
        {
            finalModel
                = null;

            return syntacticallyRewritten;
        }

        var (
            semanticModel,
            root)
            = Rebind(
                syntacticallyRewritten,
                modelForOriginalTree);

        finalModel
            = semanticModel;

        return (CompilationUnitSyntax)new VarVsExplicitRewriter(
            semanticModel)
            .Visit(
                root);
    }

    private static bool HasSwitchStatement(
        CompilationUnitSyntax compilationUnit)
        => compilationUnit
            .DescendantNodes()
            .OfType<SwitchStatementSyntax>()
            .Any();

    // The rewritten root goes back into a tree with the stale tree's options and path
    // (TreeOrigin) and replaces it in the same Compilation, so the caller must go on with the
    // returned root, not the one it passed.
    private static (SemanticModel Model, TRoot Root) Rebind<TRoot>(
        TRoot currentRoot,
        SemanticModel model)
        where TRoot : SyntaxNode
    {
        var previousTree
            = model
                .SyntaxTree;

        if (currentRoot.SyntaxTree == previousTree)
        {
            return (
                model,
                currentRoot);
        }

        var root
            = TreeOrigin
                .Restore(
                    previousTree,
                    currentRoot);

        var compilation
            = model
                .Compilation
                .ReplaceSyntaxTree(
                    previousTree,
                    root.SyntaxTree);

        return (
            compilation
                .GetSemanticModel(
                    root.SyntaxTree),
            root);
    }
}
