using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Composes the project's <see cref="CSharpSyntaxRewriter"/> passes in a fixed
/// deterministic order. Order matters where one rewriter consumes another's output
/// (e.g. <c>ExplicitAccessRewriter</c> must precede <c>ModifierOrderRewriter</c> so
/// the sort sees the canonical access keyword). The full ordering rationale lives in
/// <c>docs/plans/</c> § "Ordering
/// rationale".
/// </summary>
public sealed class RewriterPipeline
{
    private readonly IReadOnlyList<CSharpSyntaxRewriter> _rewriters;

    public RewriterPipeline(
        IReadOnlyList<CSharpSyntaxRewriter> rewriters)
    {
        _rewriters
            = rewriters;
    }

    /// <summary>
    /// The ids of the syntactic rules that are toggleable via
    /// <c>csf_rule_&lt;id&gt; = false</c>. Parallels
    /// <see cref="Semantic.SemanticRewriterPipeline.RuleIds"/> for the syntactic side.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="Semantic.SemanticRewriterPipeline.RuleIds(System.Collections.Generic.IReadOnlySet{string})"/>,
    /// which returns only the ids ACTIVE for a given disabled set, this is the static
    /// catalog of all syntactic rule ids — regardless of which are currently enabled.
    /// </remarks>
    public static IReadOnlyList<string> SyntacticRuleIds { get; }
        = ["explicit_access", "modifier_order", ];

    /// <summary>
    /// The rewriters in pipeline order. Exposed for test introspection only.
    /// </summary>
    internal IReadOnlyList<CSharpSyntaxRewriter> Rewriters
        => _rewriters;

    // LocalFunctionPlacementRewriter runs AFTER the two brace rewriters: it only
    // reorders statements inside a BlockSyntax, so a brace-less switch case or
    // embedded statement must be wrapped into a block first — otherwise the
    // local function is placed only on the next pass and formatting is not
    // idempotent.
    public static RewriterPipeline Default { get; }
        = Build(fileScopedNamespacesAllowed: true);

    // Same pipeline minus FileScopedNamespaceRewriter — for a file whose project
    // targets a C# language version below 10, where `namespace X;` would not
    // compile (CS8370). Selected via For(...).
    private static readonly RewriterPipeline WithoutFileScopedNamespaces
        = Build(
            fileScopedNamespacesAllowed: false);

    /// <summary>
    /// The pipeline to run for a file, applying the block→file-scoped namespace
    /// upgrade only when <paramref name="fileScopedNamespacesAllowed"/> is true
    /// (the file's project is C# 10+), including the syntactic member reorder
    /// only when <paramref name="memberReorderAllowed"/> is true (the file's
    /// <c>.editorconfig</c> did not set <c>csf_reorder_members = false</c>),
    /// hoisting System.* usings first only when
    /// <paramref name="sortSystemDirectivesFirst"/> is true, and skipping any
    /// syntactic rule whose id appears in <paramref name="disabledRuleIds"/>
    /// (<c>explicit_access</c>, <c>modifier_order</c>). With
    /// <paramref name="codeMovesAllowed"/> false (the passes that format an <c>#if</c>
    /// branch the default configuration leaves off) no rewriter that moves code runs: the
    /// namespace upgrade, the using, named-argument and switch-case sorts, the member
    /// reorder and the local-function placement; where code goes is the default
    /// configuration's to decide, and the in-place rules still apply. The cached singletons
    /// assume all defaults (no rules disabled); any non-default build goes through the
    /// fresh path.
    /// </summary>
    public static RewriterPipeline For(
        bool fileScopedNamespacesAllowed,
        bool codeMovesAllowed = true,
        IReadOnlySet<string>? disabledRuleIds = null,
        IReadOnlyDictionary<string, string>? keptMemberOrderTypes = null,
        bool memberReorderAllowed = true,
        bool sortSystemDirectivesFirst = true)
    {
        // The cached singletons assume the default (sort System first, all rules
        // enabled, code moves allowed, no workspace-kept member order); any non-default
        // build goes through the fresh path.
        if (!codeMovesAllowed
            || !memberReorderAllowed
            || !sortSystemDirectivesFirst
            || keptMemberOrderTypes is not null
            || AnySyntacticRuleDisabled(disabledRuleIds))
        {
            return Build(
                codeMovesAllowed: codeMovesAllowed,
                disabledRuleIds: disabledRuleIds,
                fileScopedNamespacesAllowed: fileScopedNamespacesAllowed,
                keptMemberOrderTypes: keptMemberOrderTypes,
                memberReorderAllowed: memberReorderAllowed,
                sortSystemDirectivesFirst: sortSystemDirectivesFirst);
        }

        return fileScopedNamespacesAllowed
            ? Default
            : WithoutFileScopedNamespaces;
    }

