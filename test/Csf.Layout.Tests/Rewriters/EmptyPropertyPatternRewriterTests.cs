using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class EmptyPropertyPatternRewriterTests
{
    [Theory]
    [InlineData(
        "var b = x switch { Point { } => 1, _ => 0 };",
        "var b = x switch { Point { } => 1, _ => 0 };")]
    [InlineData(
        "switch (x) { case Point { }: break; }",
        "switch (x) { case Point { }: break; }")]
    [InlineData(
        "var b = x is { Inner: Point { } };",
        "var b = x is { Inner: Point { } };")]
    [InlineData(
        "var b = x is Point { };",
        "var b = x is Point;")]
    [InlineData(
        "var b = x is Point { } p;",
        "var b = x is Point p;")]
    [InlineData(
        "var b = x is Point(1, 2) { };",
        "var b = x is Point(1, 2);")]
    public void Below_C_Sharp_9_Keeps_A_Bare_Type_Pattern_Outside_An_Is(
        string input,
        string expected)
        => Assert.Equal(
            expected,
            Rewrite(
                input,
                typePatternsAllowed: false));

    [Theory]
    [InlineData(
        "var b = x is Point(1, 2) { };",
        "var b = x is Point(1, 2);")]
    [InlineData(
        "var b = x is (1, 2) { };",
        "var b = x is (1, 2);")]
    [InlineData(
        "var b = x is Point(1, 2) { } p;",
        "var b = x is Point(1, 2) p;")]
    [InlineData(
        "var b = x is Point { };",
        "var b = x is Point;")]
    [InlineData(
        "var b = x is Point { } p;",
        "var b = x is Point p;")]
    [InlineData(
        "var b = x is not Point { };",
        "var b = x is not Point;")]
    [InlineData(
        "var b = x is { Inner: Point { } };",
        "var b = x is { Inner: Point };")]
    [InlineData(
        "var b = x switch { Point { } => 1, Point(1, 2) { } => 2, _ => 0 };",
        "var b = x switch { Point => 1, Point(1, 2) => 2, _ => 0 };")]
    [InlineData(
        "switch (x) { case Point { }: break; }",
        "switch (x) { case Point: break; }")]
    public void Drops_The_Empty_Braces_From_A_Pattern_That_Still_Names_What_It_Matches(
        string input,
        string expected)
    {
        var output
            = Rewrite(
                input,
                typePatternsAllowed: true);

        Assert.Equal(
            expected,
            output);

        // The rewritten node kinds differ from what the text reparses to (`x is Point` is a
        // binary `is`), so the output must at least parse clean.
        Assert.Empty(
            CSharpSyntaxTree.ParseText(
                output)
                .GetDiagnostics());
    }

    [Theory]
    [InlineData("var b = x is { };")]
    [InlineData("var b = x is { } y;")]
    [InlineData("var b = x is Point { /* why */ };")]
    [InlineData("var b = x is Point { } /* why */;")]
    [InlineData("var b = x is Point { X: 1 };")]
    [InlineData("var b = x is (1) { };")]
    [InlineData("var b = x is (1) { } y;")]
    public void Keeps_The_Not_Null_Test_A_One_Element_Positional_And_Braces_Holding_A_Comment(
        string input)
        => Assert.Equal(
            input,
            Rewrite(
                input,
                typePatternsAllowed: true));

    private static string Rewrite(
        string source,
        bool typePatternsAllowed)
        => new EmptyPropertyPatternRewriter(
            typePatternsAllowed)
            .Visit(
                CSharpSyntaxTree.ParseText(
                    source)
                    .GetRoot())
            .ToFullString();
}
