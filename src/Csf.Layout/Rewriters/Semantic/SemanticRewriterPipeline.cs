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
/// The pipeline is empty until Plan 4 Tasks 13–22, each of which appends one semantic
/// rewriter to <see cref="Build"/>.
/// </para>
/// </remarks>
public sealed class SemanticRewriterPipeline
{
    private readonly IReadOnlyList<CSharpSyntaxRewriter> _rewriters;

    public SemanticRewriterPipeline(IReadOnlyList<CSharpSyntaxRewriter> rewriters)
    {
        _rewriters = rewriters;
    }

    /// <summary>
    /// Builds the default ordered set of semantic rewriters for the given model.
    /// Plan 4 Tasks 13–22 each append one rewriter.
    /// </summary>
    public static SemanticRewriterPipeline Build(SemanticModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return new SemanticRewriterPipeline(
        [
            new NullCheckToPatternRewriter(model),
            new StripRedundantParensRewriter(model),
        ]);
    }

    public CompilationUnitSyntax Run(CompilationUnitSyntax compilationUnit)
    {
        SyntaxNode current = compilationUnit;
        foreach (CSharpSyntaxRewriter rewriter in _rewriters)
        {
            current = rewriter.Visit(current)!;
        }
        return (CompilationUnitSyntax)current;
    }
}