    private static bool AnySyntacticRuleDisabled(
        IReadOnlySet<string>? disabledRuleIds)
        => disabledRuleIds is not null
            && SyntacticRuleIds
                .Any(
                    disabledRuleIds.Contains);

    // The pipeline is a single ordered list. `FileScopedNamespaceRewriter` (file-scoped
    // namespaces need C# 10), `MemberReorderRewriter` (gated off by
    // `csf_reorder_members = false`), `ExplicitAccessRewriter` (gated off by
    // `csf_rule_explicit_access = false`), and `ModifierOrderRewriter` (gated off by
    // `csf_rule_modifier_order = false`) are the conditional stages, each inserted at
    // its fixed slot when allowed.
    private static RewriterPipeline Build(
        bool fileScopedNamespacesAllowed,
        bool codeMovesAllowed = true,
        IReadOnlySet<string>? disabledRuleIds = null,
        IReadOnlyDictionary<string, string>? keptMemberOrderTypes = null,
        bool memberReorderAllowed = true,
        bool sortSystemDirectivesFirst = true)
    {
        List<CSharpSyntaxRewriter> rewriters
            = new()
            {
                new AttributeListSplitterRewriter(),
                new SplitVariableDeclarationRewriter(),
            };

        if (fileScopedNamespacesAllowed
            && codeMovesAllowed)
        {
            rewriters
                .Add(
                    new FileScopedNamespaceRewriter());
        }

        if (disabledRuleIds is null
            || !disabledRuleIds
                .Contains(
                    "explicit_access"))
        {
            rewriters
                .Add(
                    new ExplicitAccessRewriter());
        }

        if (disabledRuleIds is null
            || !disabledRuleIds
                .Contains(
                    "modifier_order"))
        {
            rewriters
                .Add(
                    new ModifierOrderRewriter());
        }

        if (codeMovesAllowed)
        {
            rewriters
                .AddRange(
                    [
                        new AlphabetizeUsingsRewriter(
                            sortSystemDirectivesFirst),
                        new AlphabetizeSwitchCasesRewriter(),
                    ]);
        }

        if (memberReorderAllowed
            && codeMovesAllowed)
        {
            rewriters
                .Add(
                    new MemberReorderRewriter(
                        keptMemberOrderTypes));
        }

        rewriters
            .AddRange(
                [
                    new BareEmbeddedStatementBraceRewriter(),
                    new CaseBodyBraceRewriter(),
                ]);

        if (codeMovesAllowed)
        {
            rewriters
                .Add(
                    new LocalFunctionPlacementRewriter());
        }

        rewriters
            .AddRange(
                [
                    new CanonicalTodoRewriter(),
                    new EmptyObjectInitializerRewriter(),
                    new RedundantEmptyStatementRewriter(),
                    new TrailingCommaRewriter(),
                ]);

        return new RewriterPipeline(
            rewriters);
    }

    /// <summary>
    /// Runs every rewriter in order, then checks that the comments came through: none
    /// dropped, none duplicated (<see cref="CommentConservation"/>). The round-trip check
    /// compares the output with the rewritten tree, so it cannot see a rewriter's loss.
    /// </summary>
    public CompilationUnitSyntax Run(
        CompilationUnitSyntax compilationUnit)
    {
        SyntaxNode syntaxNode
            = compilationUnit;

        foreach (CSharpSyntaxRewriter rewriter in _rewriters)
        {
            syntaxNode
                = rewriter
                    .Visit(
                        syntaxNode);
        }

        var rewritten
            = (CompilationUnitSyntax)syntaxNode;

        CommentConservation
            .Verify(
                compilationUnit,
                rewritten,
                _rewriters);

        return rewritten;
    }
}
