using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class CompoundAssignmentRewriterTests
{
    [Theory]
    [InlineData(
        "string text = \"a\"; text = text + \"b\"; return text;",
        "text += \"b\";",
        "ab")]
    [InlineData(
        "var options = Options.A; options = options | Options.B; return options.ToString();",
        "options |= Options.B;",
        "A, B")]
    [InlineData(
        """Func<string> chain = () => "1"; Func<string> second = () => "2"; chain = chain + second; return chain();""",
        "chain += second;",
        "2")]
    [InlineData(
        "Raised = Raised + Increment; Raised(); return count.ToString();",
        "Raised += Increment;",
        "1")]
    public void Folds_A_Built_In_Operator(
        string body,
        string folded,
        string expected)
    {
        var source
            = $$"""
            using System;
            [Flags] enum Options { A = 1, B = 2 }
            static class Probe
            {
                static int count;
                static event Action Raised;
                static void Increment() => count++;
                public static string Run() { {{body}} }
            }
            """;

        AssertComputesTheSame(
            expected,
            source);

        Assert
            .Contains(
                folded,
                Rewrite(
                    source));
    }

    [Fact]
    public void Folds_A_User_Type_With_Only_A_Binary_Operator()
    {
        // With no `operator +=`, `p += 5` is `p = p + 5`: a new Plain either way.
        const string source
            = """
            sealed class Plain
            {
                public int Value;
                public static Plain operator +(Plain left, int right) => new Plain { Value = left.Value + right };
            }
            static class Probe
            {
                public static string Run()
                {
                    var plain = new Plain { Value = 1 };
                    var alias = plain;
                    plain = plain + 5;
                    return $"plain={plain.Value} alias={alias.Value}";
                }
            }
            """;

        AssertComputesTheSame(
            "plain=6 alias=1",
            source);

        Assert
            .Contains(
                "plain += 5;",
                Rewrite(
                    source));
    }

    [Fact]
    public void Folds_Add_With_Literal()
    {
        // x = x + 1 → x += 1: plain local, binary left is the LHS, side-effect-free.
        var output
            = Rewrite(
                "class C { void M(int x) { x = x + 1; } }");

        Assert
            .Contains(
                "x += 1",
                output);

        Assert
            .DoesNotContain(
                "x = x + 1",
                output);
    }

    [Fact]
    public void Folds_An_Int()
    {
        const string source
            = """
            static class Probe
            {
                public static string Run()
                {
                    int total = 1;
                    total = total + 5;
                    return total.ToString();
                }
            }
            """;

        AssertComputesTheSame(
            "6",
            source);

        Assert
            .Contains(
                "total += 5;",
                Rewrite(
                    source));
    }

    [Fact]
    public void Folds_Member_Access_Chain_Of_Identifiers()
    {
        // this.n = this.n - 1 → this.n -= 1: an all-identifier chain is side-effect-free.
        var output
            = Rewrite(
                "class C { int n; void M() { this.n = this.n - 1; } }");

        Assert
            .Contains(
                "this.n -= 1",
                output);

        Assert
            .DoesNotContain(
                "this.n = this.n - 1",
                output);
    }

    [Fact]
    public void Folds_Multiply_With_Variable()
    {
        // x = x * y → x *= y.
        var output
            = Rewrite(
                "class C { void M(int x, int y) { x = x * y; } }");

        Assert
            .Contains(
                "x *= y",
                output);

        Assert
            .DoesNotContain(
                "x = x * y",
                output);
    }

    [Fact]
    public void Folds_Shift_Operator()
    {
        // x = x << 2 → x <<= 2: the shift operators are in scope (>>> is not).
        var output
            = Rewrite(
                "class C { void M(int x) { x = x << 2; } }");

        Assert
            .Contains(
                "x <<= 2",
                output);
    }

    [Fact]
    public void Folds_When_The_Compound_Operator_Is_Not_The_One_Chosen()
    {
        // The type's own `+` wins over an extension `+=`, so `tally += 5` still calls `+`.
        const string source
            = """
            sealed class Tally
            {
                public int Value;
                public static Tally operator +(Tally left, int right) => new Tally { Value = left.Value + right };
            }
            static class TallyOperators
            {
                extension(Tally tally)
                {
                    public void operator +=(int right) => tally.Value = tally.Value + right;
                }
            }
            static class Probe
            {
                public static string Run()
                {
                    var tally = new Tally { Value = 1 };
                    var alias = tally;
                    tally = tally + 5;
                    return $"tally={tally.Value} alias={alias.Value}";
                }
            }
            """;

        AssertComputesTheSame(
            "tally=6 alias=1",
            source);

        Assert
            .Contains(
                "tally += 5;",
                Rewrite(
                    source));
    }

    [Fact]
    public void Keeps_An_Assignment_A_Checked_Compound_Operator_Would_Take()
    {
        // In a checked context `meter += 5` calls `operator checked +=`.
        const string source
            = """
            sealed class Meter
            {
                public int Value;
                public static Meter operator +(Meter left, int right) => new Meter { Value = left.Value + right };
                public void operator +=(int right) => Value = Value + right;
                public void operator checked +=(int right) => Value = checked(Value + right);
            }
            static class Probe
            {
                public static string Run()
                {
                    var meter = new Meter { Value = 1 };
                    var alias = meter;
                    checked
                    {
                        meter = meter + 5;
                    }
                    return $"meter={meter.Value} alias={alias.Value}";
                }
            }
            """;

        AssertComputesTheSame(
            "meter=6 alias=1",
            source);

        Assert
            .Contains(
                "meter = meter + 5;",
                Rewrite(
                    source));
    }

    [Theory]
    [InlineData("sealed class Tally { public int Value; public static Tally operator +(Tally left, int right) => new Tally { Value = left.Value + right }; public void operator +=(int right) => Value = Value + right; }")]
    [InlineData("class Counter { public int Value; public void operator +=(int right) => Value = Value + right; } sealed class Tally : Counter { public static Tally operator +(Tally left, int right) => new Tally { Value = left.Value + right }; }")]
    [InlineData("sealed class Tally { public int Value; } static class TallyOperators { extension(Tally tally) { public static Tally operator +(Tally left, int right) => new Tally { Value = left.Value + right }; public void operator +=(int right) => tally.Value = tally.Value + right; } }")]
    public void Keeps_An_Assignment_A_User_Defined_Compound_Operator_Would_Take(
        string declarations)
    {
        // `tally += 5` calls `operator +=` (declared on the type, on a base, or in an
        // extension block with the `+`), which changes the Tally in place, where
        // `tally = tally + 5` makes a new one: folded, the alias sees the change.
        var source
            = $$"""
            {{declarations}}
            static class Probe
            {
                public static string Run()
                {
                    var tally = new Tally { Value = 1 };
                    var alias = tally;
                    tally = tally + 5;
                    return $"tally={tally.Value} alias={alias.Value}";
                }
            }
            """;

        AssertComputesTheSame(
            "tally=6 alias=1",
            source);

        Assert
            .Contains(
                "tally = tally + 5;",
                Rewrite(
                    source));
    }

    [Fact]
    public void Keeps_An_Assignment_An_Interface_Compound_Operator_Would_Take()
    {
        // For a T constrained to the interface, `item += 5` calls the interface's instance
        // `operator +=`, which no member of T itself declares.
        const string source
            = """
            interface ICounter<TSelf> where TSelf : ICounter<TSelf>
            {
                int Value { get; set; }
                static abstract TSelf operator +(TSelf left, int right);
                void operator +=(int right);
            }
            sealed class Counter : ICounter<Counter>
            {
                public int Value { get; set; }
                public static Counter operator +(Counter left, int right) => new Counter { Value = left.Value + right };
                public void operator +=(int right) => Value = Value + right;
            }
            static class Probe
            {
                public static string Run()
                {
                    var counter = new Counter { Value = 1 };
                    return Bump(counter) + " alias=" + counter.Value;
                }

                static string Bump<T>(T item) where T : ICounter<T>
                {
                    item = item + 5;
                    return "item=" + item.Value;
                }
            }
            """;

        AssertComputesTheSame(
            "item=6 alias=1",
            source);

        Assert
            .Contains(
                "item = item + 5;",
                Rewrite(
                    source));
    }

    // The probe computes `expected` before and after the rewrite.
    private static void AssertComputesTheSame(
        string expected,
        string source)
    {
        Assert
            .Equal(
                expected,
                Executed
                    .Run(
                        source));

        Assert
            .Equal(
                expected,
                Executed
                    .Run(
                        Rewrite(
                            source)));
    }

    [Fact]
    public void Keeps_Element_Access_Target()
    {
        // a[i] = a[i] + 1: an indexer read can have side effects and `+=` would evaluate the
        // index once where `a[i] = a[i] + 1` evaluates it twice — not provably equivalent.
        var output
            = Rewrite(
                "class C { void M(int[] a, int i) { a[i] = a[i] + 1; } }");

        Assert
            .Contains(
                "a[i] = a[i] + 1",
                output);

        Assert
            .DoesNotContain(
                "a[i] +=",
                output);
    }

    [Fact]
    public void Keeps_Left_Associative_Chain()
    {
        // x = x + y + z parses as x = (x + y) + z; the binary's left is (x + y), not x, so
        // the self-assignment shape does not hold — keep it.
        var output
            = Rewrite(
                "class C { void M(int x, int y, int z) { x = x + y + z; } }");

        Assert
            .Contains(
                "x = x + y + z",
                output);

        Assert
            .DoesNotContain(
                "x +=",
                output);
    }

    [Fact]
    public void Keeps_Object_Initializer_Member()
    {
        // new C { P = P | F } is an object-initializer member, not an assignment statement;
        // a compound assignment is illegal there (CS0747), so the `=` must NOT fold.
        var output
            = Rewrite(
                """class C { public int P { get; set; } const int F = 1; C Make() => new C { P = P | F }; }""");

        Assert
            .Contains(
                "P = P | F",
                output);

        Assert
            .DoesNotContain(
                "P |=",
                output);
    }

    [Fact]
    public void Keeps_When_Left_Operand_Is_Not_The_Target()
    {
        // x = y + x: the binary's left is y, not the assignment target x — folding to x += y
        // would be wrong (it would mean x = x + y), so keep the assignment as written.
        var output
            = Rewrite(
                "class C { void M(int x, int y) { x = y + x; } }");

        Assert
            .Contains(
                "x = y + x",
                output);

        Assert
            .DoesNotContain(
                "x +=",
                output);
    }

    [Fact]
    public void Keeps_With_Expression_Initializer_Member()
    {
        // `r with { P = P | F }` is a with-initializer member; a compound assignment is
        // illegal there (CS0747) and an init-only property cannot be compound-assigned
        // (CS8852), so the `=` must NOT fold. This is the corpus-found regression.
        var output
            = Rewrite(
                "record R(int P) { const int F = 1; R Toggle() => this with { P = P | F }; }");

        Assert
            .Contains(
                "P = P | F",
                output);

        Assert
            .DoesNotContain(
                "P |=",
                output);
    }

    private static string Rewrite(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        return new CompoundAssignmentRewriter(
            semanticModel)
            .Visit(
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }
}
