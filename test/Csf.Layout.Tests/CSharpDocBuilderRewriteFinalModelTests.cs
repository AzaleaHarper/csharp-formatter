using System.Collections.Frozen;
using Csf.Workspace;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

public sealed class CSharpDocBuilderRewriteFinalModelTests
{
    /// <summary>
    /// When the syntactic pipeline DOES mutate the tree (e.g. usings are unsorted
    /// and get alphabetized), <c>finalModel</c> is null or its tree does NOT
    /// reference-equal <c>rewrittenRoot.SyntaxTree</c>, so the caller must fall
    /// back to <c>ForSingleTree</c>.
    /// </summary>
    [Fact]
    public void Rewrite_FinalModel_Tree_Differs_When_Syntactic_Pipeline_Mutates()
    {
        // Usings are in wrong order — AlphabetizeUsingsRewriter (syntactic pipeline)
        // will reorder them, producing a new tree.
        const string source
            = "using System.Linq;\nusing System;\nclass C {}\n";

        var (
            rewrittenRoot,
            finalModel)
            = RewriteWithModel(
                source);

        // Postcondition: the syntactic pipeline must have returned a finalModel
        // (the rewrite produced some output), and its tree must NOT equal the
        // rewritten root — the usings reorder mutated the tree, so the last
        // semantic model is stale relative to rewrittenRoot.
        Assert
            .NotNull(
                finalModel);

        Assert
            .False(
                ReferenceEquals(
                    rewrittenRoot
                        .SyntaxTree,
                    finalModel
                        .SyntaxTree),
                "When the syntactic pipeline mutated the tree, "
                    + "finalModel.SyntaxTree must NOT "
                    + "reference-equal rewrittenRoot.SyntaxTree.");
    }

    /// <summary>
    /// When the syntactic pipeline (the last step of Rewrite) does not mutate the
    /// tree, <c>finalModel.SyntaxTree</c> must reference-equal
    /// <c>rewrittenRoot.SyntaxTree</c> — the caller can reuse the model for the
    /// render phase without a second <c>ForSingleTree</c> bind.
    /// </summary>
    [Fact]
    public void Rewrite_FinalModel_Tree_ReferenceEquals_RewrittenRoot_When_Syntactic_Pipeline_Is_NoOp()
    {
        // A file that is already fully csf-formatted so every rewrite pipeline
        // step is a no-op: the syntactic pipeline leaves the tree untouched, the
        // settle pass fast-paths (no switch), and the newspaper pass fast-paths
        // (only one method). The final semantic model must therefore still be
        // bound to the same tree as the rewritten root.
        const string source
            = "internal class C\n"
                + "{\n"
                + "    private void M() { }\n"
                + "}\n";

        var (
            rewrittenRoot,
            finalModel)
            = RewriteWithModel(
                source);

        Assert
            .NotNull(
                finalModel);

        Assert
            .True(
                ReferenceEquals(
                    rewrittenRoot
                        .SyntaxTree,
                    finalModel
                        .SyntaxTree),
                "Fast-path reuse requires finalModel.SyntaxTree to "
                    + "reference-equal rewrittenRoot.SyntaxTree "
                    + "when the syntactic pipeline was a no-op.");
    }

    // ---------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------
    private static (CompilationUnitSyntax Root, SemanticModel? FinalModel) RewriteWithModel(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var compilationUnit
            = (CompilationUnitSyntax)syntaxTree
                .GetRoot();

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        var rewrittenRoot
            = CSharpDocBuilder
                .Rewrite(
                    compilationUnit,
                    FrozenSet<string>.Empty,
                    out var finalModel,
                    semanticModel,
                    out _);

        return (
            rewrittenRoot,
            finalModel);
    }
}
