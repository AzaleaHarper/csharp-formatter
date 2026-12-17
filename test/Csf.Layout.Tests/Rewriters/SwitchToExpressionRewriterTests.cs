using System.Collections.Frozen;
using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class SwitchToExpressionRewriterTests
{
    [Fact]
    public void Carries_When_Guards_Onto_Arms()
    {
        const string source
            = """
            class C
            {
                string F(int n)
                {
                    switch (n)
                    {
                        case int x when x > 0: return "pos";
                        default: return "other";
                    }
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "=>",
                output);

        Assert
            .Contains(
                "when",
                output);
    }

    [Fact]
    public void Leaves_Assignment_Switch_With_Different_Lvalues_Alone()
    {
        const string source
            = """
            class C
            {
                int F(int n)
                {
                    int a = 0;
                    int b = 0;
                    switch (n)
                    {
                        case 1: a = 10; break;
                        default: b = 20; break;
                    }
                    return a + b;
                }
            }
            """;

        Assert
            .DoesNotContain(
                "=>",
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_Closed_Hierarchy_Switch_Without_Default_Alone()
    {
        // A null state falls through the statement but would throw from a switch expression.
        const string source
            = """
            closed record class GateState;
            sealed record Open : GateState;
            sealed record Shut : GateState;
            class C
            {
                string F(GateState state)
                {
                    switch (state)
                    {
                        case Open: return "open";
                        case Shut: return "shut";
                    }
                    return "none";
                }
            }
            """;

        Assert
            .Equal(
                source,
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_Labeled_Break_Of_The_Switch_Itself_Alone()
    {
        const string source
            = """
            class C
            {
                string F(int n)
                {
                    string r;
                    s: switch (n)
                    {
                        case 1: r = "a"; break s;
                        default: r = "c"; break;
                    }
                    return r;
                }
            }
            """;

        Assert
            .Equal(
                source,
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_Labeled_Break_Out_Of_A_Loop_Alone()
    {
        const string source
            = """
            class C
            {
                void F(int[] xs)
                {
                    outer: foreach (var x in xs)
                    {
                        string r;
                        switch (x)
                        {
                            case 1: r = "a"; break;
                            case 2: r = "b"; break outer;
                            default: r = "c"; break;
                        }
                        System.Console.WriteLine(r);
                    }
                }
            }
            """;

        Assert
            .Equal(
                source,
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_Non_Exhaustive_Switch_Without_Default_Alone()
    {
        const string source
            = """
            class C
            {
                string F(int n)
                {
                    switch (n)
                    {
                        case 1: return "one";
                        case 2: return "two";
                    }
                    return "none";
                }
            }
            """;

        Assert
            .DoesNotContain(
                "=>",
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_Section_With_Multiple_Case_Labels_Alone()
    {
        const string source
            = """
            class C
            {
                string F(int n)
                {
                    switch (n)
                    {
                        case 1:
                        case 2: return "low";
                        default: return "high";
                    }
                }
            }
            """;

        // Multi-label sections are not a 1:1 arm; conservatively skip.
        Assert
            .DoesNotContain(
                "=>",
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_Switch_With_Goto_Case_Alone()
    {
        const string source
            = """
            class C
            {
                string F(int n)
                {
                    switch (n)
                    {
                        case 1: goto case 2;
                        case 2: return "two";
                        default: return "many";
                    }
                }
            }
            """;

        Assert
            .DoesNotContain(
                "=>",
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_Switch_With_Multi_Statement_Body_Alone()
    {
        const string source
            = """
            class C
            {
                void F(int n)
                {
                    switch (n)
                    {
                        case 1:
                            G();
                            H();
                            break;
                    }
                }
                void G() { }
                void H() { }
            }
            """;

        Assert
            .DoesNotContain(
                "=>",
                Rewrite(
                    source));
    }

    [Fact]
    public void Rewrites_Exhaustive_Enum_Switch_Without_Default()
    {
        const string source
            = """
            enum Color { Red, Green, Blue }
            class C
            {
                string F(Color c)
                {
                    switch (c)
                    {
                        case Color.Red: return "r";
                        case Color.Green: return "g";
                        case Color.Blue: return "b";
                    }
                    return "x";
                }
            }
            """;

        Assert
            .Contains(
                "=>",
                Rewrite(
                    source));
    }

    [Fact]
    public void Rewrites_Return_Only_Switch_To_Expression()
    {
        const string source
            = """
            class C
            {
                string F(int n)
                {
                    switch (n)
                    {
                        case 1: return "one";
                        case 2: return "two";
                        default: return "many";
                    }
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "switch",
                output);

        Assert
            .Contains(
                "=>",
                output);

        // Structural assertions: the case-statement became a switch-expression
        // return, so `case` labels are gone. Inter-token spacing is the renderer's
        // job (SwitchExpressionVisitor), not the rewriter's, so we don't assert it.
        Assert
            .Contains(
                "return",
                output);

        Assert
            .DoesNotContain(
                "case",
                output);
    }

    [Fact]
    public void Rewrites_Same_Lvalue_Assignment_Switch_To_Expression()
    {
        const string source
            = """
            class C
            {
                int F(int n)
                {
                    int result;
                    switch (n)
                    {
                        case 1: result = 10; break;
                        case 2: result = 20; break;
                        default: result = 0; break;
                    }
                    return result;
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "switch",
                output);

        Assert
            .Contains(
                "=>",
                output);

        // Structural: the assignment-switch became `result = <switch expr>`, so the
        // `case`/`break` labels are gone. Spacing is re-applied by the renderer.
        Assert
            .Contains(
                "result",
                output);

        Assert
            .DoesNotContain(
                "case",
                output);

        Assert
            .DoesNotContain(
                "break",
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

        return new SwitchToExpressionRewriter(
            semanticModel)
            .Visit(
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }

    [Fact]
    public void Switch_Statement_Converts_When_Switch_Expression_Allowed()
    {
        // Confirm the gate is opt-in (allowed = true, the default); existing
        // behaviour is preserved — the switch statement IS converted.
        const string source
            = """
            class C
            {
                string F(int n)
                {
                    switch (n)
                    {
                        case 1: return "one";
                        default: return "many";
                    }
                }
            }
            """;

        var rewrittenRoot
            = RewriteWithGate(
                source: source,
                switchExpressionAllowed: true);

        // The switch expression IS produced — `=>` appears in the output.
        Assert
            .Contains(
                "=>",
                rewrittenRoot);
    }

    [Fact]
    public void Switch_Statement_Kept_As_Statement_When_Switch_Expression_Disallowed()
    {
        // Switch expressions are a C# 8 feature (CS8400 / CS8370 below it). When the
        // file's project is below C# 8 the rewriter must be omitted from the pipeline
        // and the switch statement must survive unchanged.
        const string source
            = """
            class C
            {
                string F(int n)
                {
                    switch (n)
                    {
                        case 1: return "one";
                        default: return "many";
                    }
                }
            }
            """;

        var rewrittenRoot
            = RewriteWithGate(
                source: source,
                switchExpressionAllowed: false);

        // The switch statement must remain — no `=>` arm syntax.
        Assert
            .DoesNotContain(
                "=>",
                rewrittenRoot);

        // The `case` labels still present, confirming no conversion happened.
        Assert
            .Contains(
                "case 1:",
                rewrittenRoot);
    }

    private static string RewriteWithGate(
        string source,
        bool switchExpressionAllowed)
    {
        var compilationUnitSyntax
            = (CompilationUnitSyntax)CSharpSyntaxTree
                .ParseText(
                    source)
                .GetRoot();

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    compilationUnitSyntax
                        .SyntaxTree);

        return CSharpDocBuilder
            .Rewrite(
                compilationUnit: compilationUnitSyntax,
                disabledRuleIds: FrozenSet<string>.Empty,
                finalModel: out _,
                model: semanticModel,
                switchExpressionAllowed: switchExpressionAllowed,
                warnings: out _)
            .ToFullString();
    }
}
