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
    /// (the file's project is C# 10+), and including the syntactic member reorder
    /// only when <paramref name="memberReorderAllowed"/> is true (the file's
    /// <c>.editorconfig</c> did not set <c>csf_reorder_members = false</c>). The
    /// member-reorder-enabled case (the norm) returns a cached singleton, so it is
    /// byte-identical to csf's unconfigured behavior with no extra allocation; the
    /// rare disabled case builds a fresh pipeline that omits the reorder.
    /// </summary>
    public static RewriterPipeline For(
        bool fileScopedNamespacesAllowed,
        bool memberReorderAllowed = true)
    {
        if (!memberReorderAllowed)
        {
            return Build(
                fileScopedNamespacesAllowed,
                memberReorderAllowed: false);
        }

        return fileScopedNamespacesAllowed
            ? Default
            : WithoutFileScopedNamespaces;
    }

    // The pipeline is a single ordered list. `FileScopedNamespaceRewriter` (file-scoped
    // namespaces need C# 10) and `MemberReorderRewriter` (gated off by
    // `csf_reorder_members = false`) are the only conditional stages, each inserted at
    // its fixed slot — after region stripping for the namespace upgrade, and after the
    // alphabetize passes for the member reorder — when allowed.
    private static RewriterPipeline Build(
        bool fileScopedNamespacesAllowed,
        bool memberReorderAllowed = true)
    {
        List<CSharpSyntaxRewriter> rewriters
            = new()
            {
                new AttributeListSplitterRewriter(),
                new SplitVariableDeclarationRewriter(),
                new RegionStripRewriter(),
            };

        if (fileScopedNamespacesAllowed)
        {
            rewriters
                .Add(
                    new FileScopedNamespaceRewriter());
        }

        rewriters
            .AddRange(
                [
                    new ExplicitAccessRewriter(),
                    new ModifierOrderRewriter(),
                    new AlphabetizeUsingsRewriter(),
                    new AlphabetizeCallSiteRewriter(),
                    new AlphabetizeSwitchCasesRewriter(),
                ]);

        if (memberReorderAllowed)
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
                    new LocalFunctionPlacementRewriter(),
                    new CanonicalTodoRewriter(),
                    new EmptyObjectInitializerRewriter(),
                    new RedundantEmptyStatementRewriter(),
                    new TrailingCommaRewriter(),
                ]);

        return new RewriterPipeline(
            rewriters);
    }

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
