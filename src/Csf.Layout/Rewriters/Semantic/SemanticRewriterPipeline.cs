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
    /// Factories rather than constructed rewriters: each rewriter is built fresh per
    /// pass against the re-bound model, so its symbol queries always hit the tree it
    /// is currently visiting. The factory order is the pass order.
    /// </summary>
    private readonly IReadOnlyList<Func<SemanticModel, CSharpSyntaxRewriter>> _rewriterFactories;

    private readonly SemanticModel _initialModel;

    public SemanticRewriterPipeline(
        SemanticModel initialModel,
        IReadOnlyList<Func<SemanticModel, CSharpSyntaxRewriter>> rewriterFactories)
    {
        ArgumentNullException.ThrowIfNull(initialModel);
        ArgumentNullException.ThrowIfNull(rewriterFactories);
        _initialModel = initialModel;
        _rewriterFactories = rewriterFactories;
    }

    /// <summary>
    /// Builds the default ordered set of semantic rewriters for the given model.
    /// Plan 4 Tasks 13–22 each append one rewriter factory.
    /// </summary>
    public static SemanticRewriterPipeline Build(SemanticModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return new SemanticRewriterPipeline(
            model,
            [
                semanticModel => new ConcatToInterpolationRewriter(semanticModel),
                semanticModel => new InvertIfRewriter(semanticModel),
                semanticModel => new LinqQueryToMethodRewriter(semanticModel),
                _ => new LongStringToRawRewriter(),
                semanticModel => new NullCheckToPatternRewriter(semanticModel),
                semanticModel => new StripRedundantParensRewriter(semanticModel),
                semanticModel => new SwitchToExpressionRewriter(semanticModel),
                semanticModel => new ThisQualifierStripRewriter(semanticModel),
                semanticModel => new VarVsExplicitRewriter(semanticModel),
            ]);
    }

    public CompilationUnitSyntax Run(CompilationUnitSyntax compilationUnit)
    {
        SyntaxNode current = compilationUnit;
        SemanticModel model = _initialModel;

        foreach (Func<SemanticModel, CSharpSyntaxRewriter> rewriterFactory in _rewriterFactories)
        {
            model = Rebind(model, current);
            current = rewriterFactory(model).Visit(current)!;
        }

        return (CompilationUnitSyntax)current;
    }

    /// <summary>
    /// Returns a <see cref="SemanticModel"/> bound to <paramref name="currentRoot"/>.
    /// When the previous pass rewrote the tree, the model is rebuilt by swapping the
    /// stale tree for the rewritten one inside the same <see cref="Compilation"/>; an
    /// unchanged tree reuses the existing model untouched.
    /// </summary>
    private static SemanticModel Rebind(SemanticModel model, SyntaxNode currentRoot)
    {
        SyntaxTree previousTree = model.SyntaxTree;
        if (currentRoot.SyntaxTree == previousTree)
        {
            return model;
        }

        SyntaxTree rewrittenTree = currentRoot.SyntaxTree;
        Compilation rebuiltCompilation = model.Compilation.ReplaceSyntaxTree(previousTree, rewrittenTree);
        return rebuiltCompilation.GetSemanticModel(rewrittenTree);
    }
}
