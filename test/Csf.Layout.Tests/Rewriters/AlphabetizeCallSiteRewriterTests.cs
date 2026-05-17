using System;
using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class AlphabetizeCallSiteRewriterTests
{
    [Fact]
    public void Keeps_A_Positional_Argument_Pinned_When_Sorting_Named_Around_It()
    {
        // The positional `y` sits at slot 1; named arguments fill slots 0 and 2 and
        // are sorted into those slots without displacing `y` (which binds by index).
        var source = $"class C {{ void F(object x, object y, object z) {{ M(c: z, y, a: x); }} void M(int p, int q, int r) {{ }} }}";

        var output = Rewrite(
            source);

        Assert.Contains(
            "M(a: x, y, c: z)",
            output);
    }

    private static string Rewrite(
        string source)
        => new AlphabetizeCallSiteRewriter()
            .Visit(
                CSharpSyntaxTree
                .ParseText(
                    source)
                .GetRoot())!
            .ToFullString();

    [Fact]
    public void Sorts_All_Named_Args()
    {
        var source = """class C { void F() { G(z: 1, a: 2, m: 3); } void G(int a, int m, int z) { } }""";

        var output = Rewrite(
            source);

        Assert.Matches(
            @"G\(a:\s*2,\s*m:\s*3,\s*z:\s*1\)",
            output);
    }

    [Fact]
    public void Sorts_Attribute_Named_Args()
    {
        var source = "[A(Z = 1, A = 2)] class C { }";

        var output = Rewrite(
            source);

        Assert.True(
            output.IndexOf("A = 2", StringComparison.Ordinal) < output.IndexOf("""Z = 1""", StringComparison.Ordinal));
    }

    [Fact]
    public void Sorts_Object_Initializer_Members()
    {
        var source = """class C { void F() { var o = new O { Z = 1, A = 2 }; } }""";

        var output = Rewrite(
            source);

        Assert.True(
            output.IndexOf("A = 2", StringComparison.Ordinal) < output.IndexOf("""Z = 1""", StringComparison.Ordinal));
    }

    [Fact]
    public void Sorts_The_Named_Tail_Of_A_Mixed_Call()
    {
        // A mixed call: the positional argument keeps its slot, and the named
        // arguments are alphabetised among the remaining slots. Pinning each
        // positional argument's slot index keeps binding by position intact, so
        // the rewrite is sound without a semantic model.
        var source = """class C { void F() { G(1, z: 2, a: 3); } void G(int x, int a, int z) { } }""";

        var output = Rewrite(
            source);

        Assert.Contains(
            "G(1, a: 3, z: 2)",
            output);
    }
}
