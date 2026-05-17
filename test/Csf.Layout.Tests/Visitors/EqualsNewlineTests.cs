using Csf.Layout;
using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// Plan 4 / Task 24c — the <c>=</c>-newline rule. When the <c>=</c> of an
/// assignment/initializer wraps it renders <c>target</c> on its line and <c>= value;</c>
/// one indent level deeper. The three human-verified cases:
/// <list type="bullet">
/// <item>a declaration with an initializer (field, <c>const</c>, local) ALWAYS wraps;</item>
/// <item>an assignment statement wraps ONLY when its right-hand side is multi-line —
/// a simple right-hand side stays inline;</item>
/// <item>a <c>Member = value</c> entry inside <c>{ }</c> initializer braces NEVER wraps.</item>
/// </list>
/// </summary>
public sealed class EqualsNewlineTests
{
    private static string Format(string source)
        => new DocRenderer().Render(CSharpDocBuilder.BuildFromSource(source));

    [Fact]
    public void Field_Declaration_With_Initializer_Wraps_Equals()
    {
        const string source = """
            class C
            {
                private int _x = 9;
            }
            """;
        string formatted = Format(source);
        Assert.Contains("    private int _x\n", formatted);
        Assert.Contains("        = 9;", formatted);
    }

    [Fact]
    public void Const_Field_Declaration_Wraps_Equals()
    {
        const string source = """
            class C
            {
                private const int Pi = 3;
            }
            """;
        string formatted = Format(source);
        Assert.Contains("    private const int Pi\n", formatted);
        Assert.Contains("        = 3;", formatted);
    }

    [Fact]
    public void Local_Declaration_With_Initializer_Wraps_Equals()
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
        string formatted = Format(source);
        Assert.Contains("        var single\n", formatted);
        Assert.Contains("            = 9;", formatted);
    }

    [Fact]
    public void Const_Local_Declaration_Wraps_Equals()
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
        string formatted = Format(source);
        Assert.Contains("        const int X\n", formatted);
        Assert.Contains("            = 1;", formatted);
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
        string formatted = Format(source);
        Assert.Contains("        _count = 0;", formatted);
        Assert.Contains("        _count = x;", formatted);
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
        string formatted = Format(source);
        Assert.Contains("_count = value;", formatted);
    }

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
        string formatted = Format(source);
        Assert.Contains("        _count\n", formatted);
        Assert.Contains("        = builder", formatted);
        Assert.Contains(".A()", formatted);
        Assert.Contains(".B();", formatted);
    }

    [Fact]
    public void Assignment_Statement_With_Binary_Rhs_Wraps_Equals()
    {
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
        string formatted = Format(source);
        // Plan 4 Task 24f gap 1: the binary's first operand stays on the `=` line.
        Assert.Contains("        _count\n", formatted);
        Assert.Contains("            = a\n", formatted);
        Assert.Contains("            + b;", formatted);
    }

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
        string formatted = Format(source);
        Assert.Contains("        _x = x;", formatted);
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
        string formatted = Format(source);
        Assert.Contains("X = 5", formatted);
        Assert.Contains("Y = 6", formatted);
        Assert.DoesNotContain("X\n", formatted);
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
        string formatted = Format(source);
        Assert.Contains("X = 5", formatted);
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
        string formatted = Format(source);
        Assert.Contains("            b)\n            = pair;", formatted);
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
        string formatted = Format(source);
        Assert.Contains("\n            = pair;", formatted);
    }
}
