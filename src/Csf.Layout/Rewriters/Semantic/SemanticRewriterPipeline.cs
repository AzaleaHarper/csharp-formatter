using System.Collections.Frozen;
using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Composes the project's <em>semantic</em> <see cref="CSharpSyntaxRewriter"/> passes —
/// the spec § 4.12 rewrites that need a <see cref="SemanticModel"/> to be sound.
/// </summary>
/// <remarks>
/// <para>
/// This is spec § 6 "mega-pass 1": it runs <em>before</em>
/// <see cref="RewriterPipeline.Default"/> and only in workspace mode, when a
/// <see cref="SemanticModel"/> is available. Each rewriter is constructed with that
/// model so it can resolve symbols. File-only mode skips this pipeline entirely and the
/// affected rewrites degrade to warnings (spec § 4.12).
/// </para>
/// <para>
/// A <see cref="SemanticModel"/> is bound to one specific <see cref="SyntaxTree"/>;
/// calling <c>GetSymbolInfo</c>/<c>GetTypeInfo</c> on a node from any <em>other</em>
/// tree throws. Because each rewriter rewrites the tree, the model handed to a later
/// rewriter would otherwise be stale. <see cref="Run"/> therefore re-binds a fresh
/// model against the rewritten tree before every pass — see <see cref="Rebind"/>.
/// </para>
/// </remarks>
public sealed class SemanticRewriterPipeline
{
    /// <summary>
    /// Rule id of <see cref="VarVsExplicitRewriter"/>. Shared with
    /// <see cref="Csf.Layout.CSharpDocBuilder"/> so its idempotency re-pass
    /// (<see cref="RunVarVsExplicitSettlePass"/>) is gated by the same id this pipeline
    /// filters on — disabling the rule must suppress both runs.
    /// </summary>
    public const string VarVsExplicitRuleId
        = "var_vs_explicit";

    // The rules that delete code together with the comments on it: an unused private
    // member's doc comment, a removed using's trailing note. The comment check lets
    // these drop comments; every other rewrite must keep each one exactly once.
    private static readonly FrozenSet<string> CommentDroppingRuleIds
        = new[]
        {
            "unused_private_member",
            "unused_using",
        }
            .ToFrozenSet(
                StringComparer.Ordinal);

    private readonly SemanticModel _initialModel;

    /// <summary>
    /// Factories rather than constructed rewriters: each rewriter is built fresh per
    /// pass against the re-bound model, so its symbol queries always hit the tree it
    /// is currently visiting. The factory order is the pass order.
    /// </summary>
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
    /// Non-fatal advisory messages accumulated by <see cref="Run"/> from every
    /// <see cref="IWarningSource"/> pass — e.g. a public member a naming rewriter
    /// declined to rename because the rename would break callers (spec § 4.12).
    /// </summary>
    public IReadOnlyList<string> Warnings
        => _warnings;

    /// <summary>
    /// Returns the ordered set of <see cref="RuleFactory"/> instances for the given
    /// version-gate flags. The order is the semantic pass order and is load-bearing
    /// for output — do not reorder.
    /// </summary>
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
        // Raw string literals are a C# 11 feature; converting to them under an
        // older language version fails with CS8936 / CS8967. The rewriter keeps
        // its original pipeline position (after LinqQueryToMethod) when allowed,
        // and is omitted entirely when the project's effective version is < 11.
        RuleFactory[] longStringToRaw
            = rawStringLiteralsAllowed
                ? [
                    new RuleFactory(
                        Create: _ => new LongStringToRawRewriter(),
                        Id: "long_string_to_raw",
                        Scope: RuleScope.IntraFile)
                ]
                : [];

        // The bare target-typed `default` literal is a C# 7.1 feature; emitting it
        // under an older version is a hard error (CS8107). csf gates it at major 8
        // (CSharpVersion is major-version-only). The rewriter keeps its alphabetical
        // pipeline position (before TargetTypedNew) when allowed, and is omitted
        // entirely when the project's effective version is < 8.
        RuleFactory[] targetTypedDefault
            = targetTypedDefaultAllowed
                ? [
                    new RuleFactory(
                        Create: semanticModel =>
                            new TargetTypedDefaultRewriter(
                                semanticModel),
                        Id: "target_typed_default",
                        Scope: RuleScope.IntraFile)
                ]
                : [];

