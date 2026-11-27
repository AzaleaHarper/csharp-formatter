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

    private static string Rewrite(
        string source)
        => new AlphabetizeSwitchCasesRewriter()
            .Visit(
                CSharpSyntaxTree
                    .ParseText(
                        source)
                    .GetRoot())
            .ToFullString();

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
    public void Closed_Hierarchy_Switch_Expression_Gains_No_Discard_Arm()
    {
        // Sibling leaf types are mutually exclusive, so sorting them keeps the switch exhaustive.
        const string input
            = """class C { string F(GateState state) => state switch { Shut => "shut", Open => "open", Jammed => "jammed" }; }""";

        var output
            = Rewrite(
                input);

        Assert
            .Matches(
                @"\{\s*Jammed => ""jammed""\s*,\s*Open => ""open""\s*,\s*Shut => ""shut""\s*\}",
                output);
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
}
