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

    [Theory]
    [InlineData("if (ready)\n    // why\n{\n    Run();\n}")]
    [InlineData("if (ready) // why\n{\n    Run();\n}")]
    [InlineData("if (ready)\n{ // why\n    Run();\n}")]
    [InlineData("if (ready)\n{\n    Run();\n    // why\n}")]
    [InlineData("if (ready)\n{\n    Run();\n} // why")]
    public void Does_Not_Invert_When_The_Header_Or_Braces_Carry_A_Comment(
        string trailingIf)
    {
        // The guard has no place for the comment; CommentConservation refused the whole
        // file when the rewrite dropped it.
        var source
            = $$"""
            class C
            {
                void M(bool ready)
                {
            {{trailingIf}}
                }

                void Run() { }
            }
            """;

        Assert
            .Equal(
                source,
                Rewrite(
                    source));
    }

    [Fact]
    public void Guards_A_Negated_Bool_Condition_Without_Double_Negation()
    {
        const string source
            = """
            class C
            {
                void M(bool ready, bool a, bool b)
                {
                    if (!ready)
                    {
                        Run();
                    }
                }

                void N(bool a, bool b)
                {
                    if (!(a && b))
                    {
                        Run();
                    }
                }

                void Run() { }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "if (ready)",
                output);

        Assert
            .Contains(
                "if (a && b)",
                output);

        Assert
            .DoesNotContain(
                "!!",
                output);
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
    public void Keeps_The_Not_Of_A_User_Defined_Not_Operator()
    {
        // `!flag` uses Flag's own operator, and Flag has no conversion to bool: the guard
        // must negate the whole condition (`!!flag`), as `if (flag)` would not compile.
        const string source
            = """
            struct Flag
            {
                public static bool operator !(Flag flag) => true;
            }

            class C
            {
                void M(Flag flag)
                {
                    if (!flag)
                    {
                        Run();
                    }
                }

                void Run() { }
            }
            """;

        Assert
            .Matches(
                @"if \(!\(?!flag\)?\)",
                Rewrite(
                    source));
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
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }
}
