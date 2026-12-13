using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// The <c>=</c>-newline rule. A declaration or assignment STATEMENT always renders
/// <c>target</c> on its line and <c>= value;</c> one indent level deeper — even a short
/// right-hand side:
/// <list type="bullet">
/// <item>every initialized declaration / assignment statement (including compound
/// operators) breaks the <c>=</c> onto its own continuation line;</item>
/// <item>a list/collection initializer (<c>= [ … ]</c>) keeps <c>=</c> inline and opens the
/// block below;</item>
/// <item>a <c>Member = value</c> entry inside <c>{ }</c> initializer braces NEVER breaks.</item>
/// </list>
/// </summary>
public sealed class EqualsNewlineTests
{
    [Fact]
    public void Assignment_In_Constructor_Body_Breaks_Equals()
    {
        const string source
            = """
            class C
            {
                int _x;
                C(int x)
                {
                    _x = x;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "        _x\n            = x;",
                formatted);
    }

    [Fact]
    public void Assignment_Statement_With_Chained_Rhs_Wraps_Equals()
    {
        const string source
            = """
            class C
            {
                int _count;
                void M(B builder)
                {
                    _count = builder.A().B();
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "        _count\n",
                formatted);

        Assert
            .Contains(
                "        = builder",
                formatted);

        Assert
            .Contains(
                ".A()",
                formatted);

        Assert
            .Contains(
                ".B();",
                formatted);
    }

    [Fact]
    public void Assignment_Statement_With_Simple_Rhs_Breaks_Equals()
    {
        const string source
            = """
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

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "        _count\n            = 0;",
                formatted);

        Assert
            .Contains(
                "        _count\n            = x;",
                formatted);
    }

    [Fact]
    public void Assignment_Statement_With_Single_Operator_Binary_Rhs_Breaks_Equals()
    {
        // The `=` always breaks; the single-operator binary right-hand side itself stays
        // on one line below.
        const string source
            = """
            class C
            {
                int _count;
                void M(int a, int b)
                {
                    _count = a + b;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "        _count\n            = a + b;",
                formatted);
    }

    [Fact]
    public void Assignment_Statement_With_Two_Operator_Binary_Rhs_Wraps_Equals()
    {
        const string source
            = """
            class C
            {
                int _count;
                void M(int a, int b, int c)
                {
                    _count = a + b + c;
                }
            }
            """;

        var formatted
            = Format(
                source);

        // The binary's first operand stays on the `=` line; the later operators wrap.
        Assert
            .Contains(
                "        _count\n",
                formatted);

        Assert
            .Contains(
                "            = a\n",
                formatted);

        Assert
            .Contains(
                "            + b\n",
                formatted);

        Assert
            .Contains(
                "            + c;",
                formatted);
    }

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
    public void Const_Local_Declaration_Breaks_Equals()
    {
        const string source
            = """
            class C
            {
                void M()
                {
                    const int X = 1;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "        const int X\n            = 1;",
                formatted);
    }

    [Fact]
    public void Field_Declaration_Breaks_Equals()
    {
        const string source
            = """
            class C
            {
                private int _x = 9;
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "    private int _x\n        = 9;",
                formatted);
    }

    [Fact]
    public void Local_Declaration_Breaks_Equals()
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
    public void Object_Initializer_Member_Equals_Stays_Inline()
    {
        const string source
            = """
            class C
            {
                void M()
                {
                    var p = new P { X = 5, Y = 6 };
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "X = 5",
                formatted);

        Assert
            .Contains(
                "Y = 6",
                formatted);

        Assert
            .DoesNotContain(
                "X\n",
                formatted);
    }

    [Fact]
    public void Property_Set_Assignment_Breaks_Equals()
    {
        const string source
            = """
            class C
            {
                int _count;
                int Count
                {
                    set { _count = value; }
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "_count\n                = value;",
                formatted);
    }

    [Fact]
    public void Tuple_Of_Declarations_Wraps_Equals()
    {
        // Plan 4 Task 24g gap 4: `(var a, var b) = pair;` also declares variables.
        const string source
            = """
            class C
            {
                void M((int, int) pair)
                {
                    (var a, var b) = pair;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "\n            = pair;",
                formatted);
    }

    [Fact]
    public void Var_Deconstruction_Declaration_Wraps_Equals()
    {
        // Plan 4 Task 24g gap 4: `var (a, b) = pair;` declares variables, so the `=`
        // wraps onto its own continuation line like any declaration-with-initializer.
        const string source
            = """
            class C
            {
                void M((int, int) pair)
                {
                    var (a, b) = pair;
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "            b)\n            = pair;",
                formatted);
    }

    [Fact]
    public void With_Initializer_Member_Equals_Stays_Inline()
    {
        const string source
            = """
            record R(int X)
            {
                void M(R r)
                {
                    var other = r with { X = 5 };
                }
            }
            """;

        var formatted
            = Format(
                source);

        Assert
            .Contains(
                "X = 5",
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
