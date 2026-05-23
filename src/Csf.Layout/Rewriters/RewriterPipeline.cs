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
    /// (the file's project is C# 10+).
    /// </summary>
    public static RewriterPipeline For(
        bool fileScopedNamespacesAllowed)
        => fileScopedNamespacesAllowed
            ? Default
            : WithoutFileScopedNamespaces;

    private static RewriterPipeline Build(
        bool fileScopedNamespacesAllowed)
        => new(
            fileScopedNamespacesAllowed
                ? [
                    new AttributeListSplitterRewriter(),
                    new SplitVariableDeclarationRewriter(),
                    new RegionStripRewriter(),
                    new NamespaceUsingsPreserveRewriter(),
                    new FileScopedNamespaceRewriter(),
                    new ExplicitAccessRewriter(),
                    new ModifierOrderRewriter(),
                    new AlphabetizeUsingsRewriter(),
                    new AlphabetizeCallSiteRewriter(),
                    new AlphabetizeSwitchCasesRewriter(),
                    new MemberReorderRewriter(),
                    new BareEmbeddedStatementBraceRewriter(),
                    new CaseBodyBraceRewriter(),
                    new LocalFunctionPlacementRewriter(),
                    new CanonicalTodoRewriter(),
                    new EmptyObjectInitializerRewriter(),
                    new TrailingCommaRewriter(),
                ]
                : [
                    new AttributeListSplitterRewriter(),
                    new SplitVariableDeclarationRewriter(),
                    new RegionStripRewriter(),
                    new NamespaceUsingsPreserveRewriter(),
                    new ExplicitAccessRewriter(),
                    new ModifierOrderRewriter(),
                    new AlphabetizeUsingsRewriter(),
                    new AlphabetizeCallSiteRewriter(),
                    new AlphabetizeSwitchCasesRewriter(),
                    new MemberReorderRewriter(),
                    new BareEmbeddedStatementBraceRewriter(),
                    new CaseBodyBraceRewriter(),
                    new LocalFunctionPlacementRewriter(),
                    new CanonicalTodoRewriter(),
                    new EmptyObjectInitializerRewriter(),
                    new TrailingCommaRewriter(),
                ]);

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
                        syntaxNode)!;
        }

        return (CompilationUnitSyntax)syntaxNode;
    }
}
