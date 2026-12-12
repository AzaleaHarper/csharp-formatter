using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class RedundantEmptyStatementRewriterTests
{
    [Fact]
    public void Keeps_A_Commented_Empty_Statement()
    {
        // A comment riding on the stray `;` (here its leading trivia) would be lost if the
        // statement were dropped; the guard keeps the `;` so no trivia disappears.
        const string input
            = "class C { void M() {\n DoThing();\n /* keep me */ ;\n MoreThing();\n } }";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "/* keep me */ ;",
                output);
    }

    private static string Rewrite(
        string source)
    {
        var syntaxNode
            = CSharpSyntaxTree
                .ParseText(
                    source)
                .GetRoot();

        return new RedundantEmptyStatementRewriter()
            .Visit(
                syntaxNode)
            .ToFullString();
    }

    [Fact]
    public void Keeps_A_Commented_Semicolon_After_A_Body()
        => Assert
            .Contains(
                "}; // end of K",
                Rewrite(
                    "class K { }; // end of K"));

    [Fact]
    public void Keeps_A_For_Loop_Empty_Body()
    {
        // The `;` after `for (;;)` IS the loop body (its parent is the for statement, not a
        // block); removing it would strand the loop with no body.
        const string input
            = """class C { void M() { for (;;) ; } }""";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "for (;;) ;",
                output);
    }

    [Fact]
    public void Keeps_A_Labeled_Empty_Statement()
    {
        // `end: ;` — the empty statement's parent is the labeled statement; a label needs a
        // following statement, so the `;` must stay.
        const string input
            = """class C { void M() { goto end; end: ; } }""";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "end: ;",
                output);
    }

    [Fact]
    public void Keeps_A_While_Loop_Empty_Body()
    {
        // The `;` after `while (F())` IS the loop body (its parent is the while statement,
        // not a block); removing it is a syntax error.
        const string input
            = """class C { void M() { while (F()) ; } }""";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "while (F()) ;",
                output);
    }

    [Theory]
    [InlineData("record R(int X);")]
    [InlineData("class C;")]
    public void Keeps_The_Semicolon_Of_A_Bodyless_Declaration(
        string declaration)
        => Assert
            .Equal(
                declaration,
                Rewrite(
                    declaration));

    [Fact]
    public void Removes_A_Free_Standing_Empty_Statement_In_A_Block()
    {
        // A lone `;` between two statements in a block is a no-op → drop it.
        const string input
            = """class C { void M() { DoThing(); ; MoreThing(); } }""";

        var output
            = Rewrite(
                input);

        Assert
            .Equal(
                """class C { void M() { DoThing(); MoreThing(); } }""",
                output);
    }

    [Theory]
    [InlineData("class K { int a; };")]
    [InlineData("struct S { };")]
    [InlineData("interface I { };")]
    [InlineData("record R { };")]
    [InlineData("enum E { A };")]
    [InlineData("namespace N { class K { } };")]
    public void Removes_The_Semicolon_After_A_Body(
        string declaration)
        => Assert
            .DoesNotContain(
                "};",
                Rewrite(
                    declaration));
}
