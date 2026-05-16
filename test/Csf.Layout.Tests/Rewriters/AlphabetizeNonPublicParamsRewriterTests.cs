using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class AlphabetizeNonPublicParamsRewriterTests
{
    [Fact]
    public void Alphabetizes_Private_Method_Params()
    {
        string source = "class C { private void F(int z, int a, int m) { } }";
        string output = Rewrite(source);
        Assert.Matches(@"F\(int a,\s*int m,\s*int z\)", output);
    }

    [Fact]
    public void Leaves_Public_Method_Alone()
    {
        string source = "class C { public void F(int z, int a) { } }";
        string output = Rewrite(source);
        Assert.Contains("F(int z, int a)", output);
    }

    [Fact]
    public void Pins_Cancellation_Token_Last()
    {
        string source = """
            using System.Threading;
            class C { private void F(CancellationToken ct, int b, int a) { } }
            """;
        string output = Rewrite(source);
        Assert.Matches(@"F\(int a,\s*int b,\s*CancellationToken ct\)", output);
    }

    [Fact]
    public void Pins_Params_Last()
    {
        string source = "class C { private void F(int b, params int[] xs) { } }";
        string output = Rewrite(source);
        Assert.Contains("F(int b, params int[] xs)", output);
    }

    private static string Rewrite(string source)
        => new AlphabetizeNonPublicParamsRewriter().Visit(
            CSharpSyntaxTree.ParseText(source).GetRoot())!.ToFullString();
}
