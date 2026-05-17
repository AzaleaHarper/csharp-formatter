using Csf.Layout;
using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// Plan 4 / Task 9. Covers the statement kinds that previously hit
/// <c>BlockVisitor.BuildStatementBody</c>'s default-arm throw:
/// <c>checked</c>/<c>unchecked</c> blocks, <c>goto</c> (including <c>goto case</c>/
/// <c>goto default</c>), labeled statements, and the empty statement. Each fact
/// formats a snippet and asserts the uncommon statement renders.
/// </summary>
public sealed class UncommonStatementTests
{
    [Fact]
    public void Formats_Checked_Statement()
    {
        const string source = """
            class C
            {
                void F()
                {
                    checked
                    {
                        int x = int.MaxValue;
                    }
                }
            }
            """;
        string formatted = new DocRenderer().Render(CSharpDocBuilder.BuildFromSource(source));
        Assert.Contains("checked\n", formatted);
        Assert.Contains("int x\n", formatted);
        Assert.Contains("= int.MaxValue;", formatted);
    }

    [Fact]
    public void Formats_Unchecked_Statement()
    {
        const string source = """
            class C
            {
                void F()
                {
                    unchecked
                    {
                        int x = int.MaxValue + 1;
                    }
                }
            }
            """;
        string formatted = new DocRenderer().Render(CSharpDocBuilder.BuildFromSource(source));
        Assert.Contains("unchecked\n", formatted);
    }

    [Fact]
    public void Formats_Goto_Case()
    {
        const string source = """
            class C
            {
                void F(int n)
                {
                    switch (n)
                    {
                        case 1:
                            goto case 2;
                        case 2:
                            break;
                    }
                }
            }
            """;
        string formatted = new DocRenderer().Render(CSharpDocBuilder.BuildFromSource(source));
        Assert.Contains("goto case 2;", formatted);
    }

    [Fact]
    public void Formats_Labeled_Statement()
    {
        const string source = """
            class C
            {
                void F()
                {
                    Retry:
                    System.Console.WriteLine();
                    goto Retry;
                }
            }
            """;
        string formatted = new DocRenderer().Render(CSharpDocBuilder.BuildFromSource(source));
        Assert.Contains("Retry:", formatted);
        Assert.Contains("goto Retry;", formatted);
    }

    [Fact]
    public void Renders_Empty_Statement_As_Literal_Semicolon()
    {
        // A bare `;` is an EmptyStatementSyntax node; NormalizeWhitespace does not
        // collapse it, so the visitor must emit a literal `;` to preserve the tree.
        const string source = """
            class C
            {
                void F()
                {
                    ;
                    System.Console.WriteLine();
                }
            }
            """;
        string formatted = new DocRenderer().Render(CSharpDocBuilder.BuildFromSource(source));
        Assert.Contains(";\n", formatted.Replace("WriteLine();", "WriteLine()"));
        Assert.Contains("System.Console.WriteLine();", formatted);
    }
}