        // The switch expression (`x switch { … }`) is a C# 8 feature; emitting it
        // under an older language version is a hard error (CS8400 / CS8370). The
        // rewriter keeps its alphabetical pipeline position (after
        // StripRedundantParens) when allowed, and is omitted entirely when the
        // project's effective version is < 8.
        RuleFactory[] switchToExpression
            = switchExpressionAllowed
                ? [
                    new RuleFactory(
                        Create: semanticModel =>
                            new SwitchToExpressionRewriter(
                                semanticModel),
                        Id: "switch_to_expression",
                        PrefilterKind: SyntaxKind.SwitchStatement,
                        Scope: RuleScope.IntraFile)
                ]
                : [];

        // Target-typed `new()` is a C# 9 feature; emitting it under an older
        // language version is a hard error (CS8400). The rewriter keeps its
        // alphabetical pipeline position (after SwitchToExpression) when allowed,
        // and is omitted entirely when the project's effective version is < 9.
        RuleFactory[] targetTypedNew
            = targetTypedNewAllowed
                ? [
                    new RuleFactory(
                        Create: semanticModel =>
                            new TargetTypedNewRewriter(
                                semanticModel),
                        Id: "target_typed_new",
                        Scope: RuleScope.IntraFile)
                ]
                : [];

        return [
            new RuleFactory(
                Create: semanticModel =>
                    new CompoundAssignmentRewriter(
                        semanticModel),
                Id: "compound_assignment",
                Scope: RuleScope.IntraFile),
            new RuleFactory(
                Create: semanticModel =>
                    new ConcatToInterpolationRewriter(
                        semanticModel,
                        concatMergeLedger),
                Id: "concat_to_interpolation",
                PrefilterKind: SyntaxKind.AddExpression,
                Scope: RuleScope.IntraFile),
            new RuleFactory(
                Create: semanticModel => new InvertIfRewriter(semanticModel),
                Id: "invert_if",
                Scope: RuleScope.IntraFile),
            new RuleFactory(
                Create: semanticModel =>
                    new LinqQueryToMethodRewriter(
                        semanticModel),
                Id: "linq_query_to_method",
                PrefilterKind: SyntaxKind.QueryExpression,
                Scope: RuleScope.IntraFile),
            ..longStringToRaw,
            new RuleFactory(
                Create: semanticModel =>
                    new NullCheckToPatternRewriter(
                        semanticModel,
                        notPatternAllowed),
                Id: "null_check_to_pattern",
                Scope: RuleScope.IntraFile),
            new RuleFactory(
                Create: semanticModel =>
                    new RedundantBaseQualifierRewriter(
                        semanticModel),
                Id: "redundant_base_qualifier",
                Scope: RuleScope.IntraFile),
            new RuleFactory(
                // Multi-TFM safety (spec § 6): element 0 is the rebound primary model; the extras are
                // this file's models in the project's OTHER TFM compilations, so a cast identity under
                // the newest TFM but narrowing / nullability-changing under an older one is KEPT.
                // extraTfmModels is empty/null for a single-TFM project or the no-workspace path → a
                // 1-element list → byte-identical. projectHasApproximateTfmReferences is the
                // conservative FLOOR (reference-type casts only): when the project has any
                // host-fallback TFM the per-TFM models carry net11's nullable annotations (a lie csf
                // can't prove against), so the rewriter keeps every reference-type cast; a value-type
                // identity cast is nullable-insensitive and still folds.
                Create: semanticModel =>
                    new RedundantCastRewriter(
                        WithExtraTfmModels(
                            extraTfmModels,
                            semanticModel),
                        projectHasApproximateTfmReferences),
                Id: "redundant_cast",
                Scope: RuleScope.IntraFile),
            new RuleFactory(
                Create: semanticModel =>
                    new RedundantElseRewriter(
                        semanticModel),
                Id: "redundant_else",
                Scope: RuleScope.IntraFile),
            new RuleFactory(
                // Multi-TFM safety (spec § 6): element 0 is the rebound primary model (every
                // existing self-gate is decided against it); the extras are this file's models in
                // the project's OTHER TFM compilations, so a `!` redundant under the newest TFM but
                // load-bearing under an older one is KEPT. extraTfmModels is empty/null for a
                // single-TFM project or the no-workspace path → a 1-element list → byte-identical.
                // projectHasApproximateTfmReferences is the conservative FLOOR: when the project has
                // any host-fallback TFM the per-TFM models carry net11's annotations (a lie csf can't
                // prove against), so the rewriter skips the strip entirely and keeps every `!`.
                Create: semanticModel =>
                    new RedundantNullForgivingRewriter(
                        WithExtraTfmModels(
                            extraTfmModels,
                            semanticModel),
                        projectHasApproximateTfmReferences),
                Id: "redundant_null_forgiving",
                PrefilterKind: SyntaxKind.SuppressNullableWarningExpression,
                Scope: RuleScope.IntraFile),
            new RuleFactory(
                Create: semanticModel =>
                    new StripRedundantParensRewriter(
                        semanticModel),
                Id: "strip_redundant_parens",
                Scope: RuleScope.IntraFile),
            ..switchToExpression,
            ..targetTypedDefault,
            ..targetTypedNew,
            new RuleFactory(
                Create: semanticModel =>
                    new ThisQualifierStripRewriter(
                        semanticModel),
                Id: "this_qualifier_strip",
                Scope: RuleScope.IntraFile),
            new RuleFactory(
                // Multi-TFM safety (spec § 6), CONSERVATIVE GATE — not a fold. element 0 is the
                // rebound primary model (all removal logic uses it); the extras are this file's models
                // in the project's OTHER TFM compilations, threaded ONLY so the rewriter can tell the
                // project is multi-TFM (more than one model). Unlike the cheap per-node removal rules,
                // this rule's signals are WHOLE-COMPILATION (CS0169/CS0414 diagnostics + the
                // reachability walk over every tree) and are paid per file, so folding them over every
                // per-TFM compilation is prohibitive at scale (the measured Newtonsoft.Json regression
                // — see the rewriter remarks). So a MULTI-TFM file removes NOTHING (a safe
                // false-negative ≈ today's shallow-parser-conservative behaviour); the FULL removal
                // runs only for a single-TFM project. extraTfmModels empty/null (single-TFM project /
                // no-workspace) → 1-element list → full removal, byte-identical.
                Create: semanticModel =>
                    new UnusedPrivateMemberRewriter(
                        WithExtraTfmModels(
                            extraTfmModels,
                            semanticModel),
                        workspaceIsFullySound,
                        fileHasDeadMemberCandidates,
                        stringValuesOfTheRun),
                Id: "unused_private_member",
                Scope: RuleScope.CrossFile),
            new RuleFactory(
                // Multi-TFM safety (spec § 6): element 0 is the rebound primary model; the extras are
                // this file's models in the project's OTHER TFM compilations, so a using needed only
                // inside one TFM's `#if` branch is SEEN as used by that TFM and KEPT. FOLD-ONLY — NO
                // projectHasApproximateTfmReferences gate: a using unused under net11's API superset is
                // unused under an older TFM's subset, and the host-fallback floor only ever resolves
                // MORE names (keeping a using), so the intersection fold is host-fallback-safe.
                // extraTfmModels empty/null (single-TFM project / no-workspace) → 1-element list →
                // byte-identical.
                Create: semanticModel =>
                    new UnusedUsingRewriter(
                        WithExtraTfmModels(
                            extraTfmModels,
                            semanticModel)),
                Id: "unused_using",
                Scope: RuleScope.IntraFile),
            new RuleFactory(
                Create: semanticModel =>
                    new VarVsExplicitRewriter(
                        semanticModel),
                Id: VarVsExplicitRuleId,
                Scope: RuleScope.IntraFile),
            new RuleFactory(
                // Last: it reads the final arguments and values, after every rule that rewrites
                // them (a cast dropped, a concatenation turned into an interpolation).
                Create: semanticModel =>
                    new AlphabetizeCallSiteRewriter(
                        semanticModel),
                Id: "alphabetize_call_sites",
                Scope: RuleScope.IntraFile),
        ];
    }

    // The full per-TFM model list for the multi-TFM removal-safety fold: the rebound
    // <paramref name="primaryModel"/> as element 0 (today's single bound model — every existing
    // self-gate decides against it), followed by the file's models in the project's OTHER TFM
    // compilations. A null/empty <paramref name="extraTfmModels"/> (single-TFM project or the
    // no-workspace path) yields a 1-element list, so the fold is byte-identical to the prior
    // single-model behaviour.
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
    /// Builds the default ordered set of semantic rewriters for the given model.
    /// Plan 4 Tasks 13–22 each append one rewriter factory.
    /// </summary>
    /// <remarks>
    /// <see cref="NewspaperOrderRewriter"/> is <em>not</em> in this list: it must
    /// run <em>after</em> the syntactic <c>MemberReorderRewriter</c> (which would
    /// otherwise re-alphabetise the methods section and undo the newspaper order),
    /// so <see cref="Csf.Layout.CSharpDocBuilder"/> runs it as a final semantic
    /// pass after <see cref="RewriterPipeline.Default"/> — see
    /// <see cref="RunNewspaperOrder"/>.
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
    /// Public-facing: <c>true</c> iff any rule whose <see cref="RuleFactory.Scope"/> is
    /// <see cref="RuleScope.CrossFile"/> is enabled (i.e. not in <paramref
    /// name="disabledRuleIds"/>) under csf's production rule set.
    ///
    /// Uses the SUPERSET of rule factories — every language-version gate at <c>true</c>
    /// — so that a CrossFile rule which is version-gated OUT for the current project
    /// still contributes to the cache-key decision. Over-inclusion is safe (extra cache
    /// misses); under-inclusion would risk a stale hit and is strictly worse.
    /// </summary>
    public static bool HasCrossFileRules(
        IReadOnlySet<string> disabledRuleIds)
    {
        ArgumentNullException
            .ThrowIfNull(
                disabledRuleIds);

        return HasCrossFileRules(
            disabledRuleIds,
            ruleFactories: AllRuleFactories(
                notPatternAllowed: true,
                rawStringLiteralsAllowed: true,
                switchExpressionAllowed: true,
                targetTypedDefaultAllowed: true,
                targetTypedNewAllowed: true));
    }

    /// <summary>
    /// Test-seam parameterized form: caller supplies the factory list explicitly.
    /// Production callers should use the no-factory-list overload above.
    /// </summary>
    internal static bool HasCrossFileRules(
        IReadOnlySet<string> disabledRuleIds,
        IReadOnlyList<RuleFactory> ruleFactories)
        => ruleFactories
            .Where(
                ruleFactory =>
                    !disabledRuleIds
                        .Contains(
                            ruleFactory.Id))
            .Any(ruleFactory => ruleFactory.Scope == RuleScope.CrossFile);

    /// <summary>
    /// Returns the ids of the rules that would be included in the pipeline for the
    /// given disabled set. All version-gate flags are assumed <c>true</c>
    /// (maximum rule set), so every REGISTERED id is returned when <paramref
    /// name="disabledRuleIds"/> is empty — including any default-off rule (the
    /// <c>Csf.Domain.DefaultDisabledRules</c> set is currently empty, so today every
    /// registered id is on by default). Production callers pass the resolved
    /// <c>CsfOptions.DisabledRuleIds</c>, which folds in both that default-off set and
    /// the user's <c>.editorconfig</c> opt-outs.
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

        // One syntactic walk to collect every SyntaxKind present in the tree.
        // Each rule declaring a PrefilterKind that this set does not contain is then
        // skipped — avoiding its Rebind + rewriter construction + Visit. Sound: if a
        // rule transforms only nodes of kind K and the tree has no K, the rule has
        // nothing to do. Over-inclusion (kinds appearing in the set that the rule
        // would still ignore at the bind layer) is safe; under-inclusion would risk a
        // missed transform and is structurally avoided by walking ALL descendants.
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

        // The case-brace rule (syntactic, later) may hoist a local that switch sections
        // share only when splitting its declaration cannot change what compiles. For a
        // named type that takes knowing it is not a ref struct, which only binding tells:
        // mark the ones the model clears. An unmarked named type stays where it is.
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

        // The round-trip check compares the output with this rewritten tree, so a rewrite
        // that lost or copied a comment would pass it (2026-12-12: strip_redundant_parens
        // dropped `(Name(x) // note` ⏎ `)`'s comment with the parentheses). Hold the
        // semantic rewrites to the comment count, as the syntactic pipeline is.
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
    /// Runs the § 4.7-step-3 newspaper member ordering against a tree that has
    /// already been through <see cref="RewriterPipeline.Default"/>. This is a
    /// separate entry point because <see cref="NewspaperOrderRewriter"/> refines
    /// the methods section <em>after</em> the syntactic kind-grouping reorder; it
    /// re-binds a fresh model against the post-syntactic tree before visiting.
    /// </summary>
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

        // Fast path: the newspaper rule only ever reorders a type with ≥ 2
        // methods. When no type qualifies, skip the pass — and, more importantly,
        // its costly SemanticModel rebind — entirely. This is a pure syntactic
        // check, sound because NewspaperOrderRewriter would itself no-op here.
        if (!HasReorderableMethodSection(
            syntacticallyRewritten))
        {
            // No rebind happened — finalModel is null (caller retains the model
            // from the previous step).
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
    /// IDEMPOTENCY GUARD. Re-runs <see cref="VarVsExplicitRewriter"/> against a tree
    /// that has already been through <see cref="RewriterPipeline.Default"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="VarVsExplicitRewriter"/> deliberately leaves a local declared
    /// <em>directly</em> in a <c>switch</c> section explicit — its sibling
    /// <c>CaseBodyBraceRewriter</c> can only hoist a shared cross-section local when
    /// the local has an explicit type. But <c>CaseBodyBraceRewriter</c> runs later, in
    /// <see cref="RewriterPipeline.Default"/>, and braces every case body: once braced,
    /// the local's parent is the new <see cref="BlockSyntax"/>, not the switch section,
    /// so it is no longer protected. A SECOND format pass — fed the already-braced tree
    /// — would then convert it, breaking <c>format(format(x)) == format(x)</c>.
    /// </para>
    /// <para>
    /// Running <see cref="VarVsExplicitRewriter"/> once more here, after the case
    /// bodies are braced, settles exactly those declarations in the FIRST pass, so the
    /// output is a fixed point. The rewriter is idempotent — a <c>var</c> local is left
    /// alone and a hoisted <c>Type name;</c> declaration has no initializer to infer
    /// from — so this re-pass cannot disturb anything else.
    /// </para>
    /// </remarks>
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

        // Fast path: only a switch statement can have produced a section-protected
        // local; with no switch the re-pass is a guaranteed no-op, so skip it and its
        // costly SemanticModel rebind entirely.
        if (!HasSwitchStatement(
            syntacticallyRewritten))
        {
            // No rebind happened — finalModel is null (caller retains the model
            // from the previous step).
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

    /// <summary>
    /// Returns a <see cref="SemanticModel"/> bound to <paramref name="currentRoot"/>'s
    /// rewrite, and the root it is bound to: the caller goes on with that root. When the
    /// previous pass rewrote the tree, the rewritten root is put back into a tree with the
    /// stale tree's parse options and path (<see cref="TreeOrigin"/>) and that tree replaces
    /// the stale one inside the same <see cref="Compilation"/>; an unchanged tree reuses the
    /// existing model untouched.
    /// </summary>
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
