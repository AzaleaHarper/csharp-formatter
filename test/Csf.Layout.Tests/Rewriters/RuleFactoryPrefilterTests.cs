using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

/// <summary>
/// <see cref="RuleFactory.PrefilterKind"/>: when the tree holds no node of the kind, the
/// rule's <see cref="RuleFactory.Create"/> is never invoked (no rewriter, no Visit, no Rebind
/// cost); when it does, the rule runs. A rule with a null PrefilterKind always runs. The
/// production rules' declared kinds are covered by <c>Csf.GoldenTests</c>.
/// </summary>
public sealed class RuleFactoryPrefilterTests
{
    [Fact]
    public void Rule_Runs_When_PrefilterKind_Present_In_Tree()
    {
        // Soundness: skipping here would silently lose legitimate transforms.
        var createCount
            = 0;

        RuleFactory ruleFactory
            = new(
                Create: _ =>
                {
                    createCount++;

                    return new NoopRewriter();
                },
                Id: "switch_only",
                PrefilterKind: SyntaxKind.SwitchStatement);

        RunPipelineOver(
            ruleFactory,
            "class C { int M(int x) { switch (x) { default: return 0; } } }");

        Assert.Equal(
            1,
            createCount);
    }

    [Fact]
    public void Rule_Skipped_When_PrefilterKind_Absent_From_Tree()
    {
        var createCount
            = 0;

        RuleFactory ruleFactory
            = new(
                Create: _ =>
                {
                    createCount++;

                    return new NoopRewriter();
                },
                Id: "switch_only",
                PrefilterKind: SyntaxKind.SwitchStatement);

        RunPipelineOver(
            ruleFactory,
            "class C { void M() { } }");

        Assert.Equal(
            0,
            createCount);
    }

    [Fact]
    public void Rule_With_Null_PrefilterKind_Always_Runs()
    {
        // A rule that does not opt into prefiltering runs on every file the pipeline sees.
        var createCount
            = 0;

        RuleFactory ruleFactory
            = new(
                Create: _ =>
                {
                    createCount++;

                    return new NoopRewriter();
                },
                Id: "always_runs");

        RunPipelineOver(
            ruleFactory,
            "class C { }");

        Assert.Equal(
            1,
            createCount);
    }

    private static void RunPipelineOver(
        RuleFactory ruleFactory,
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source);

        var cSharpCompilation
            = CSharpCompilation.Create(
                assemblyName: "RuleFactoryPrefilterTests",
                syntaxTrees: [
                    syntaxTree,
                ]);

        var semanticModel
            = cSharpCompilation
                .GetSemanticModel(
                    syntaxTree);

        SemanticRewriterPipeline semanticRewriterPipeline
            = new(
                semanticModel,
                [
                    ruleFactory,
                ]);

        semanticRewriterPipeline
            .Run(
                (CompilationUnitSyntax)syntaxTree.GetRoot(),
                out _);
    }

    private sealed class NoopRewriter
        : CSharpSyntaxRewriter { }
}
