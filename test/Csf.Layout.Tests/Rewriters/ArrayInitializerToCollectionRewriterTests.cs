using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class ArrayInitializerToCollectionRewriterTests
{
    [Theory]
    [InlineData(
        "class C { int[] _primes = { 2, 3 }; }",
        "int[] _primes = [2, 3];")]
    [InlineData(
        "class C { int[] P { get; } = { 2 }; }",
        "int[] P { get; } = [2];")]
    [InlineData(
        "class C { void F() { string[] names = { \"a\" }; } }",
        "string[] names = [\"a\"];")]
    [InlineData(
        "class C { void F() { int[] none = { }; } }",
        "int[] none = [];")]
    [InlineData(
        "class C { int[][] _rows = { new[] { 1 }, new[] { 2 } }; }",
        "int[][] _rows = [new[] { 1 }, new[] { 2 }];")]
    public void Rewrites_A_Declarations_Array_Initializer(
        string input,
        string expected)
    {
        Assert.Contains(
            expected,
            Rewrite(
                input));
    }

    [Fact]
    public void Keeps_Comments_And_Line_Breaks_With_Their_Elements()
    {
        const string input
            = "class C\n{\n    int[] _primes =\n    {\n        // first\n        2, // even\n        3,\n    };\n}\n";

        Assert.Equal(
            "class C\n{\n    int[] _primes =\n    [\n        // first\n        2, // even\n        3,\n    ];\n}\n",
            Rewrite(
                input));
    }

    [Theory]
    [InlineData(
        "class C { int[,] _grid = { { 1, 2 }, { 3, 4 } }; }")]
    [InlineData(
        "class C { void F() { var o = new O { Items = { 1, 2 } }; } }")]
    [InlineData(
        "class C { void F() { var a = new int[] { 1, 2 }; } }")]
    public void Leaves_Other_Initializers_Alone(
        string input)
    {
        Assert.Equal(
            input,
            Rewrite(
                input));
    }

    private static string Rewrite(
        string source)
        => new ArrayInitializerToCollectionRewriter()
            .Visit(
                CSharpSyntaxTree.ParseText(
                    source)
                    .GetRoot())
            .ToFullString();
}
