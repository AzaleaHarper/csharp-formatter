using System;
using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class AlphabetizeCallSiteRewriterTests
{
    [Fact]
    public void Leaves_Mixed_Positional_Plus_Named_Alone()
    {
        string source = "class C { void F() { G(1, z: 2, a: 3); } void G(int x, int a, int z) { } }";
        string output = Rewrite(source);
        Assert.Contains("G(1, z: 2, a: 3)", output);
    }

    [Fact]
    public void Sorts_All_Named_Args()
    {
        string source = "class C { void F() { G(z: 1, a: 2, m: 3); } void G(int a, int m, int z) { } }";
        string output = Rewrite(source);
        Assert.Matches(@"G\(a:\s*2,\s*m:\s*3,\s*z:\s*1\)", output);
    }

    [Fact]
    public void Sorts_Attribute_Named_Args()
    {
        string source = "[A(Z = 1, A = 2)] class C { }";
        string output = Rewrite(source);
        Assert.True(output.IndexOf("A = 2", StringComparison.Ordinal)
                  < output.IndexOf("Z = 1", StringComparison.Ordinal));
    }

    [Fact]
    public void Sorts_Object_Initializer_Members()
    {
        string source = "class C { void F() { var o = new O { Z = 1, A = 2 }; } }";
        string output = Rewrite(source);
        Assert.True(output.IndexOf("A = 2", StringComparison.Ordinal)
                  < output.IndexOf("Z = 1", StringComparison.Ordinal));
    }

    private static string Rewrite(string source)
        => new AlphabetizeCallSiteRewriter().Visit(
            CSharpSyntaxTree.ParseText(source).GetRoot())!.ToFullString();
}
