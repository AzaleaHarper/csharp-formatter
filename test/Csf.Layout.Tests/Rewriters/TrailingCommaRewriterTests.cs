using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class TrailingCommaRewriterTests
{
    [Fact]
    public void Adds_Comma_To_Multi_Element_Object_Initializer()
    {
        const string input = "class C { void F() { var o = new O { A = 1, B = 2 }; } }";
        string output = Rewrite(input);
        Assert.Contains("B = 2,", output);
    }

    [Fact]
    public void Adds_Comma_To_Enum_Members()
    {
        const string input = "enum E { A, B, C }";
        string output = Rewrite(input);
        Assert.Contains("C,", output);
    }

    [Fact]
    public void Adds_Comma_To_Switch_Expression_Arms()
    {
        const string input = """
            class C
            {
                int F(int x) => x switch { 1 => 10, 2 => 20, _ => 0 };
            }
            """;
        string output = Rewrite(input);
        Assert.Contains("_ => 0,", output);
    }

    [Fact]
    public void Skips_Single_Element_Initializer()
    {
        const string input = "class C { void F() { var o = new O { A = 1 }; } }";
        string output = Rewrite(input);
        Assert.DoesNotContain("A = 1,", output);
    }

    [Fact]
    public void Does_Not_Touch_Argument_Or_Parameter_Lists()
    {
        const string input = "class C { void F(int a, int b) { G(1, 2); } void G(int a, int b) { } }";
        string output = Rewrite(input);
        Assert.DoesNotContain("int b,)", output);
        Assert.DoesNotContain("2,)", output);
    }

    private static string Rewrite(string source)
    {
        var node = CSharpSyntaxTree.ParseText(source).GetRoot();
        return new TrailingCommaRewriter().Visit(node)!.ToFullString();
    }
}
