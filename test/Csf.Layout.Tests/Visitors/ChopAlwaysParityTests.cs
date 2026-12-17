using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// #303 rulings (2026-08-27): <c>&amp;&amp;</c> / <c>||</c> / <c>??</c> chains chop in
/// EVERY statement position from one operator — parity with compound if/while
/// conditions — EXCEPT the small-lambda rule (one operator, operands at most one
/// property deep, stays inline); <c>?.</c>-chains chop identically to
/// <c>.</c>-chains (spec § 4), including the null-conditional assignment shape; and
/// <c>for</c>-header internal statements take their ordinary statement layout.
/// </summary>
public sealed class ChopAlwaysParityTests
{
    [Fact]
    public void Await_Operand_Logical_Chain_In_Return_Chops_Per_Operand()
    {
        // The pre-ruling flat path: a 1-operator chain whose operands are await
        // expressions collapsed to one flat DocText and shipped past the line
        // limit (the private corpus authorization handlers, #303).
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

        Assert
            .Contains(
                "return await HasRolesAsync(\n            requirement)\n            && await CanActAsync(\n                resource);",
                formatted);
    }

    [Fact]
    public void Coalesce_In_Initializer_Member_Assignment_Chops()
    {
        // `Prop = a ?? b,` inside `{ }` braces stayed flat while a `.`-chain in
        // the same position chopped (#303).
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

        // `Fallback` is a type receiver, so its chain link stays inline.
        Assert
            .Contains(
                "Mode\n                = w\n                    .Mode\n                    ?? Fallback.Mode,",
                formatted);
    }

    [Fact]
    public void Complex_Argument_List_Chops_In_Equals_Clause()
    {
        // #305 ruling 2026-08-28: an argument list chops when any argument is
        // itself an invocation-with-arguments, an object creation, a
        // collection expression, or a block lambda — even in the flat-
        // preferring `=` clause where a type-receiver call renders inline.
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

        Assert
            .DoesNotContain(
                "Create(Helper.RandomEmail(), new Item(1), [2])",
                formatted);

        Assert
            .Contains(
                "Helper.RandomEmail(),",
                formatted);
    }

    [Fact]
    public void Complex_Argument_Property_Initializer_Chops()
    {
        // #305 ruling 2026-08-28: the flat text path rendered
        // `{ get; } = Factory.Make(..., new() { ... })` to any width — a
        // structurally complex argument now routes the initializer through
        // the expression visitors so the argument list chops.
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

        Assert
            .DoesNotContain(
                "Create(Helper.RandomEmail(), new Item(1), [2])",
                formatted);

        Assert
            .Contains(
                "Helper.RandomEmail(),",
                formatted);
    }

