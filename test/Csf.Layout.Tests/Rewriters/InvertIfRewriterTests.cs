using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class InvertIfRewriterTests
{
    [Fact]
    public void Does_Not_Invert_When_Lifting_Collides_With_A_Sibling_Block_Local()
    {
        // The trailing if-body declares `missing`, but a preceding foreach block
        // also declares `missing`. Lifting the if-body to method scope would make
        // the foreach's `missing` an illegal inner-scope shadow (CS0136), so the
        // if must stay nested. Regression for Spectre.Console SegmentShape.Apply.
        const string source
            = """
            using System.Collections.Generic;
            class C
            {
                void M(List<int> items, int height)
                {
                    foreach (var item in items)
                    {
                        var missing = item - 1;
                        System.Console.WriteLine(missing);
                    }

                    if (items.Count < height)
                    {
                        var missing = height - items.Count;
                        System.Console.WriteLine(missing);
                    }
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "if (items.Count < height)",
                output);

        Assert
            .DoesNotContain(
                "if (!",
                output);
    }

    private static string Rewrite(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        return new InvertIfRewriter(
            semanticModel)
            .Visit(
                syntaxTree.GetRoot())
            .ToFullString();
    }

    [Fact]
    public void Inverts_If_Whose_Body_Is_The_Whole_Method_Remainder()
    {
        const string source
            = """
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

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "if (!ok)",
                output);

        Assert
            .Contains(
                "return;",
                output);
    }

    [Fact]
    public void Leaves_If_With_Else_Alone()
    {
        const string source
            = """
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

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "if (ok)",
                output);

        Assert
            .DoesNotContain(
                "if (!ok)",
                output);
    }

    [Fact]
    public void Leaves_If_With_Following_Statements_Alone()
    {
        const string source
            = """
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

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "if (ok)",
                output);
    }

    [Fact]
    public void Leaves_Non_Void_Method_If_Alone()
    {
        const string source
            = """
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

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "if (ok)",
                output);
    }

    [Fact]
    public void Leaves_Side_Effecting_Condition_Alone()
    {
        const string source
            = """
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

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "if (Check())",
                output);

        Assert
            .DoesNotContain(
                "if (!",
                output);
    }
}
