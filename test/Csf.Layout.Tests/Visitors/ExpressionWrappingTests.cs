using Csf.Layout;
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
    private static string Format(string source)
        => new DocRenderer().Render(CSharpDocBuilder.BuildFromSource(source));

    [Fact]
    public void Binary_Expression_Always_Wraps_One_Operand_Per_Line()
    {
        const string source = """
            class C
            {
                int M(int x, int y, int z)
                {
                    return x + y + z;
                }
            }
            """;
        string formatted = Format(source);
        Assert.Contains("return\n", formatted);
        Assert.Contains("            x\n", formatted);
        Assert.Contains("          + y\n", formatted);
        Assert.Contains("          + z;", formatted);
    }

    [Fact]
    public void Binary_Expression_In_Expression_Body_Wraps()
    {
        const string source = """
            class C
            {
                int M(int x, int y) => x + y;
            }
            """;
        string formatted = Format(source);
        Assert.Contains("=>\n", formatted);
        Assert.Contains("            x\n", formatted);
        Assert.Contains("          + y;", formatted);
    }

    [Fact]
    public void Single_Member_Access_Stays_Inline()
    {
        const string source = """
            class C
            {
                int M(D d) => d.Value;
            }
            """;
        string formatted = Format(source);
        Assert.Contains("=> d.Value;", formatted);
    }

    [Fact]
    public void Single_Invocation_Stays_Inline()
    {
        const string source = """
            class C
            {
                void M()
                {
                    Foo();
                }
            }
            """;
        string formatted = Format(source);
        Assert.Contains("        Foo();", formatted);
    }

    [Fact]
    public void Two_Link_Invocation_Chain_Breaks_With_Dot_At_Line_Start()
    {
        const string source = """
            class C
            {
                void M()
                {
                    var r = users.Where().ToList();
                }
            }
            """;
        string formatted = Format(source);
        Assert.Contains("users\n", formatted);
        Assert.Contains(".Where()\n", formatted);
        Assert.Contains(".ToList();", formatted);
    }

    [Fact]
    public void Three_Link_Invocation_Chain_Breaks_With_Dot_At_Line_Start()
    {
        const string source = """
            class C
            {
                void M()
                {
                    var r = users.Where().Select().ToList();
                }
            }
            """;
        string formatted = Format(source);
        Assert.Contains(".Where()\n", formatted);
        Assert.Contains(".Select()\n", formatted);
        Assert.Contains(".ToList();", formatted);
    }

    [Fact]
    public void Non_Chain_Lambda_Body_Stays_Inline_Even_With_Binary_Operator()
    {
        const string source = """
            class C
            {
                void M()
                {
                    list.Select(x => x + 1);
                }
            }
            """;
        string formatted = Format(source);
        Assert.Contains("x => x + 1", formatted);
    }

    [Fact]
    public void Non_Chain_Lambda_With_Single_Access_Body_Stays_Inline()
    {
        const string source = """
            class C
            {
                void M()
                {
                    list.Where(x => x.IsActive);
                }
            }
            """;
        string formatted = Format(source);
        Assert.Contains("x => x.IsActive", formatted);
    }

    [Fact]
    public void Chain_Lambda_Body_Wraps()
    {
        const string source = """
            class C
            {
                void M()
                {
                    list.Select(x => x.First().Last());
                }
            }
            """;
        string formatted = Format(source);
        Assert.Contains("x =>", formatted);
        Assert.DoesNotContain("x => x.First()", formatted);
        Assert.Contains(".Last()", formatted);
    }

    [Fact]
    public void Return_Of_Multiline_Expression_Puts_Return_Alone()
    {
        const string source = """
            class C
            {
                int M(int x, int y)
                {
                    return x + y;
                }
            }
            """;
        string formatted = Format(source);
        Assert.Contains("        return\n", formatted);
        Assert.Contains("            x\n", formatted);
        Assert.Contains("          + y;", formatted);
    }

    [Fact]
    public void Return_Of_Simple_Expression_Stays_Inline()
    {
        const string source = """
            class C
            {
                int M()
                {
                    return 0;
                }
            }
            """;
        string formatted = Format(source);
        Assert.Contains("        return 0;", formatted);
    }
}
