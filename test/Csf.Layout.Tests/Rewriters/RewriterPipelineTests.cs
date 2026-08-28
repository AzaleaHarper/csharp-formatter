using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class RewriterPipelineTests
{
    [Fact]
    public void Default_Pipeline_Includes_Both_Rewriters()
    {
        var rewriterPipeline
            = RewriterPipeline
                .For(
                    fileScopedNamespacesAllowed: true);

        Assert
            .Contains(
                rewriterPipeline.Rewriters,
                rewriter => rewriter is ExplicitAccessRewriter);

        Assert
            .Contains(
                rewriterPipeline.Rewriters,
                rewriter => rewriter is ModifierOrderRewriter);
    }

    [Fact]
    public void Run_Places_Local_Functions_In_An_Unbraced_Switch_Case_Idempotently()
    {
        // A local function in a brace-less switch case. CaseBodyBraceRewriter
        // adds the braces; LocalFunctionPlacementRewriter then places the
        // function before its first use (`var b = Helper();`). If placement
        // runs before the braces exist it can't see the case body as a block,
        // so the move only lands on the SECOND pass — formatting is then not
        // idempotent. The two passes below must produce identical text.
        var source
            = $"class C {{ void M(int x) {{ switch (x) {{ case 1: int Helper() => 42; var a = 1; var b = Helper(); break; }} }} }}";

        var firstPass
            = RewriterPipeline
                .Default
                .Run(
                    (CompilationUnitSyntax)CSharpSyntaxTree
                        .ParseText(
                            source)
                        .GetRoot());

        var secondPass
            = RewriterPipeline
                .Default
                .Run(
                    firstPass);

        Assert
            .Equal(
                firstPass.ToFullString(),
                secondPass.ToFullString());
    }

    [Fact]
    public void Run_With_Default_Pipeline_Splits_Attributes()
    {
        var compilationUnitSyntax
            = (CompilationUnitSyntax)CSharpSyntaxTree
                .ParseText(
                    "[A, B] class C { }")
                .GetRoot();

        var result
            = RewriterPipeline
                .Default
                .Run(
                    compilationUnitSyntax);

        var classDeclarationSyntax
            = (ClassDeclarationSyntax)result
                .Members[0];

        Assert
            .Equal(
                2,
                classDeclarationSyntax
                    .AttributeLists
                    .Count);
    }

    [Fact]
    public void Run_With_No_Rewriters_Is_Identity()
    {
        var compilationUnitSyntax
            = (CompilationUnitSyntax)CSharpSyntaxTree
                .ParseText(
                    "class C { }")
                .GetRoot();

        RewriterPipeline rewriterPipeline
            = new(
                Array.Empty<CSharpSyntaxRewriter>());

        var result
            = rewriterPipeline
                .Run(
                    compilationUnitSyntax);

        Assert
            .Equal(
                compilationUnitSyntax.ToFullString(),
                result.ToFullString());
    }

    [Fact]
    public void Skips_ExplicitAccessRewriter_When_Disabled_By_Rule_Id()
    {
        HashSet<string> disabledRuleIds
            = new(
                StringComparer.Ordinal)
            {
                "explicit_access"
            };

        var rewriterPipeline
            = RewriterPipeline
                .For(
                    disabledRuleIds: disabledRuleIds,
                    fileScopedNamespacesAllowed: true);

        Assert
            .DoesNotContain(
                rewriterPipeline.Rewriters,
                rewriter => rewriter is ExplicitAccessRewriter);

        Assert
            .Contains(
                rewriterPipeline.Rewriters,
                rewriter => rewriter is ModifierOrderRewriter);
    }

    [Fact]
    public void Skips_ModifierOrderRewriter_When_Disabled_By_Rule_Id()
    {
        HashSet<string> disabledRuleIds
            = new(
                StringComparer.Ordinal)
            {
                "modifier_order"
            };

        var rewriterPipeline
            = RewriterPipeline
                .For(
                    disabledRuleIds: disabledRuleIds,
                    fileScopedNamespacesAllowed: true);

        Assert
            .DoesNotContain(
                rewriterPipeline.Rewriters,
                rewriter => rewriter is ModifierOrderRewriter);

        Assert
            .Contains(
                rewriterPipeline.Rewriters,
                rewriter => rewriter is ExplicitAccessRewriter);
    }
}
