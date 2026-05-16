using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class ConcatToInterpolationRewriterTests
{
    [Fact]
    public void Rewrites_String_Plus_Variable_To_Interpolation()
    {
        string output = Rewrite(
            "class C { string F(string name) { return \"hi \" + name; } }");
        Assert.Contains("$\"hi {name}\"", output);
    }

    [Fact]
    public void Rewrites_Three_Operand_Chain()
    {
        string output = Rewrite(
            "class C { string F(string x) { return \"a\" + x + \"b\"; } }");
        Assert.Contains("$\"a{x}b\"", output);
    }

    [Fact]
    public void Rewrites_Member_Access_Operand()
    {
        string output = Rewrite(
            "class C { string Name; string F() { return \"hi \" + this.Name; } }");
        Assert.Contains("$\"hi {this.Name}\"", output);
    }

    [Fact]
    public void Leaves_Integer_Addition_Alone()
    {
        Assert.Contains("a + b", Rewrite(
            "class C { int F(int a, int b) { return a + b; } }"));
    }

    [Fact]
    public void Leaves_Char_Plus_Char_Alone()
    {
        // 'a' + 'b' is integer arithmetic, not string concatenation.
        string output = Rewrite(
            "class C { int F() { return 'a' + 'b'; } }");
        Assert.DoesNotContain("$\"", output);
    }

    [Fact]
    public void Rewrites_Char_Operand_When_Chain_Is_String_Typed()
    {
        // "x" + 'a' is string concatenation; the char becomes an interpolation hole.
        string output = Rewrite(
            "class C { string F() { return \"x\" + 'a'; } }");
        Assert.Contains("$\"x{'a'}\"", output);
    }

    [Fact]
    public void Escapes_Braces_And_Quotes_In_Literal_Text()
    {
        // A literal containing { } " \ must be escaped inside the interpolation.
        string output = Rewrite(
            "class C { string F(string x) { return \"a{b}\\\"c\\\\d\" + x; } }");
        Assert.Contains("$\"a{{b}}\\\"c\\\\d{x}\"", output);
    }

    [Fact]
    public void Leaves_Invocation_Operand_Alone()
    {
        // A method call could have a side effect; only simple names / member access
        // are rewritten, so this concatenation is kept.
        string output = Rewrite(
            "class C { string G() { return \"y\"; } string F() { return \"hi \" + G(); } }");
        Assert.Contains("\"hi \" + G()", output);
        Assert.DoesNotContain("$\"", output);
    }

    [Fact]
    public void Leaves_Already_Interpolated_Operand_Alone()
    {
        // An operand that is itself an interpolated string is left untouched.
        string output = Rewrite(
            "class C { string F(string x) { return \"hi \" + $\"{x}\"; } }");
        Assert.DoesNotContain("$\"hi ", output);
    }

    [Fact]
    public void Leaves_Plus_Equals_Alone()
    {
        // Compound assignment is not a BinaryExpression and is never rewritten.
        string output = Rewrite(
            "class C { void F(string x) { x += \"!\"; } }");
        Assert.Contains("x += \"!\"", output);
    }

    private static string Rewrite(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var model = SemanticModelProvider.ForSingleTree(tree);
        return new ConcatToInterpolationRewriter(model)
            .Visit(tree.GetRoot())!.ToFullString();
    }
}
