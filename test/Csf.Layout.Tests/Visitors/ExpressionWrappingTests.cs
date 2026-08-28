using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// Plan 4 / Task 24b — expression wrapping. Covers the four human-verified wrapping
/// rules: binary operators always wrap with the operator at line start; member-access
/// / invocation chains of 2+ links break with the dot at line start (a single access
/// stays inline); a lambda whose body contains no 2+-link chain renders fully inline;
/// and a <c>return</c> of a multi-line expression puts <c>return</c> alone on its line.
/// </summary>
public sealed class ExpressionWrappingTests
{
    [Fact]
    public void Assignment_Of_Single_Operator_Binary_With_Block_Comment_Wraps()
    {
        // The block-comment flavour of #280: `x /* mid */ + y` keeps the
        // comment by wrapping.
        const string source
            = """
            class C
            {
                int M(int x, int y)
                {
                    var r = x /* mid */ + y;
                    return r;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "/* mid */",
                formatted);
    }

    private static string Format(
        string source)
        => new DocRenderer()
            .Render(
                CSharpDocBuilder
                    .BuildFromSource(
                        source));

    [Fact]
    public void Binary_Expression_Keeps_First_Operand_On_Return_Line()
    {
        // Plan 4 Task 24f gap 1: the first operand stays on the `return` line; only
        // the 2nd-and-later operators wrap below.
        const string source
            = """
            class C
            {
                int M(int x, int y, int z)
                {
                    return x + y + z;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "        return x\n",
                formatted);

        Assert
            .Contains(
                "            + y\n",
                formatted);

        Assert
            .Contains(
                "            + z;",
                formatted);
    }

    [Fact]
    public void Chain_Lambda_Body_Wraps()
    {
        const string source
            = """
            class C
            {
                void M()
                {
                    list.Select(x => x.First().Last());
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "x =>",
                formatted);

        Assert
            .DoesNotContain(
                "x => x.First()",
                formatted);

        Assert
            .Contains(
                ".Last()",
                formatted);
    }

    [Fact]
    public void Lambda_Initialized_Declaration_Breaks_Equals_With_Inline_Lambda()
    {
        // The declaration's `=` always breaks; the lambda right-hand side stays inline.
        const string source
            = """
            class C
            {
                void M()
                {
                    System.Func<int, int> f = x => x + 1;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "System.Func<int, int> f\n            = x => x + 1;",
                formatted);
    }

    [Fact]
    public void Non_Chain_Lambda_Body_Stays_Inline_Even_With_Binary_Operator()
    {
        const string source
            = """
            class C
            {
                void M()
                {
                    list.Select(x => x + 1);
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "x => x + 1",
                formatted);
    }

    [Fact]
    public void Non_Chain_Lambda_With_Static_Access_Body_Stays_Inline()
    {
        // The lambda body `Status.Active` is a static member access (type receiver),
        // so no link chops and the lambda stays inline.
        const string source
            = """
            class C
            {
                void M()
                {
                    list.Where(x => Status.Active);
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "x => Status.Active",
                formatted);
    }

    [Fact]
    public void Qualified_Type_Name_In_Type_Position_Does_Not_Chop()
    {
        // A namespace-qualified name used as a TYPE (`QualifiedNameSyntax`) is not a
        // member-access expression and must never chop — even with 2+ dots.
        const string source
            = """
            class C
            {
                System.Collections.Generic.List<int> M(System.Collections.Generic.List<int> items)
                {
                    return items;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "System.Collections.Generic.List<int> M(",
                formatted);

        Assert
            .DoesNotContain(
                ".Collections\n",
                formatted);

        Assert
            .DoesNotContain(
                ".Generic\n",
                formatted);
    }

    [Fact]
    public void Qualified_Type_Object_Creation_Splits_Type_Name_Dots_When_Chain_Wraps()
    {
        // When a `new Qualified.Type()` chain wraps, the dots inside the qualified
        // TYPE name `Text.StringBuilder` split with the chain: `new Text` is the
        // receiver and `.StringBuilder()` outdents onto its own line beside
        // `.ToString()`, so every dot of the wrapped chain is uniform.
        const string source
            = """
            class C
            {
                string M()
                {
                    var s = new Text.StringBuilder().ToString();
                    return s;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "new Text\n",
                formatted);

        Assert
            .Contains(
                ".StringBuilder()\n",
                formatted);

        Assert
            .Contains(
                ".ToString();",
                formatted);

        Assert
            .DoesNotContain(
                "new Text.StringBuilder()",
                formatted);
    }

    [Fact]
    public void Return_Of_Simple_Expression_Stays_Inline()
    {
        const string source
            = """
            class C
            {
                int M()
                {
                    return 0;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "        return 0;",
                formatted);
    }

    [Fact]
    public void Return_Of_Single_Operator_Binary_Stays_Inline()
    {
        // Plan 4 Task 24h: a single-operator binary does not wrap.
        const string source
            = """
            class C
            {
                int M(int x, int y)
                {
                    return x + y;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "        return x + y;",
                formatted);
    }

    [Fact]
    public void Return_Of_Single_Operator_Binary_With_Operand_Comment_Wraps()
    {
        // #280: a single-operator binary normally stays inline, but an
        // operand-attached same-line comment cannot survive the flat
        // NormalizeWhitespace path — the file was round-trip-refused. Such a
        // binary must take the wrapped path, which splices the comment.
        const string source
            = """
            class C
            {
                int M(int x, int y)
                {
                    return x // first
                        + y;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "x // first",
                formatted);

        Assert
            .Contains(
                "+ y",
                formatted);
    }

    [Fact]
    public void Simple_Lambda_Argument_Keeps_Call_Inline()
    {
        // Plan 4 Task 24f gap 6: a call whose only argument is a simple (non-chain)
        // lambda does not chop its argument list.
        const string source
            = """
            class C
            {
                void M(System.Collections.Generic.List<int> items)
                {
                    var r = items.Where(item => item > 0).ToList();
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                ".Where(item => item > 0)",
                formatted);
    }

    [Fact]
    public void Single_Instance_Member_Access_Chops()
    {
        // Per-link rule: `d` is an instance receiver, so the single `.Value` link chops.
        const string source
            = """
            class C
            {
                int M(D d) => d.Value;
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .DoesNotContain(
                "=> d.Value;",
                formatted);

        Assert
            .Contains(
                "=> d\n",
                formatted);

        Assert
            .Contains(
                ".Value;",
                formatted);
    }

    [Fact]
    public void Single_Invocation_Stays_Inline()
    {
        const string source
            = """
            class C
            {
                void M()
                {
                    Foo();
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "        Foo();",
                formatted);
    }

    [Fact]
    public void Single_Operator_Binary_In_Expression_Body_Stays_Inline()
    {
        // Plan 4 Task 24h: a single-operator binary does not wrap.
        const string source
            = """
            class C
            {
                int M(int x, int y) => x + y;
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "=> x + y;",
                formatted);
    }

    [Fact]
    public void Single_Static_Member_Access_Stays_Inline()
    {
        // Per-link rule: `D` is a type receiver, so the `.Value` link stays inline.
        const string source
            = """
            class C
            {
                int M() => D.Value;
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "=> D.Value;",
                formatted);
    }

    [Fact]
    public void Three_Dot_Member_Access_Chain_In_Return_Breaks_Every_Accessor()
    {
        // The user's real-corpus case: `return expected.ww.ww.ww;` must chop with
        // the receiver on the `return` line and each `.ww` on its own line.
        const string source
            = """
            class C
            {
                E M(E expected)
                {
                    return expected.ww.ww.ww;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "        return expected\n",
                formatted);

        Assert
            .Contains(
                "            .ww\n",
                formatted);

        Assert
            .Contains(
                "            .ww;",
                formatted);
    }

    [Fact]
    public void Three_Link_Invocation_Chain_Breaks_With_Dot_At_Line_Start()
    {
        const string source
            = """
            class C
            {
                void M()
                {
                    var r = users.Where().Select().ToList();
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                ".Where()\n",
                formatted);

        Assert
            .Contains(
                ".Select()\n",
                formatted);

        Assert
            .Contains(
                ".ToList();",
                formatted);
    }

    [Fact]
    public void Two_Dot_Member_Access_Chain_Breaks_With_Dot_At_Line_Start()
    {
        // A bare property chain of two `.` operators chops just like an invocation
        // chain — receiver on its line, each `.accessor` on a continuation line.
        const string source
            = """
            class C
            {
                int M(D d) => d.Inner.Value;
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "=> d\n",
                formatted);

        Assert
            .Contains(
                ".Inner\n",
                formatted);

        Assert
            .Contains(
                ".Value;",
                formatted);
    }

    [Fact]
    public void Two_Link_Invocation_Chain_Breaks_With_Dot_At_Line_Start()
    {
        const string source
            = """
            class C
            {
                void M()
                {
                    var r = users.Where().ToList();
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "users\n",
                formatted);

        Assert
            .Contains(
                ".Where()\n",
                formatted);

        Assert
            .Contains(
                ".ToList();",
                formatted);
    }

    [Fact]
    public void Two_Operator_Binary_In_Expression_Body_Keeps_First_Operand_Inline()
    {
        // A 2+-operator binary wraps: the first operand stays on the `=>` line.
        const string source
            = """
            class C
            {
                int M(int x, int y, int z) => x + y + z;
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "=> x\n",
                formatted);

        Assert
            .Contains(
                "            + y\n",
                formatted);

        Assert
            .Contains(
                "            + z;",
                formatted);
    }
}
