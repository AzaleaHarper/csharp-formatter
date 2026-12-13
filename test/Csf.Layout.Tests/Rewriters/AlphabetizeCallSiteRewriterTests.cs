using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class AlphabetizeCallSiteRewriterTests
{
    [Fact]
    public void Does_Not_Sort_When_A_Positional_Follows_A_Named_Argument()
    {
        // `M(beta: 1, alpha: 2, gamma, delta: 4)` — the positional `gamma` is legal
        // only because every named argument before it sits in its natural position.
        // Sorting the named args would strand `gamma` after an out-of-position named
        // argument (CS8323, NSubstitute CastleDynamicProxyFactory). Leave it untouched.
        var source
            = "class C { void F() { M(beta: 1, alpha: 2, gamma, delta: 4); } }";

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "M(beta: 1, alpha: 2, gamma, delta: 4)",
                output);
    }

    [Fact]
    public void Keeps_A_Leading_Positional_Pinned_When_Sorting_The_Named_Tail()
    {
        // The positional `y` leads at slot 0 (binds by index); the named tail sorts
        // alphabetically after it. A positional may precede named arguments, so sorting
        // the named tail is safe — only a positional FOLLOWING a named one is not.
        var source
            = $"class C {{ void F(object x, object y, object z) {{ M(y, c: z, a: x); }} void M(int p, int q, int r) {{ }} }}";

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "M(y, a: x, c: z)",
                output);
    }

    [Fact]
    public void Leaves_Initializer_Straddling_A_Conditional_Directive_Alone()
    {
        // An initializer entry inside a #if block must not be hoisted out of its
        // guard by the alphabetical sort, or it compiles unconditionally and breaks
        // under the configuration that excludes it (Spectre.Console
        // TypeConverterHelper's `#if !NETSTANDARD2_0` map entries, CS0246).
        const string source
            = """
            class C
            {
                Foo M()
                    => new Foo
                    {
                        C = 3,
            #if BAR
                        A = 1,
            #endif
                        B = 2,
                    };
            }
            """;

        var result
            = Rewrite(
                source);

        // The sort is skipped, so the #if guard survives and the entries keep their
        // source order (C before B) rather than alphabetising to A, B, C.
        Assert
            .Contains(
                "#if BAR",
                result);

        Assert
            .True(
                result
                    .IndexOf(
                        "C =",
                        System
                            .StringComparison
                            .Ordinal)
                    < result
                        .IndexOf(
                            "B =",
                            System
                                .StringComparison
                                .Ordinal),
                result);
    }

    [Fact]
    public void Sorts_All_Named_Args()
    {
        var source
            = """class C { void F() { G(z: 1, a: 2, m: 3); } void G(int a, int m, int z) { } }""";

        var output
            = Rewrite(
                source);

        Assert
            .Matches(
                @"G\(a:\s*2,\s*m:\s*3,\s*z:\s*1\)",
                output);
    }

    [Fact]
    public void Sorts_Attribute_Named_Args()
    {
        var source
            = "[A(Z = 1, A = 2)] class C { }";

        var output
            = Rewrite(
                source);

        Assert
            .True(
                output
                    .IndexOf(
                        "A = 2",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            """Z = 1""",
                            StringComparison.Ordinal));
    }

    [Fact]
    public void Sorts_Object_Initializer_Members()
    {
        var source
            = """class C { void F() { var o = new O { Z = 1, A = 2 }; } }""";

        var output
            = Rewrite(
                source);

        Assert
            .True(
                output
                    .IndexOf(
                        "A = 2",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            """Z = 1""",
                            StringComparison.Ordinal));
    }

    [Fact]
    public void Sorts_The_Named_Tail_Of_A_Mixed_Call()
    {
        // A mixed call: the positional argument keeps its slot, and the named
        // arguments are alphabetised among the remaining slots. Pinning each
        // positional argument's slot index keeps binding by position intact, so
        // the rewrite is sound without a semantic model.
        var source
            = """class C { void F() { G(1, z: 2, a: 3); } void G(int x, int a, int z) { } }""";

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "G(1, a: 3, z: 2)",
                output);
    }

    private static string Rewrite(
        string source)
        => new AlphabetizeCallSiteRewriter()
            .Visit(
                CSharpSyntaxTree
                    .ParseText(
                        source)
                    .GetRoot())
            .ToFullString();
}
