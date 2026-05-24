using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class RedundantCastRewriterTests
{
    [Fact]
    public void Keeps_A_Boxing_Cast()
    {
        // int → object boxes; removing it would change the expression's type.
        Assert.Contains(
            "(object)x",
            Rewrite(
                "class C { object M(int x) { return (object)x; } }"));
    }

    // NOTE: the nullable-suppression case — (string)s where s is string?, which the
    // rewriter KEEPS via SymbolEqualityComparer.IncludeNullability — is not unit-tested
    // here. SemanticModelProvider.ForSingleTree binds against a nullable-DISABLED
    // compilation, so string? and string compare equal and the cast would (correctly,
    // for a nullable-disabled context) be removed. The IncludeNullability guard is
    // effective in real nullable-enabled projects and is covered by the corpus build
    // gate before this rule is wired into the pipeline.
    private static string Rewrite(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source);

        var semanticModel
            = SemanticModelProvider.ForSingleTree(
                syntaxTree);

        return new RedundantCastRewriter(
            semanticModel)
            .Visit(
                syntaxTree
                    .GetRoot())!
            .ToFullString();
    }

    [Fact]
    public void Keeps_A_Cast_On_A_Default_Literal()
    {
        // (string)default — the cast is the ONLY thing giving the `default` literal a
        // target type; removing it strands the literal with no type (CS8716). The cast
        // is load-bearing, not redundant, even though the operand's reported type is string.
        Assert.Contains(
            "(string)default",
            Rewrite(
                "class C { string M() { return (string)default; } }"));
    }

    [Fact]
    public void Keeps_A_Widening_Cast()
    {
        // int → long is a real numeric conversion, not identity.
        Assert.Contains(
            "(long)x",
            Rewrite(
                "class C { long M(int x) { return (long)x; } }"));
    }

    [Fact]
    public void Removes_An_Identity_Cast()
    {
        // (int)x where x is already int performs no conversion → drop it.
        var output
            = Rewrite(
                "class C { int M(int x) { return (int)x; } }");

        Assert.Contains(
            "return x;",
            output);

        Assert.DoesNotContain(
            "(int)x",
            output);
    }
}
