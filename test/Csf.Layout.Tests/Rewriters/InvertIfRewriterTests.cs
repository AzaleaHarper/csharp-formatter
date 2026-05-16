using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class InvertIfRewriterTests
{
    [Fact]
    public void Inverts_If_Whose_Body_Is_The_Whole_Method_Remainder()
    {
        const string source = """
            class C
            {
                void F(bool ok)
                {
                    if (ok)
                    {
                        G();
                        H();
                    }
                }
                void G() { }
                void H() { }
            }
            """;
        string output = Rewrite(source);
        Assert.Contains("if (!ok)", output);
        Assert.Contains("return;", output);
    }

    [Fact]
    public void Leaves_If_With_Following_Statements_Alone()
    {
        const string source = """
            class C
            {
                void F(bool ok)
                {
                    if (ok) { G(); }
                    H();
                }
                void G() { }
                void H() { }
            }
            """;
        string output = Rewrite(source);
        Assert.Contains("if (ok)", output);
    }

    [Fact]
    public void Leaves_If_With_Else_Alone()
    {
        const string source = """
            class C
            {
                void F(bool ok)
                {
                    if (ok) { G(); }
                    else { H(); }
                }
                void G() { }
                void H() { }
            }
            """;
        string output = Rewrite(source);
        Assert.Contains("if (ok)", output);
        Assert.DoesNotContain("if (!ok)", output);
    }

    [Fact]
    public void Leaves_Side_Effecting_Condition_Alone()
    {
        const string source = """
            class C
            {
                void F()
                {
                    if (Check())
                    {
                        G();
                    }
                }
                bool Check() => true;
                void G() { }
            }
            """;
        string output = Rewrite(source);
        Assert.Contains("if (Check())", output);
        Assert.DoesNotContain("if (!", output);
    }

    [Fact]
    public void Leaves_Non_Void_Method_If_Alone()
    {
        const string source = """
            class C
            {
                int F(bool ok)
                {
                    if (ok)
                    {
                        return 1;
                    }
                    return 0;
                }
            }
            """;
        string output = Rewrite(source);
        Assert.Contains("if (ok)", output);
    }


    private static string Rewrite(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var model = SemanticModelProvider.ForSingleTree(tree);
        return new InvertIfRewriter(model).Visit(tree.GetRoot())!.ToFullString();
    }
}
