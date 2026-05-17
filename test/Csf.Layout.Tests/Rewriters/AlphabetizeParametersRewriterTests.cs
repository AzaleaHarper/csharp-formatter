using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class AlphabetizeParametersRewriterTests
{
    [Fact]
    public void Alphabetizes_Private_Method_Params()
    {
        const string source = "class C { private void F(int z, int a, int m) { } }";
        string output = Rewrite(source);
        Assert.Matches(@"F\(int a,\s*int m,\s*int z\)", output);
    }

    [Fact]
    public void Alphabetizes_Public_Method_Params()
    {
        const string source = "class C { public void F(int z, int a) { } }";
        string output = Rewrite(source);
        Assert.Matches(@"F\(int a,\s*int z\)", output);
    }

    [Fact]
    public void Alphabetizes_Public_Constructor_Params()
    {
        const string source = "class C { public C(int z, int a) { } }";
        string output = Rewrite(source);
        Assert.Matches(@"C\(int a,\s*int z\)", output);
    }

    [Fact]
    public void Leaves_Override_Method_Alone()
    {
        const string source = """
            class B { public virtual void F(int z, int a) { } }
            class C : B { public override void F(int z, int a) { } }
            """;
        string output = Rewrite(source);
        Assert.Contains("override void F(int z, int a)", output);
    }

    [Fact]
    public void Leaves_Virtual_Method_Alone()
    {
        const string source = "class C { public virtual void F(int z, int a) { } }";
        string output = Rewrite(source);
        Assert.Contains("virtual void F(int z, int a)", output);
    }

    [Fact]
    public void Leaves_Abstract_Method_Alone()
    {
        const string source = "abstract class C { public abstract void F(int z, int a); }";
        string output = Rewrite(source);
        Assert.Contains("abstract void F(int z, int a)", output);
    }

    [Fact]
    public void Leaves_Partial_Method_Alone()
    {
        const string source = """
            partial class C
            {
                partial void F(int z, int a);
                partial void F(int z, int a) { }
            }
            """;
        string output = Rewrite(source);
        Assert.Contains("partial void F(int z, int a);", output);
        Assert.Contains("partial void F(int z, int a) { }", output);
    }

    [Fact]
    public void Leaves_Explicit_Interface_Implementation_Alone()
    {
        const string source = """
            interface IFoo { void Bar(int z, int a); }
            class C : IFoo { void IFoo.Bar(int z, int a) { } }
            """;
        string output = Rewrite(source);
        Assert.Contains("void IFoo.Bar(int z, int a)", output);
    }

    [Fact]
    public void Leaves_Implicit_Interface_Implementation_Alone()
    {
        const string source = """
            interface IFoo { void Bar(int z, int a); }
            class C : IFoo { public void Bar(int z, int a) { } }
            """;
        string output = Rewrite(source);
        Assert.Contains("public void Bar(int z, int a)", output);
    }

    [Fact]
    public void Leaves_Record_Primary_Constructor_Alone()
    {
        const string source = "record R(int z, int a);";
        string output = Rewrite(source);
        Assert.Contains("record R(int z, int a)", output);
    }

    [Fact]
    public void Pins_Cancellation_Token_Last()
    {
        const string source = """
            using System.Threading;
            class C { public void F(CancellationToken ct, int b, int a) { } }
            """;
        string output = Rewrite(source);
        Assert.Matches(@"F\(int a,\s*int b,\s*CancellationToken ct\)", output);
    }

    [Fact]
    public void Pins_Params_Last()
    {
        const string source = "class C { public void F(int b, params int[] xs) { } }";
        string output = Rewrite(source);
        Assert.Contains("F(int b, params int[] xs)", output);
    }

    [Fact]
    public void Pins_Optional_Parameter_To_Tail()
    {
        const string source = "class C { public void F(int z, int a = 1) { } }";
        string output = Rewrite(source);
        Assert.Matches(@"F\(int z,\s*int a = 1\)", output);
    }

    [Fact]
    public void Pins_This_Extension_Parameter_First()
    {
        const string source = "static class C { public static void F(this int z, int a) { } }";
        string output = Rewrite(source);
        Assert.Matches(@"F\(this int z,\s*int a\)", output);
    }

    private static string Rewrite(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var model = SemanticModelProvider.ForSingleTree(tree);
        return new AlphabetizeParametersRewriter(model).Visit(tree.GetRoot())!.ToFullString();
    }
}
