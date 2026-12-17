using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class RedundantLambdaParenthesesRewriterTests
{
    [Theory]
    [InlineData(
        "var f = (x) => x;",
        "var f = x => x;")]
    [InlineData(
        "var f = (_) => 1;",
        "var f = _ => 1;")]
    [InlineData(
        "var f = async (x) => await x;",
        "var f = async x => await x;")]
    [InlineData(
        "var f = static (x) => x;",
        "var f = static x => x;")]
    [InlineData(
        "var f = (x) => { return x; };",
        "var f = x => { return x; };")]
    [InlineData(
        "Register((x) => (y) => x + y);",
        "Register(x => y => x + y);")]
    public void Drops_The_Parentheses_Around_A_Single_Untyped_Parameter(
        string input,
        string expected)
        => Assert.Equal(
            expected,
            Rewrite(
                input));

    [Theory]
    [InlineData("var f = (int x) => x;")]
    [InlineData("var f = (ref int x) => x;")]
    [InlineData("var f = (int x = 1) => x;")]
    [InlineData("var f = ([A] int x) => x;")]
    [InlineData("var f = [A] (x) => x;")]
    [InlineData("var f = int (x) => x;")]
    [InlineData("var f = (x, y) => x;")]
    [InlineData("var f = (_, _) => 1;")]
    [InlineData("var f = () => 1;")]
    [InlineData("var f = (/* why */ x) => x;")]
    [InlineData("var f = (x /* why */) => x;")]
    public void Keeps_The_Parentheses_The_Grammar_Or_A_Comment_Needs(
        string input)
        => Assert.Equal(
            input,
            Rewrite(
                input));

    private static string Rewrite(
        string source)
        => new RedundantLambdaParenthesesRewriter()
            .Visit(
                CSharpSyntaxTree.ParseText(
                    source)
                    .GetRoot())
            .ToFullString();
}
