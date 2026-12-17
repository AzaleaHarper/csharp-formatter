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
        // Unsorted usings: the syntactic pipeline reorders them, producing a new tree.
        const string source
            = "using System.Linq;\nusing System;\nclass C {}\n";

        var (
            rewrittenRoot,
            finalModel)
            = RewriteWithModel(
                source);

        // The usings reorder mutated the tree, so the last semantic model is stale relative to
        // rewrittenRoot.
        Assert.NotNull(
            finalModel);

        Assert.False(
            ReferenceEquals(
                rewrittenRoot.SyntaxTree,
                finalModel.SyntaxTree),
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
        // Already formatted, so every rewrite step is a no-op (the settle pass has no switch, the
        // newspaper pass only one method) and the final model stays bound to the rewritten tree.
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

        Assert.NotNull(
            finalModel);

        Assert.True(
            ReferenceEquals(
                rewrittenRoot.SyntaxTree,
                finalModel.SyntaxTree),
            "Fast-path reuse requires finalModel.SyntaxTree to "
                + "reference-equal rewrittenRoot.SyntaxTree "
                + "when the syntactic pipeline was a no-op.");
    }

    private static (CompilationUnitSyntax Root, SemanticModel? FinalModel) RewriteWithModel(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source);

        var compilationUnit
            = (CompilationUnitSyntax)syntaxTree.GetRoot();

        var semanticModel
            = SemanticModelProvider.ForSingleTree(
                syntaxTree);

        var rewrittenRoot
            = CSharpDocBuilder.Rewrite(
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
