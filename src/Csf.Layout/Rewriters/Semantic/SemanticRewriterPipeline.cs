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
    private readonly SemanticModel _initialModel;

    /// <summary>
    /// Factories rather than constructed rewriters: each rewriter is built fresh per
    /// pass against the re-bound model, so its symbol queries always hit the tree it
    /// is currently visiting. The factory order is the pass order.
    /// </summary>
    private readonly IReadOnlyList<Func<SemanticModel, CSharpSyntaxRewriter>> _rewriterFactories;

    private readonly List<string> _warnings
        = [];

    public SemanticRewriterPipeline(
        SemanticModel initialModel,
        IReadOnlyList<Func<SemanticModel, CSharpSyntaxRewriter>> rewriterFactories)
    {
        ArgumentNullException.ThrowIfNull(
            initialModel);

        ArgumentNullException.ThrowIfNull(
            rewriterFactories);

        _initialModel
            = initialModel;

        _rewriterFactories
            = rewriterFactories;
    }

    /// <summary>
    /// Non-fatal advisory messages accumulated by <see cref="Run"/> from every
    /// <see cref="IWarningSource"/> pass — e.g. a public member a naming rewriter
    /// declined to rename because the rename would break callers (spec § 4.12).
    /// </summary>
    public IReadOnlyList<string> Warnings
        => _warnings;

    /// <summary>
    /// Builds the default ordered set of semantic rewriters for the given model.
    /// Plan 4 Tasks 13–22 each append one rewriter factory.
    /// </summary>
    /// <remarks>
    /// The Task-22 naming rewriters — <see cref="AsyncSuffixRewriter"/>,
    /// <see cref="BoolPrefixRewriter"/>, <see cref="RenameLocalsRewriter"/> — run
    /// here in mega-pass 1. The fourth Task-22 rewriter,
    /// <see cref="NewspaperOrderRewriter"/>, is <em>not</em> in this list: it must
    /// run <em>after</em> the syntactic <c>MemberReorderRewriter</c> (which would
    /// otherwise re-alphabetise the methods section and undo the newspaper order),
    /// so <see cref="Csf.Layout.CSharpDocBuilder"/> runs it as a final semantic
    /// pass after <see cref="RewriterPipeline.Default"/> — see
    /// <see cref="RunNewspaperOrder"/>.
    /// </remarks>
    public static SemanticRewriterPipeline Build(
        SemanticModel model,
        bool notPatternAllowed = true,
        bool rawStringLiteralsAllowed = true,
        bool targetTypedDefaultAllowed = true,
        bool targetTypedNewAllowed = true)
    {
        ArgumentNullException.ThrowIfNull(
            model);

        // Raw string literals are a C# 11 feature; converting to them under an
        // older language version fails with CS8936 / CS8967. The rewriter keeps
        // its original pipeline position (after LinqQueryToMethod) when allowed,
        // and is omitted entirely when the project's effective version is < 11.
        Func<SemanticModel, CSharpSyntaxRewriter>[] longStringToRaw
            = rawStringLiteralsAllowed
                ? [
                    _ => new LongStringToRawRewriter()
                ]
                : [];

        // The bare target-typed `default` literal is a C# 7.1 feature; emitting it
        // under an older version is a hard error (CS8107). csf gates it at major 8
        // (CSharpVersion is major-version-only). The rewriter keeps its alphabetical
        // pipeline position (before TargetTypedNew) when allowed, and is omitted
        // entirely when the project's effective version is < 8.
        Func<SemanticModel, CSharpSyntaxRewriter>[] targetTypedDefault
            = targetTypedDefaultAllowed
                ? [
                    semanticModel => new TargetTypedDefaultRewriter(semanticModel)
                ]
                : [];

        // Target-typed `new()` is a C# 9 feature; emitting it under an older
        // language version is a hard error (CS8400). The rewriter keeps its
        // alphabetical pipeline position (after SwitchToExpression) when allowed,
        // and is omitted entirely when the project's effective version is < 9.
        Func<SemanticModel, CSharpSyntaxRewriter>[] targetTypedNew
            = targetTypedNewAllowed
                ? [
                    semanticModel => new TargetTypedNewRewriter(semanticModel)
                ]
                : [];

        return new SemanticRewriterPipeline(
            model,
            [
                semanticModel => new AsyncSuffixRewriter(semanticModel),
                semanticModel => new BoolPrefixRewriter(semanticModel),
                semanticModel => new CompoundAssignmentRewriter(semanticModel),
                semanticModel => new ConcatToInterpolationRewriter(semanticModel),
                semanticModel => new InvertIfRewriter(semanticModel),
                semanticModel => new LinqQueryToMethodRewriter(semanticModel),
                ..longStringToRaw,
                semanticModel => new NullCheckToPatternRewriter(semanticModel, notPatternAllowed),
                semanticModel => new RedundantBaseQualifierRewriter(semanticModel),
                semanticModel => new RedundantCastRewriter(semanticModel),
                semanticModel => new RedundantElseRewriter(semanticModel),
                semanticModel => new RedundantNullForgivingRewriter(semanticModel),
                semanticModel => new RenameLocalsRewriter(semanticModel),
                semanticModel => new StripRedundantParensRewriter(semanticModel),
                semanticModel => new SwitchToExpressionRewriter(semanticModel),
                ..targetTypedDefault,
                ..targetTypedNew,
                semanticModel => new ThisQualifierStripRewriter(semanticModel),
                semanticModel => new UnusedUsingRewriter(semanticModel),
                semanticModel => new VarVsExplicitRewriter(semanticModel),
            ]);
    }

    public CompilationUnitSyntax Run(
        CompilationUnitSyntax compilationUnit)
    {
        SyntaxNode syntaxNode
            = compilationUnit;

        var semanticModel
            = _initialModel;

        foreach (Func<SemanticModel, CSharpSyntaxRewriter> rewriterFactory in _rewriterFactories)
        {
            semanticModel
                = Rebind(
                    syntaxNode,
                    semanticModel);

            CSharpSyntaxRewriter cSharpSyntaxRewriter
                = rewriterFactory(
                    semanticModel);

            syntaxNode
                = cSharpSyntaxRewriter
                    .Visit(
                        syntaxNode)!;

            CollectWarnings(
                cSharpSyntaxRewriter);
        }

        return (CompilationUnitSyntax)syntaxNode;
    }

    /// <summary>
    /// Returns a <see cref="SemanticModel"/> bound to <paramref name="currentRoot"/>.
    /// When the previous pass rewrote the tree, the model is rebuilt by swapping the
    /// stale tree for the rewritten one inside the same <see cref="Compilation"/>; an
    /// unchanged tree reuses the existing model untouched.
    /// </summary>
    private static SemanticModel Rebind(
        SyntaxNode currentRoot,
        SemanticModel model)
    {
        var previousTree
            = model
                .SyntaxTree;

        if (currentRoot.SyntaxTree == previousTree)
        {
            return model;
        }

        var rewrittenTree
            = currentRoot
                .SyntaxTree;

        var compilation
            = model
                .Compilation
                .ReplaceSyntaxTree(
                    previousTree,
                    rewrittenTree);

        return compilation
            .GetSemanticModel(
                rewrittenTree);
    }

    private void CollectWarnings(
        CSharpSyntaxRewriter rewriter)
    {
        if (!(rewriter is IWarningSource warningSource))
        {
            return;
        }

        _warnings
            .AddRange(
                warningSource
                    .Warnings);
    }

    /// <summary>
    /// Runs the § 4.7-step-3 newspaper member ordering against a tree that has
    /// already been through <see cref="RewriterPipeline.Default"/>. This is a
    /// separate entry point because <see cref="NewspaperOrderRewriter"/> refines
    /// the methods section <em>after</em> the syntactic kind-grouping reorder; it
    /// re-binds a fresh model against the post-syntactic tree before visiting.
    /// </summary>
    public static CompilationUnitSyntax RunNewspaperOrder(
        SemanticModel modelForOriginalTree,
        CompilationUnitSyntax syntacticallyRewritten)
    {
        ArgumentNullException.ThrowIfNull(
            modelForOriginalTree);

        ArgumentNullException.ThrowIfNull(
            syntacticallyRewritten);

        // Fast path: the newspaper rule only ever reorders a type with ≥ 2
        // methods. When no type qualifies, skip the pass — and, more importantly,
        // its costly SemanticModel rebind — entirely. This is a pure syntactic
        // check, sound because NewspaperOrderRewriter would itself no-op here.
        if (!HasReorderableMethodSection(
            syntacticallyRewritten))
        {
            return syntacticallyRewritten;
        }

        var semanticModel
            = Rebind(
                syntacticallyRewritten,
                modelForOriginalTree);

        return (CompilationUnitSyntax)new NewspaperOrderRewriter(
            semanticModel)
            .Visit(
                syntacticallyRewritten)!;
    }

    private static bool HasReorderableMethodSection(
        CompilationUnitSyntax compilationUnit)
        => compilationUnit
            .DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .Any(type => type.Members.OfType<MethodDeclarationSyntax>().Count() >= 2);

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
        SemanticModel modelForOriginalTree,
        CompilationUnitSyntax syntacticallyRewritten)
    {
        ArgumentNullException.ThrowIfNull(
            modelForOriginalTree);

        ArgumentNullException.ThrowIfNull(
            syntacticallyRewritten);

        // Fast path: only a switch statement can have produced a section-protected
        // local; with no switch the re-pass is a guaranteed no-op, so skip it and its
        // costly SemanticModel rebind entirely.
        if (!HasSwitchStatement(
            syntacticallyRewritten))
        {
            return syntacticallyRewritten;
        }

        var semanticModel
            = Rebind(
                syntacticallyRewritten,
                modelForOriginalTree);

        return (CompilationUnitSyntax)new VarVsExplicitRewriter(
            semanticModel)
            .Visit(
                syntacticallyRewritten)!;
    }

    private static bool HasSwitchStatement(
        CompilationUnitSyntax compilationUnit)
        => compilationUnit
            .DescendantNodes()
            .OfType<SwitchStatementSyntax>()
            .Any();
}
