using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// Plan 4 / Task 24h — the single unified wrapping rule. An expression wraps iff it is a
/// "chain of 2+ links": a binary with 2+ operators, a member-access/invocation chain with
/// 2+ dot-links, a conditional, a switch expression, or a lambda whose body wraps.
/// Anything with one link or fewer stays inline. These tests pin the corrections to the
/// two earlier over-eager approximations (24b over-wrapped single-operator binaries; 24c
/// always-wrapped declaration <c>=</c>).
/// </summary>
public sealed class UnifiedWrappingTests
{
    [Fact]
    public void Const_Field_Declaration_Breaks_Equals()
    {
        const string source
            = """
            class C
            {
                private const int Pi = 3;
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "    private const int Pi\n        = 3;",
                formatted);
    }

    [Fact]
    public void Curried_Lambda_Stays_Inline()
    {
        const string source
            = """
            class C
            {
                void M()
                {
                    list.Select(x => y => x + y);
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "x => y => x + y",
                formatted);
    }

    [Fact]
    public void Field_Declaration_With_Single_Operator_Binary_Initializer_Breaks_Equals()
    {
        const string source
            = """
            class C
            {
                private int _sum = X + Y;
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "    private int _sum\n        = X + Y;",
                formatted);
    }

    [Fact]
    public void Lambda_With_A_Call_Body_Starts_It_On_The_Arrow_Line()
    {
        // The body follows the arrow and lays out as it would anywhere: a one-link call on a
        // value receiver chops (spec § 4).
        const string source
            = """
            class C
            {
                void M()
                {
                    list.Select(item => item.ToString());
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "item => item\n",
                formatted);

        Assert
            .Contains(
                ".ToString())",
                formatted);
    }

    [Fact]
    public void Lambda_With_Static_Access_Body_Stays_Inline()
    {
        // The lambda body `Status.Active` is a static member access (type receiver),
        // so no link chops and the lambda stays inline.
        const string source
            = """
            class C
            {
                void M()
                {
                    list.Select(item => Status.Active);
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "item => Status.Active",
                formatted);
    }

    [Fact]
    public void Lambda_With_Two_Call_Chain_Body_Wraps_After_Arrow()
    {
        const string source
            = """
            class C
            {
                void M()
                {
                    list.Select(item => item.First().Last());
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "item =>",
                formatted);

        Assert
            .DoesNotContain(
                "item => item.First()",
                formatted);

        Assert
            .Contains(
                ".Last()",
                formatted);
    }

    [Fact]
    public void Local_Declaration_With_Chain_Initializer_Wraps_Equals()
    {
        const string source
            = """
            class C
            {
                void M()
                {
                    var result = users.Where().ToList();
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "        var result\n",
                formatted);

        Assert
            .Contains(
                "            = users\n",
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
    public void Local_Declaration_With_Simple_Initializer_Breaks_Equals()
    {
        const string source
            = """
            class C
            {
                void M()
                {
                    var single = 9;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "        var single\n            = 9;",
                formatted);
    }

    [Fact]
    public void Local_Declaration_With_Two_Operator_Binary_Initializer_Wraps_Equals()
    {
        const string source
            = """
            class C
            {
                void M(int x, int y, int z)
                {
                    var sum = x + y + z;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "        var sum\n",
                formatted);

        Assert
            .Contains(
                "            = x\n",
                formatted);

        Assert
            .Contains(
                "                + y\n",
                formatted);

        Assert
            .Contains(
                "                + z;",
                formatted);
    }

    [Fact]
    public void Single_Instance_Member_Access_Initializer_Chops()
    {
        // Per-link rule: `sample` is an instance receiver, so the `._count` link chops.
        const string source
            = """
            class C
            {
                int M(Sample sample)
                {
                    var count = sample._count;
                    return count;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "sample\n",
                formatted);

        Assert
            .Contains(
                "._count;",
                formatted);

        Assert
            .DoesNotContain(
                "sample._count",
                formatted);
    }

    [Fact]
    public void Single_Link_Object_Creation_Member_Access_Chops()
    {
        // `new Inner().Value` — the `.Value` link's receiver is the `new Inner()`
        // value, so the link chops.
        const string source
            = """
            class C
            {
                int M() => new Inner().Value;
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "new Inner()\n",
                formatted);

        Assert
            .Contains(
                ".Value;",
                formatted);

        Assert
            .DoesNotContain(
                "new Inner().Value",
                formatted);
    }

    [Fact]
    public void Single_Operator_Binary_In_Expression_Body_Stays_Inline()
    {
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
    public void Single_Operator_Binary_Return_Stays_Inline()
    {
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
    public void Single_Static_Member_Access_Initializer_Breaks_Equals_But_Rhs_Inline()
    {
        // Per-link rule: `Sample` is a type receiver, so the `._count` link stays inline;
        // the declaration's `=` still breaks onto its own continuation line.
        const string source
            = """
            class C
            {
                int M()
                {
                    var count = Sample._count;
                    return count;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "        var count\n            = Sample._count;",
                formatted);
    }

    [Fact]
    public void Switch_Expression_Arm_With_Chain_Result_Breaks_From_The_Arrow_Line()
    {
        const string source
            = """
            class C
            {
                string M(int x) => x switch
                {
                    0 => x.First().Last(),
                    _ => "",
                };
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "    0 => x\n",
                formatted);

        Assert
            .Contains(
                ".First()\n",
                formatted);

        Assert
            .Contains(
                ".Last(),",
                formatted);

        Assert
            .Contains(
                "    _ => \"\",",
                formatted);
    }

    [Fact]
    public void Switch_Expression_Arm_With_Simple_Result_Renders_Inline()
    {
        const string source
            = """
            class C
            {
                int M(int x) => x switch
                {
                    0 => 100,
                    _ => 0,
                };
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "    0 => 100,",
                formatted);

        Assert
            .Contains(
                "    _ => 0,",
                formatted);
    }

    [Fact]
    public void Two_Operator_Binary_Return_Wraps_With_Operator_At_Line_Start()
    {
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

    private static string Format(
        string source)
        => new DocRenderer()
            .Render(
                CSharpDocBuilder
                    .BuildFromSource(
                        source));
}
