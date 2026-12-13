using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class AlphabetizeSwitchCasesRewriterTests
{
    [Fact]
    public void Alphabetizes_Constant_Switch_Expression_Arms()
    {
        var source
            = """class C { string F(int x) => x switch { 3 => "c", 1 => "a", 2 => "b" }; }""";

        var output
            = Rewrite(
                source);

        Assert
            .True(
                output
                    .IndexOf(
                        "1 =>",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            """2 =>""",
                            StringComparison.Ordinal));

        Assert
            .True(
                output
                    .IndexOf(
                        "2 =>",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            """3 =>""",
                            StringComparison.Ordinal));
    }

    [Fact]
    public void Alphabetizes_Member_Access_Arms()
    {
        const string source
            = """class C { int F(Color color) => color switch { Color.Red => 1, Color.Blue => 2, _ => 0 }; }""";

        Assert
            .Equal(
                """class C { int F(Color color) => color switch { Color.Blue => 2, Color.Red => 1, _ => 0 }; }""",
                Rewrite(
                    source));
    }

    [Fact]
    public void Alphabetizes_Statement_Switch_Cases()
    {
        var source
            = """
            class C { void F(int x) { switch (x) { case 3: break; case 1: break; case 2: break; } } }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .True(
                output
                    .IndexOf(
                        "case 1",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            """case 2""",
                            StringComparison.Ordinal));

        Assert
            .True(
                output
                    .IndexOf(
                        "case 2",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            """case 3""",
                            StringComparison.Ordinal));
    }

    [Fact]
    public void Does_Not_Reorder_Arms_Spanning_Conditional_Directive()
    {
        // Arms split across #if/#else (Polly RetryHelper): csf sees one branch's arms
        // and would alphabetize them, but reordering around the directive corrupts it,
        // so the other config gets a duplicate/unreachable pattern (CS8510). The whole
        // switch is left untouched.
        var source
            = """
            class C
            {
                int F(int x) => x switch
                {
                    1 => 10,
            #if FOO
                    3 => 30,
                    2 => 20,
            #else
                    3 => 33,
                    2 => 22,
            #endif
                    _ => 0
                };
            }
            """;

        var output
            = Rewrite(
                source);

        // The active (#else) branch keeps its source order: 3 before 2, not sorted.
        Assert
            .True(
                output
                    .IndexOf(
                        "3 => 33",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            "2 => 22",
                            StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""class C { int F(Shape s) => s switch { Square => 1, Polygon => 2, Circle => 3 }; }""")]
    [InlineData("""class C { int F(Pet p) => p switch { Zebra => 1, Animal => 2 }; }""")]
    public void Leaves_Bare_Name_Arms_In_Source_Order(
        string source)
        => Assert
            .Equal(
                source,
                Rewrite(
                    source));

    [Fact]
    public void Leaves_Bare_Name_Cases_In_Source_Order()
    {
        const string source
            = """class C { int F(Shape s) { switch (s) { case Square: return 1; case Polygon: return 2; case Circle: return 3; } return 0; } }""";

        Assert
            .Equal(
                source,
                Rewrite(
                    source));
    }

    [Fact]
    public void Pins_Default_Last()
    {
        var source
            = """
            class C { void F(int x) { switch (x) { default: break; case 1: break; } } }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .True(
                output
                    .IndexOf(
                        "case 1",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            """default""",
                            StringComparison.Ordinal));
    }

    [Fact]
    public void Skips_Switch_Expression_With_Relational_Pattern()
    {
        // A relational pattern can overlap a constant, so first-match order is
        // significant — the whole switch expression is left alone.
        var source
            = """class C { string F(int x) => x switch { < 10 => "lt", 5 => "eq", _ => "d" }; }""";

        var output
            = Rewrite(
                source);

        Assert
            .True(
                output
                    .IndexOf(
                        "< 10",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            """5 =>""",
                            StringComparison.Ordinal));
    }

    [Fact]
    public void Skips_When_Goto_Case_Present()
    {
        var source
            = """
            class C { void F(int x) { switch (x) { case 2: goto case 1; case 1: break; } } }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .True(
                output
                    .IndexOf(
                        "case 2",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            """case 1""",
                            StringComparison.Ordinal));
    }

    private static string Rewrite(
        string source)
        => new AlphabetizeSwitchCasesRewriter()
            .Visit(
                CSharpSyntaxTree
                    .ParseText(
                        source)
                    .GetRoot())
            .ToFullString();
}
