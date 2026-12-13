using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

/// <summary>
/// Pins the contract for <see cref="RuleFactory.PrefilterKind"/>: when the syntax
/// tree contains no node of the configured kind, the rule's <see cref="RuleFactory.Create"/>
/// is NOT invoked (no rewriter constructed, no Visit, no Rebind cost). When the kind
/// IS present, the rule runs normally. A rule with a null PrefilterKind always runs
/// — preserves backwards compat for the rules that haven't opted in.
///
/// Byte-identical correctness across the actual production rules with their declared
/// PrefilterKinds is locked separately by <c>Csf.GoldenTests</c>; the Golden suite
/// already exercises switch statements, LINQ queries, null-forgiving operators and
/// string concatenations.
/// </summary>
public sealed class RuleFactoryPrefilterTests
{
    [Fact]
    public void Rule_Runs_When_PrefilterKind_Present_In_Tree()
    {
        // Soundness: when the kind IS there, the rule must still run. Otherwise we'd
        // silently skip legitimate transforms.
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

        Assert
            .Equal(
                1,
                createCount);
    }

    [Fact]
    public void Rule_Skipped_When_PrefilterKind_Absent_From_Tree()
    {
        // The whole point: a switch-only rule on a tree without any SwitchStatement
        // must skip — Create is never called.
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

        Assert
            .Equal(
                0,
                createCount);
    }

    [Fact]
    public void Rule_With_Null_PrefilterKind_Always_Runs()
    {
        // Backwards compat: a rule that does not opt into prefiltering must run on
        // every file the pipeline sees, exactly as before this feature shipped.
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

        Assert
            .Equal(
                1,
                createCount);
    }

    private static void RunPipelineOver(
        RuleFactory ruleFactory,
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var cSharpCompilation
            = CSharpCompilation
                .Create(
                    assemblyName: "RuleFactoryPrefilterTests",
                    syntaxTrees: [
                        syntaxTree
                    ]);

        var semanticModel
            = cSharpCompilation
                .GetSemanticModel(
                    syntaxTree);

        SemanticRewriterPipeline semanticRewriterPipeline
            = new(
                semanticModel,
                [
                    ruleFactory
                ]);

        semanticRewriterPipeline
            .Run(
                (CompilationUnitSyntax)syntaxTree
                    .GetRoot(),
                out _);
    }

    private sealed class NoopRewriter
        : CSharpSyntaxRewriter { }
}
