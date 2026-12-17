using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Runs the syntactic <see cref="CSharpSyntaxRewriter"/> passes in a fixed order. Order
/// matters where one pass consumes another's output: <c>ExplicitAccessRewriter</c> precedes
/// <c>ModifierOrderRewriter</c> so the sort sees the added access keyword.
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
    /// Every syntactic rule id that <c>csf_rule_&lt;id&gt; = false</c> can switch off, whether
    /// or not it is currently enabled.
    /// </summary>
    public static IReadOnlyList<string> SyntacticRuleIds { get; }
        =
        [
            "array_initializer_to_collection",
            "explicit_access",
            "modifier_order",
        ];

    /// <summary>
    /// The rewriters in pipeline order. Exposed for test introspection only.
    /// </summary>
    internal IReadOnlyList<CSharpSyntaxRewriter> Rewriters
        => _rewriters;

    // LocalFunctionPlacementRewriter reorders only inside a block, so it must follow the
    // two brace rewriters or a local function in a bare body moves only on the next run.
    public static RewriterPipeline Default { get; }
        = Build(
            fileScopedNamespacesAllowed: true);

    // Below C# 10 `namespace X;` does not compile (CS8370).
    private static readonly RewriterPipeline WithoutFileScopedNamespaces
        = Build(
            fileScopedNamespacesAllowed: false);

    /// <summary>
    /// The pipeline for a file, given its project's language version and its run-level
    /// options.
    /// </summary>
    /// <param name="codeMovesAllowed">False for the passes that format an <c>#if</c> branch the
    /// default configuration leaves off (spec § 14): where code goes is the default
    /// configuration's to decide, so no rewriter that moves code runs.</param>
    /// <param name="collectionExpressionsAllowed">False below C# 12.</param>
    /// <param name="typePatternsAllowed">False below C# 9.</param>
    public static RewriterPipeline For(
        bool fileScopedNamespacesAllowed,
        bool codeMovesAllowed = true,
        bool collectionExpressionsAllowed = true,
        IReadOnlySet<string>? disabledRuleIds = null,
        bool memberReorderAllowed = true,
        bool sortSystemDirectivesFirst = true,
        bool typePatternsAllowed = true)
    {
        // The cached singletons assume every default.
        if (!codeMovesAllowed
            || !collectionExpressionsAllowed
            || !memberReorderAllowed
            || !sortSystemDirectivesFirst
            || !typePatternsAllowed
            || AnySyntacticRuleDisabled(
                disabledRuleIds))
        {
            return Build(
                fileScopedNamespacesAllowed,
                codeMovesAllowed: codeMovesAllowed,
                collectionExpressionsAllowed: collectionExpressionsAllowed,
                disabledRuleIds: disabledRuleIds,
                memberReorderAllowed: memberReorderAllowed,
                sortSystemDirectivesFirst: sortSystemDirectivesFirst,
                typePatternsAllowed: typePatternsAllowed);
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

    private static RewriterPipeline Build(
        bool fileScopedNamespacesAllowed,
        bool codeMovesAllowed = true,
        bool collectionExpressionsAllowed = true,
        IReadOnlySet<string>? disabledRuleIds = null,
        bool memberReorderAllowed = true,
        bool sortSystemDirectivesFirst = true,
        bool typePatternsAllowed = true)
    {
        List<CSharpSyntaxRewriter> rewriters
            = new()
            {
                new AttributeListSplitterRewriter(),
                new SplitVariableDeclarationRewriter(),
            };

        if (fileScopedNamespacesAllowed && codeMovesAllowed)
        {
            rewriters
                .Add(
                    new FileScopedNamespaceRewriter());
        }

        if (RuleEnabled(
            disabledRuleIds,
            "explicit_access"))
        {
            rewriters
                .Add(
                    new ExplicitAccessRewriter());
        }

        if (RuleEnabled(
            disabledRuleIds,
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

        if (memberReorderAllowed && codeMovesAllowed)
        {
            rewriters
                .Add(
                    new MemberReorderRewriter());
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
                    new EmptyPropertyPatternRewriter(
                        typePatternsAllowed),
                    new RedundantEmptyStatementRewriter(),
                    new RedundantLambdaParenthesesRewriter(),
                ]);

        // Below C# 12 a collection expression does not compile (CS8652); the rewriter
        // precedes the trailing-comma pass so the new list gets its comma in the same run.
        if (collectionExpressionsAllowed
            && RuleEnabled(
                disabledRuleIds,
                "array_initializer_to_collection"))
        {
            rewriters
                .Add(
                    new ArrayInitializerToCollectionRewriter());
        }

        rewriters
            .Add(
                new TrailingCommaRewriter());

        return new RewriterPipeline(
            rewriters);
    }

    private static bool RuleEnabled(
        IReadOnlySet<string>? disabledRuleIds,
        string ruleId)
        => disabledRuleIds is null
        || !disabledRuleIds
            .Contains(
                ruleId);

    /// <summary>
    /// Runs every rewriter in order, then checks that no comment was dropped or duplicated:
    /// the round-trip check compares against the rewritten tree and cannot see such a loss.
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

        CommentConservation.Verify(
            compilationUnit,
            rewritten,
            _rewriters);

        return rewritten;
    }
}
