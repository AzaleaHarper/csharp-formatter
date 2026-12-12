using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class StripRedundantParensRewriterTests
{
    [Theory]
    [InlineData("return (Name(a) // note\n);")]
    [InlineData("return (\n// note\nName(a));")]
    [InlineData("return (Name(a) /* note */);")]
    [InlineData("return (/* note */ Name(a));")]
    public void Keeps_Parens_Around_A_Comment_Just_Inside_Them(
        string statement)
    {
        // Unwrap gives the inner expression the parens' own leading and trailing trivia,
        // so stripping these parens would drop the comment on its first or last token.
        var rewritten
            = Rewrite(
                $"class C {{ string Name(int a) => \"\"; string F(int a) {{ {statement} }} }}");

        Assert
            .Contains(
                "note",
                rewritten);

        Assert
            .Contains(
                "return (",
                rewritten);
    }

    private static string Rewrite(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        return new StripRedundantParensRewriter(
            semanticModel)
            .Visit(
                syntaxTree.GetRoot())
            .ToFullString();
    }

    [Fact]
    public void Keeps_Parens_Around_An_Assignment_Used_As_A_Value()
    {
        // `x + (y = 1)` — the assignment must stay parenthesised.
        Assert
            .Contains(
                "(y = 1)",
                Rewrite(
                    "class C { int F(int x, int y) { return x + (y = 1); } }"));
    }

    [Fact]
    public void Keeps_Parens_That_Change_Precedence()
    {
        Assert
            .Contains(
                "(a + b) * c",
                Rewrite(
                    "class C { int F(int a, int b, int c) { return (a + b) * c; } }"));
    }

    [Fact]
    public void Keeps_Parens_When_Inner_Precedence_Is_Lower_Than_Parent()
    {
        // The conditional binds looser than `+`; the parens are load-bearing.
        Assert
            .Contains(
                "(b ? 1 : 2)",
                Rewrite(
                    "class C { int F(bool b, int a) { return a + (b ? 1 : 2); } }"));
    }

    [Fact]
    public void Strips_Double_Parens()
    {
        Assert
            .Contains(
                "return a + b;",
                Rewrite(
                    "class C { int F(int a, int b) { return ((a + b)); } }"));
    }

    [Fact]
    public void Strips_Parens_And_Keeps_A_Comment_After_Them()
    {
        Assert
            .Contains(
                "G(a + b /* note */, a)",
                Rewrite(
                    """class C { void G(int v, int w) {} void F(int a, int b) { G((a + b) /* note */, a); } }"""));
    }

    [Fact]
    public void Strips_Parens_Around_A_Single_Identifier()
    {
        Assert
            .Contains(
                "return x;",
                Rewrite(
                    "class C { int F(int x) { return (x); } }"));
    }

    [Fact]
    public void Strips_Parens_Around_A_Single_Identifier_In_Expression_Statement()
    {
        Assert
            .Contains(
                "M();",
                Rewrite(
                    "class C { void M() { (M()); } }"));
    }

    [Fact]
    public void Strips_Parens_Around_Higher_Precedence_Inner_Operand()
    {
        // `*` binds tighter than `+`; the parens add nothing.
        Assert
            .Contains(
                "a + b * c",
                Rewrite(
                    "class C { int F(int a, int b, int c) { return a + (b * c); } }"));
    }

    [Fact]
    public void Strips_Redundant_Parens_Around_Argument()
    {
        Assert
            .Contains(
                "G(a + b)",
                Rewrite(
                    """class C { void G(int v) {} void F(int a, int b) { G((a + b)); } }"""));
    }

    [Fact]
    public void Strips_Redundant_Parens_Around_Whole_Return_Value()
    {
        Assert
            .Contains(
                "return a + b;",
                Rewrite(
                    "class C { int F(int a, int b) { return (a + b); } }"));
    }
}