    [Fact]
    public void Conditional_Access_Assignment_Chops_With_Equals_Continuation()
    {
        // `a?.b = x` nests the assignment INSIDE the conditional access, so it
        // never reaches AssignmentVisitor.BuildStatement — the chain chops per
        // link and the `=` still opens its continuation line (#303 ruling 2).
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

        Assert
            .Contains(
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

        Assert
            .Contains(
                "return incoming\n            ?.Next\n            ?.Value;",
                formatted);
    }

    [Fact]
    public void Deep_Operand_Single_Operator_Lambda_Body_Starts_On_The_Arrow_Line()
    {
        // The body follows the arrow wherever the lambda stands; a single-operator binary
        // stays whole while its line fits.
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

        Assert
            .Contains(
                "x => x.Parent.Id == id",
                formatted);
    }

    [Fact]
    public void For_Header_Expression_Initializer_Splits_At_Equals()
    {
        // Ruling 3: header internals take the statement layout; an expression
        // initializer is an assignment and gets the `=` continuation line.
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

        Assert
            .Contains(
                "for (\n            j\n                = Seed(\n                    n);\n            j < n;\n            j++)",
                formatted);
    }

    [Fact]
    public void Multi_Declarator_For_Initializer_Keeps_Flat_Clause()
    {
        // The structural layout diverts only shapes with a single owner; a
        // multi-declarator initializer keeps the flat comma-joined clause.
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

        Assert
            .Contains(
                "for (\n            int a = 0, b = 1;",
                formatted);
    }

    [Fact]
    public void Multi_Operator_Comparison_Lambda_Chops()
    {
        // Three operators — outside the single-operator small-lambda rule;
        // the logical chain chops per operand.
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

        Assert
            .Contains(
                "x.Id == id\n",
                formatted);

        Assert
            .Contains(
                "&& x.Type == t",
                formatted);
    }

    [Fact]
    public void Negated_Parenthesized_Condition_Chops()
    {
        // #305 ruling 2026-08-28: `if (!(a && b))` chops the inner compound
        // with the `!(` wrapper preserved.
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

        Assert
            .Contains(
                "(!(required",
                formatted);

        Assert
            .Contains(
                "&& !has))",
                formatted);

        Assert
            .DoesNotContain(
                "required && !has",
                formatted);
    }

    [Fact]
    public void Return_Parenthesized_Or_Chops_Through_The_Parens()
    {
        // #305 ruling 2026-08-28: chop-always sees through parentheses. The
        // parens are preserved — layout only, never a rewrite.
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

        Assert
            .Contains(
                "|| x",
                formatted);

        Assert
            .DoesNotContain(
                "IsProd || x",
                formatted);
    }

    [Fact]
    public void Simple_Argument_Property_Initializer_Splits_The_Static_Head()
    {
        // #305 ruling 2026-08-28: a static call head splits after the
        // receiver even with simple arguments; the atoms (literals,
        // Guid.NewGuid()) still ride inline on their argument lines.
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

        Assert
            .Contains(
                "= Factory\n            .Create(\n                1,\n                2,\n                Guid.NewGuid());",
                formatted);
    }

    [Fact]
    public void Single_Operator_Arithmetic_Stays_Inline()
    {
        // The chop_always kinds are && / || / ?? only; a 1-operator arithmetic
        // binary keeps the 2-operator wrap rule.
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

        Assert
            .Contains(
                "return a + b;",
                formatted);
    }

    [Fact]
    public void Single_Operator_Coalesce_Declaration_Chops()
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

        Assert
            .Contains(
                "var value\n            = name\n                ?? fallback;",
                formatted);
    }

    [Fact]
    public void Single_Operator_Logical_Return_Chops()
    {
        // Parity with `if (a && b)`, which chops even at 2 clauses.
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

        Assert
            .Contains(
                "return a\n            && b;",
                formatted);
    }

    [Fact]
    public void Small_Lambda_Single_Operator_Shallow_Body_Stays_Inline()
    {
        // The small-lambda rule (ruled 2026-08-27, superseding the earlier
        // no-exception answer): exactly one operator, each side at most one
        // property deep — the statement-position chop-always parity does not
        // reach inside such a lambda.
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

        Assert
            .Contains(
                "x => x.A && x.B",
                formatted);
    }

    [Fact]
    public void Ternary_Condition_Compound_Chops()
    {
        // #305 ruling 2026-08-28: the `?`/`:` arms already chopped; a
        // multi-clause condition now chops with them.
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

        Assert
            .Contains(
                "&& c",
                formatted);

        Assert
            .Contains(
                "? 1",
                formatted);

        Assert
            .DoesNotContain(
                "c && c.Ready ?",
                formatted);
    }

    [Fact]
    public void Trivial_For_Initializer_Stays_Inline()
    {
        // Refined ruling 2026-08-27: a literal/identifier atom initializer
        // (`var i = 0` or equivalent) keeps the whole clause on one line.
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

        Assert
            .Contains(
                "for (\n            var i = 0;",
                formatted);
    }

    private static string Format(
        string source)
        => new DocRenderer()
            .Render(
                CSharpDocBuilder
                    .BuildFromSource(
                        source));
}
