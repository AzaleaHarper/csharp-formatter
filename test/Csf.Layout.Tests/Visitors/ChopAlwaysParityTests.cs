using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// Position parity: a binary chain takes the same shape in every statement position, whichever
/// the operator: two atoms joined by one operator are a pair and stay whole, any other chain breaks
/// one operand per line (spec § 3); <c>?.</c>-chains chop as <c>.</c>-chains do (spec § 4), the
/// null-conditional assignment included; and <c>for</c>-header statements take their ordinary
/// statement layout.
/// </summary>
public sealed class ChopAlwaysParityTests
{
    [Fact]
    public void Await_Operand_Logical_Chain_In_Return_Chops_Per_Operand()
    {
        // Each operand is `await` on a call with an argument, so no atom: the `&&` chain breaks per
        // operand.
        const string source
            = """
            class C
            {
                async Task<bool> M(int requirement, int resource)
                {
                    return await HasRolesAsync(requirement) && await CanActAsync(resource);
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert.Contains(
            "return await HasRolesAsync(\n            requirement)\n            && await CanActAsync(\n                resource);",
            formatted);
    }

    [Fact]
    public void Coalesce_Pair_In_Initializer_Member_Splits_At_Equals_And_Stays_Whole()
    {
        // A pair is not an atom, so it leaves the member's `=` line as any value with parts
        // does, and is then written whole on its own line (spec § 3).
        const string source
            = """
            class C
            {
                W M(W w)
                {
                    return new W
                    {
                        Mode = w.Mode ?? Fallback.Mode,
                    };
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert.Contains(
            "Mode\n                = w.Mode ?? Fallback.Mode,",
            formatted);
    }

    [Fact]
    public void Complex_Argument_List_Chops_In_Equals_Clause()
    {
        // An argument list chops in an `=` clause as it does anywhere (spec § 3).
        const string source
            = """
            class C
            {
                void M()
                {
                    var r = Factory.Create(Helper.RandomEmail(), new Item(1), [2]);
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert.DoesNotContain(
            "Create(Helper.RandomEmail(), new Item(1), [2])",
            formatted);

        Assert.Contains(
            "Helper.RandomEmail(),",
            formatted);
    }

    [Fact]
    public void Complex_Argument_Property_Initializer_Chops()
    {
        // A property initializer's value lays out through the expression visitors, so its argument
        // list chops at any width (spec § 3).
        const string source
            = """
            class C
            {
                private static C Value { get; }
                    = Factory.Create(Helper.RandomEmail(), new Item(1), [2]);
            }
            """;

        var formatted
            = Format(
                source);

        Assert.DoesNotContain(
            "Create(Helper.RandomEmail(), new Item(1), [2])",
            formatted);

        Assert.Contains(
            "Helper.RandomEmail(),",
            formatted);
    }

    [Fact]
    public void Conditional_Access_Assignment_Chops_With_Equals_Continuation()
    {
        // `a?.b = x` nests the assignment INSIDE the conditional access, so it never reaches
        // AssignmentVisitor.BuildStatement: the chain chops per link and the `=` still opens its
        // continuation line.
        const string source
            = """
            class C
            {
                void M(C? next)
                {
                    next?.Field!.Value = 3;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert.Contains(
            "next\n            ?.Field!\n            .Value\n            = 3;",
            formatted);
    }

    [Fact]
    public void Conditional_Access_Chain_Chops_Per_Link()
    {
        const string source
            = """
            class C
            {
                int? M(C? incoming)
                {
                    return incoming?.Next?.Value;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert.Contains(
            "return incoming\n            ?.Next\n            ?.Value;",
            formatted);
    }

    [Fact]
    public void Deep_Operand_Comparison_Lambda_Body_Breaks_From_The_Arrow_Line()
    {
        // The body follows the arrow wherever the lambda stands; `x.Parent.Id` is a chain of
        // two, so the comparison is no pair and breaks as it would anywhere, one level in
        // from the lambda's line.
        const string source
            = """
            class C
            {
                IEnumerable<X> M(IEnumerable<X> items, int id)
                {
                    return items.Where(x => x.Parent.Id == id);
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert.Contains(
            "x => x\n                    .Parent\n                    .Id\n                    == id",
            formatted);
    }

    [Fact]
    public void For_Header_Expression_Initializer_Splits_At_Equals()
    {
        // Header internals take the statement layout; an expression initializer is an assignment and
        // gets the `=` continuation line.
        const string source
            = """
            class C
            {
                void M(int n)
                {
                    int j;
                    for (j = Seed(n); j < n; j++)
                    {
                        A(j);
                    }
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert.Contains(
            "for (\n            j\n                = Seed(\n                    n);\n            j < n;\n            j++)",
            formatted);
    }

    [Fact]
    public void Multi_Declarator_For_Initializer_Puts_Later_Declarators_At_The_Same_Level()
    {
        const string source
            = """
            class C
            {
                void M()
                {
                    for (int a = 0, b = 1; a < b; a++)
                    {
                        A(a);
                    }
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert.Contains(
            "for (\n            int a = 0,\n            b = 1;",
            formatted);
    }

    [Fact]
    public void Multi_Operator_Comparison_Lambda_Chops()
    {
        // Three operators: no pair, so the logical chain chops per operand.
        const string source
            = """
            class C
            {
                IEnumerable<X> M(IEnumerable<X> items, int id, int t)
                {
                    return items.Where(x => x.Id == id && x.Type == t);
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert.Contains(
            "x.Id == id\n",
            formatted);

        Assert.Contains(
            "&& x.Type == t",
            formatted);
    }

    [Fact]
    public void Negated_Parenthesized_Pair_Stays_Whole()
    {
        // `!(a && b)`: the pair inside the parentheses stays whole, the `!(` wrapper with
        // it (spec § 3).
        const string source
            = """
            class C
            {
                void M(bool required, bool has)
                {
                    if (!(required && !has))
                    {
                        A();
                    }
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert.Contains(
            "if (!(required && !has))",
            formatted);
    }

    [Fact]
    public void Return_Parenthesized_Or_Pair_Stays_Whole()
    {
        // The pair inside the parentheses stays whole (spec § 3); the parentheses are layout's
        // to keep, the rewriter's to drop.
        const string source
            = """
            class C
            {
                bool M(C x)
                {
                    return (!x.IsProd || x.IsAccepting);
                }

                public bool IsProd;
                public bool IsAccepting;
            }
            """;

        var formatted
            = Format(
                source);

        Assert.Contains(
            "!x.IsProd || x.IsAccepting)",
            formatted);
    }

    [Fact]
    public void Simple_Argument_Property_Initializer_Keeps_The_Static_Head()
    {
        // A type-qualified head is one name (spec § 4): `Factory.Create(` ends the line
        // and the atoms (literals, Guid.NewGuid()) ride inline on their argument lines.
        const string source
            = """
            class C
            {
                private static C Value { get; }
                    = Factory.Create(1, 2, Guid.NewGuid());
            }
            """;

        var formatted
            = Format(
                source);

        Assert.Contains(
            "= Factory.Create(\n            1,\n            2,\n            Guid.NewGuid());",
            formatted);
    }

    [Fact]
    public void Single_Operator_Arithmetic_Stays_Inline()
    {
        // Two atoms, one operator: a pair (spec § 3).
        const string source
            = """
            class C
            {
                int M(int a, int b)
                {
                    return a + b;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert.Contains(
            "return a + b;",
            formatted);
    }

    [Fact]
    public void Single_Operator_Coalesce_Declaration_Stays_Whole_Below_Equals()
    {
        const string source
            = """
            class C
            {
                string M(string? name, string fallback)
                {
                    var value = name ?? fallback;
                    return value;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert.Contains(
            "var value\n            = name ?? fallback;",
            formatted);
    }

    [Fact]
    public void Single_Operator_Logical_Return_Stays_Whole()
    {
        // Parity with `if (a && b)`: a pair in every position.
        const string source
            = """
            class C
            {
                bool M(bool a, bool b)
                {
                    return a && b;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert.Contains(
            "return a && b;",
            formatted);
    }

    [Fact]
    public void Small_Lambda_Single_Operator_Shallow_Body_Stays_Inline()
    {
        // `x.A && x.B` is a pair of two atoms and stays whole, in a lambda as anywhere
        // (spec § 3).
        const string source
            = """
            class C
            {
                IEnumerable<X> M(IEnumerable<X> items)
                {
                    return items.Where(x => x.A && x.B);
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert.Contains(
            "x => x.A && x.B",
            formatted);
    }

    [Fact]
    public void Ternary_Condition_Compound_Chops()
    {
        // A ternary's condition with parts breaks along with its `?`/`:` lines (spec § 3).
        const string source
            = """
            class C
            {
                int? M(C? x)
                {
                    return x is C c && c.Ready ? 1 : null;
                }

                public bool Ready;
            }
            """;

        var formatted
            = Format(
                source);

        Assert.Contains(
            "&& c",
            formatted);

        Assert.Contains(
            "? 1",
            formatted);

        Assert.DoesNotContain(
            "c && c.Ready ?",
            formatted);
    }

    [Fact]
    public void Trivial_For_Initializer_Stays_Inline()
    {
        // A `for` header's declaration keeps an atom value beside its `=` (spec § 3, exception 5).
        const string source
            = """
            class C
            {
                void M(int n)
                {
                    for (var i = 0; i < n; i++)
                    {
                        A(i);
                    }
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert.Contains(
            "for (\n            var i = 0;",
            formatted);
    }

    private static string Format(
        string source)
        => new DocRenderer()
            .Render(
                CSharpDocBuilder.BuildFromSource(
                    source));
}
