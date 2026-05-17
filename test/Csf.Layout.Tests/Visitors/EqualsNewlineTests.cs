using Csf.Layout;
using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// Plan 4 / Task 24h — the unified <c>=</c>-newline rule. When the <c>=</c> of a
/// declaration or an assignment wraps it renders <c>target</c> on its line and
/// <c>= value;</c> one indent level deeper. The <c>=</c> wraps iff its right-hand side
/// wraps under the unified rule — there is no "declarations always wrap" special case:
/// <list type="bullet">
/// <item>a declaration / assignment with a simple right-hand side (literal, identifier,
/// single member access, single-operator binary) stays fully inline;</item>
/// <item>a declaration / assignment whose right-hand side wraps (a 2+-link chain, a
/// 2+-operator binary) wraps the <c>=</c> onto its own continuation line;</item>
/// <item>a deconstruction declaration always wraps (its left-hand side declares vars);</item>
/// <item>a <c>Member = value</c> entry inside <c>{ }</c> initializer braces NEVER wraps.</item>
/// </list>
/// </summary>
public sealed class EqualsNewlineTests
{
    [Fact]
    public void Assignment_In_Constructor_Body_With_Simple_Rhs_Stays_Inline()
    {
        const string source = """
            class C
            {
                int _x;
                C(int x)
                {
                    _x = x;
                }
            }
            """;

        var formatted = Format(
            source);

        Assert.Contains(
            "        _x = x;",
            formatted);
    }

    private static string Format(
        string source)
        => new DocRenderer()
            .Render(
                CSharpDocBuilder.BuildFromSource(
                source));

    [Fact]
    public void Assignment_Statement_With_Chained_Rhs_Wraps_Equals()
    {
        const string source = """
            class C
            {
                int _count;
                void M(B builder)
                {
                    _count = builder.A().B();
                }
            }
            """;

        var formatted = Format(
            source);

        Assert.Contains(
            "        _count\n",
            formatted);

        Assert.Contains(
            "        = builder",
            formatted);

        Assert.Contains(
            ".A()",
            formatted);

        Assert.Contains(
            ".B();",
            formatted);
    }

    [Fact]
    public void Assignment_Statement_With_Simple_Rhs_Stays_Inline()
    {
        const string source = """
            class C
            {
                int _count;
                void M(int x)
                {
                    _count = 0;
                    _count = x;
                }
            }
            """;

        var formatted = Format(
            source);

        Assert.Contains(
            "        _count = 0;",
            formatted);

        Assert.Contains(
            "        _count = x;",
            formatted);
    }

    [Fact]
    public void Assignment_Statement_With_Single_Operator_Binary_Rhs_Stays_Inline()
    {
        // Plan 4 Task 24h: a single-operator binary does not wrap, so the `=` is inline.
        const string source = """
            class C
            {
                int _count;
                void M(int a, int b)
                {
                    _count = a + b;
                }
            }
            """;

        var formatted = Format(
            source);

        Assert.Contains(
            "        _count = a + b;",
            formatted);
    }

    [Fact]
    public void Assignment_Statement_With_Two_Operator_Binary_Rhs_Wraps_Equals()
    {
        const string source = """
            class C
            {
                int _count;
                void M(int a, int b, int c)
                {
                    _count = a + b + c;
                }
            }
            """;

        var formatted = Format(
            source);

        // The binary's first operand stays on the `=` line; the later operators wrap.
        Assert.Contains(
            "        _count\n",
            formatted);

        Assert.Contains(
            "            = a\n",
            formatted);

        Assert.Contains(
            "            + b\n",
            formatted);

        Assert.Contains(
            "            + c;",
            formatted);
    }

    [Fact]
    public void Const_Field_Declaration_With_Simple_Initializer_Stays_Inline()
    {
        const string source = """
            class C
            {
                private const int Pi = 3;
            }
            """;

        var formatted = Format(
            source);

        Assert.Contains(
            "    private const int Pi = 3;",
            formatted);
    }

    [Fact]
    public void Const_Local_Declaration_With_Simple_Initializer_Stays_Inline()
    {
        const string source = """
            class C
            {
                void M()
                {
                    const int X = 1;
                }
            }
            """;

        var formatted = Format(
            source);

        Assert.Contains(
            "        const int X = 1;",
            formatted);
    }

    [Fact]
    public void Field_Declaration_With_Simple_Initializer_Stays_Inline()
    {
        // Plan 4 Task 24h: a literal right-hand side does not wrap, so the `=` stays
        // inline — there is no "declarations always wrap" special case.
        const string source = """
            class C
            {
                private int _x = 9;
            }
            """;

        var formatted = Format(
            source);

        Assert.Contains(
            "    private int _x = 9;",
            formatted);
    }

    [Fact]
    public void Local_Declaration_With_Simple_Initializer_Stays_Inline()
    {
        const string source = """
            class C
            {
                void M()
                {
                    var single = 9;
                }
            }
            """;

        var formatted = Format(
            source);

        Assert.Contains(
            "        var single = 9;",
            formatted);
    }

    [Fact]
    public void Object_Initializer_Member_Equals_Stays_Inline()
    {
        const string source = """
            class C
            {
                void M()
                {
                    var p = new P { X = 5, Y = 6 };
                }
            }
            """;

        var formatted = Format(
            source);

        Assert.Contains(
            "X = 5",
            formatted);

        Assert.Contains(
            "Y = 6",
            formatted);

        Assert.DoesNotContain(
            "X\n",
            formatted);
    }

    [Fact]
    public void Property_Set_Assignment_With_Value_Stays_Inline()
    {
        const string source = """
            class C
            {
                int _count;
                int Count
                {
                    set { _count = value; }
                }
            }
            """;

        var formatted = Format(
            source);

        Assert.Contains(
            "_count = value;",
            formatted);
    }

    [Fact]
    public void Tuple_Of_Declarations_Wraps_Equals()
    {
        // Plan 4 Task 24g gap 4: `(var a, var b) = pair;` also declares variables.
        const string source = """
            class C
            {
                void M((int, int) pair)
                {
                    (var a, var b) = pair;
                }
            }
            """;

        var formatted = Format(
            source);

        Assert.Contains(
            "\n            = pair;",
            formatted);
    }

    [Fact]
    public void Var_Deconstruction_Declaration_Wraps_Equals()
    {
        // Plan 4 Task 24g gap 4: `var (a, b) = pair;` declares variables, so the `=`
        // wraps onto its own continuation line like any declaration-with-initializer.
        const string source = """
            class C
            {
                void M((int, int) pair)
                {
                    var (a, b) = pair;
                }
            }
            """;

        var formatted = Format(
            source);

        Assert.Contains(
            "            b)\n            = pair;",
            formatted);
    }

    [Fact]
    public void With_Initializer_Member_Equals_Stays_Inline()
    {
        const string source = """
            record R(int X)
            {
                void M(R r)
                {
                    var other = r with { X = 5 };
                }
            }
            """;

        var formatted = Format(
            source);

        Assert.Contains(
            "X = 5",
            formatted);
    }
}
