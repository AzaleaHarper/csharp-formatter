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

    public RewriterPipeline(IReadOnlyList<CSharpSyntaxRewriter> rewriters)
    {
        _rewriters = rewriters;
    }

    public static RewriterPipeline Default { get; } = new(
    [
        new AttributeListSplitterRewriter(),
        new SplitVariableDeclarationRewriter(),
        new RegionStripRewriter(),
        new NamespaceUsingsPreserveRewriter(),
        new FileScopedNamespaceRewriter(),
        new ExplicitAccessRewriter(),
        new ModifierOrderRewriter(),
        new AlphabetizeUsingsRewriter(),
        new AlphabetizeCallSiteRewriter(),
        new AlphabetizeNonPublicParamsRewriter(),
        new AlphabetizeSwitchCasesRewriter(),
        new MemberReorderRewriter(),
        new LocalFunctionPlacementRewriter(),
        new BareEmbeddedStatementBraceRewriter(),
        new CaseBodyBraceRewriter(),
        new CanonicalTodoRewriter(),
        new EmptyObjectInitializerRewriter(),
        new TrailingCommaRewriter(),
    ]);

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
