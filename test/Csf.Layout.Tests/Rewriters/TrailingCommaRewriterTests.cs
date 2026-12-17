using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class TrailingCommaRewriterTests
{
    [Fact]
    public void Adds_Comma_To_A_One_Member_Enum()
    {
        // EnumVisitor writes a comma after every member, the last included, so a
        // one-member enum needs the token as much as a longer one: without it the
        // output had one more token than the tree and the file was refused.
        const string input
            = "enum E { A }";

        var output
            = Rewrite(
                input);

        Assert.Equal(
            "enum E { A, }",
            output);
    }

    [Fact]
    public void Adds_Comma_To_Enum_Members()
    {
        const string input
            = "enum E { A, B, C }";

        var output
            = Rewrite(
                input);

        Assert.Contains(
            "C,",
            output);
    }

    [Fact]
    public void Adds_Comma_To_Multi_Element_Object_Initializer()
    {
        const string input
            = """class C { void F() { var o = new O { A = 1, B = 2 }; } }""";

        var output
            = Rewrite(
                input);

        Assert.Contains(
            "B = 2,",
            output);
    }

    [Fact]
    public void Adds_Comma_To_Switch_Expression_Arms()
    {
        const string input
            = """
            class C
            {
                int F(int x) => x switch { 1 => 10, 2 => 20, _ => 0 };
            }
            """;

        var output
            = Rewrite(
                input);

        Assert.Contains(
            "_ => 0,",
            output);
    }

    [Fact]
    public void Does_Not_Touch_Argument_Or_Parameter_Lists()
    {
        const string input
            = """class C { void F(int a, int b) { G(1, 2); } void G(int a, int b) { } }""";

        var output
            = Rewrite(
                input);

        Assert.DoesNotContain(
            "int b,)",
            output);

        Assert.DoesNotContain(
            "2,)",
            output);
    }

    [Fact]
    public void Adds_Comma_To_A_Single_Element_Initializer()
    {
        const string input
            = "class C { void F() { var o = new O { A = 1 }; } }";

        var output
            = Rewrite(
                input);

        Assert.Contains(
            "A = 1, }",
            output);
    }

    [Theory]
    [InlineData(
        "int[] x = [1, 2];",
        "[1, 2,]")]
    [InlineData(
        "int[] x = [1];",
        "[1,]")]
    [InlineData(
        "int[] x = [..a, ..b];",
        "[..a, ..b,]")]
    [InlineData(
        "bool b = x is [1, ..];",
        "[1, ..,]")]
    [InlineData(
        "bool b = x is { A: 1, B: 2 };",
        "{ A: 1, B: 2, }")]
    [InlineData(
        "bool b = x is C { A: 1 };",
        "C { A: 1, }")]
    public void Adds_Comma_To_Collection_Expressions_And_Patterns(
        string statement,
        string expected)
    {
        var output
            = Rewrite(
                $"class C {{ void F() {{ {statement} }} }}");

        Assert.Contains(
            expected,
            output);
    }

    [Theory]
    [InlineData(
        "int[] x = [];")]
    [InlineData(
        "bool b = x is [];")]
    [InlineData(
        "bool b = x is { };")]
    public void Leaves_An_Empty_List_Alone(
        string statement)
    {
        var output
            = Rewrite(
                $"class C {{ void F() {{ {statement} }} }}");

        Assert.DoesNotContain(
            ",",
            output);
    }

    private static string Rewrite(
        string source)
    {
        var syntaxNode
            = CSharpSyntaxTree.ParseText(
                source)
                .GetRoot();

        return new TrailingCommaRewriter()
            .Visit(
                syntaxNode)
            .ToFullString();
    }
}
