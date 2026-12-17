using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class RedundantElseRewriterTests
{
    [Fact]
    public void Composes_With_InvertIf_Idempotently()
    {
        // RedundantElse folds `if (c) { return; } else { X(); }` to
        // `if (c) { return; } X();`. InvertIf runs EARLIER in the pipeline, so it cannot
        // consume any if it produces in the same pass; running both in pipeline order
        // twice must reach a fixed point — guards against an empty-else fold leaving a
        // trailing return-guard that InvertIf would later invert.
        const string source
            = """
            class C
            {
                void F(bool c)
                {
                    if (c)
                    {
                        return;
                    }
                    else
                    {
                        X();
                    }
                }
                void X() { }
            }
            """;

        var once
            = InvertThenRedundantElse(
                source);

        var twice
            = InvertThenRedundantElse(
                once);

        Assert
            .Equal(
                once,
                twice);
    }

    // Runs InvertIf then RedundantElse in their pipeline order (I before R), re-binding a
    // fresh model against the rewritten tree between passes — the same composition the
    // SemanticRewriterPipeline performs.
    private static string InvertThenRedundantElse(
        string source)
    {
        var afterInvert
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var syntaxNode
            = new InvertIfRewriter(
                SemanticModelProvider
                    .ForSingleTree(
                        afterInvert))
                .Visit(
                    afterInvert
                        .GetRoot());

        var beforeRedundantElse
            = syntaxNode
                .SyntaxTree;

        return new RedundantElseRewriter(
            SemanticModelProvider
                .ForSingleTree(
                    beforeRedundantElse))
            .Visit(
                beforeRedundantElse
                    .GetRoot())
            .ToFullString();
    }

    [Fact]
    public void Folds_Both_Branches_Return()
    {
        // if (c) return x; else return y; → the else is redundant: the then always
        // returns, so `return y;` becomes the fall-through after the if.
        const string source
            = """
            class C
            {
                int F(bool c, int x, int y)
                {
                    if (c) return x; else return y;
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "return x;",
                output);

        Assert
            .Contains(
                "return y;",
                output);

        Assert
            .DoesNotContain(
                "else",
                output);
    }

    [Fact]
    public void Folds_Break_Then_Inside_A_Loop()
    {
        // A then that `break`s also never falls through — control-flow analysis reports
        // an unreachable end point — so the else folds. Covers a jump other than return.
        const string source
            = """
            class C
            {
                void F(int[] items)
                {
                    foreach (var item in items)
                    {
                        if (item < 0) break;
                        else Use(item);
                    }
                }
                void Use(int item) { }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .DoesNotContain(
                "else",
                output);

        Assert
            .Contains(
                "break;",
                output);

        Assert
            .Contains(
                "Use(item);",
                output);
    }

    [Fact]
    public void Folds_Else_Block_When_Then_Block_Ends_In_Return()
    {
        // The then-block ends in a return (all paths exit), so the else-block's
        // statements are lifted to follow the if.
        const string source
            = """
            class C
            {
                void F(bool c)
                {
                    if (c)
                    {
                        Log();
                        return;
                    }
                    else
                    {
                        Process();
                    }
                }
                void Log() { }
                void Process() { }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .DoesNotContain(
                "else",
                output);

        Assert
            .Contains(
                "Process();",
                output);
    }

    [Fact]
    public void Folds_Else_With_A_Non_Colliding_Local_Declaration()
    {
        // The else-body declares `z`, but no OTHER statement in the block declares `z`,
        // so lifting it to method scope is legal. Proves the collision check is precise,
        // not an over-conservative "any declaration in the else blocks the fold".
        const string source
            = """
            class C
            {
                int F(bool c)
                {
                    if (c) return 0;
                    else
                    {
                        int z = 1;
                        return z;
                    }
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .DoesNotContain(
                "else",
                output);

        Assert
            .Contains(
                "int z = 1;",
                output);
    }

    [Fact]
    public void Folds_Throw_Then_With_Unbraced_Else()
    {
        // if (!ok) throw ...; else DoWork(); → the then always throws, so the single
        // unbraced else statement `DoWork();` is lifted to follow the if.
        const string source
            = """
            class C
            {
                void F(bool ok)
                {
                    if (!ok) throw new System.Exception(); else DoWork();
                }
                void DoWork() { }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .DoesNotContain(
                "else",
                output);

        Assert
            .Contains(
                "DoWork();",
                output);

        Assert
            .Contains(
                "throw new System.Exception();",
                output);
    }

    [Fact]
    public void Is_Idempotent()
    {
        // Re-running the rewriter over its own output changes nothing — a fixed point.
        const string source
            = """
            class C
            {
                int F(bool c, int x, int y)
                {
                    if (c) return x; else return y;
                }
            }
            """;

        var once
            = Rewrite(
                source);

        var twice
            = Rewrite(
                once);

        Assert
            .Equal(
                once,
                twice);
    }

    [Fact]
    public void Keeps_Else_If_Chain()
    {
        // `else if` is an else whose statement is itself an if — out of v1 scope. The
        // chain must be left intact (folding it would dedent the trailing arm wrongly).
        const string source
            = """
            class C
            {
                int F(int n)
                {
                    if (n == 0) return 0;
                    else if (n == 1) return 1;
                    else return 2;
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "else if",
                output);
    }

    [Fact]
    public void Keeps_Empty_Else_Block()
    {
        // An `else { }` has nothing to lift — folding it would be pointless churn and
        // would leave the if trailing for InvertIf to invert on a later pass. Keep it.
        const string source
            = """
            class C
            {
                void F(bool c)
                {
                    if (c)
                    {
                        return;
                    }
                    else
                    {
                    }
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "else",
                output);
    }

    [Fact]
    public void Keeps_When_Else_Declares_A_Colliding_Sibling_Local()
    {
        // The else-body declares `dup`, and a sibling statement in the SAME block also
        // declares `dup`. Lifting the else-body to block scope would make one of the two
        // illegal (CS0128), so the if-else is kept nested.
        const string source
            = """
            class C
            {
                int F(bool c)
                {
                    if (c) return 0;
                    else
                    {
                        int dup = 1;
                        return dup;
                    }

                    int dup2 = 0;
                    int dup = dup2;
                    return dup;
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "else",
                output);
    }

    [Fact]
    public void Keeps_When_Else_Local_Collides_With_A_Then_Local()
    {
        // Both branches declare `x`, each in its own mutually-exclusive scope — legal today.
        // The then-branch stays nested in the surviving `if`, so lifting the else-body's `x`
        // to block scope would make it ENCLOSE the then-branch's `x` (CS0136). The collision
        // guard must therefore consider the surviving then-branch, not only the block's other
        // statements, so this is kept nested.
        const string source
            = """
            class C
            {
                int F(bool c)
                {
                    if (c)
                    {
                        int x = 1;
                        return x;
                    }
                    else
                    {
                        int x = 2;
                        return x;
                    }
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "else",
                output);
    }

    [Fact]
    public void Keeps_When_Then_Can_Fall_Through()
    {
        // The then-block does NOT always exit — its inner `if (d) return;` can fall
        // through — so dropping the else would change which statements run after a
        // non-returning `c`. The else is load-bearing: keep it.
        const string source
            = """
            class C
            {
                void F(bool c, bool d)
                {
                    if (c)
                    {
                        if (d) return;
                    }
                    else
                    {
                        X();
                    }
                }
                void X() { }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "else",
                output);
    }

    [Fact]
    public void Preserves_Comment_Above_Else()
    {
        // A `// before else` comment on the else keyword must survive the fold — it is
        // relocated to lead the first lifted statement.
        const string source
            = """
            class C
            {
                void F(bool c)
                {
                    if (c)
                    {
                        return;
                    }
                    // before else
                    else
                    {
                        X();
                    }
                }
                void X() { }
            }
            """;

        var output
            = Rewrite(
                source);

        // The `else` keyword is gone — re-parsing the output finds no else clause (the
        // surviving "else" text is inside the relocated comment, not a keyword).
        Assert
            .False(
                HasElseClause(
                    output));

        Assert
            .Contains(
                "// before else",
                output);

        Assert
            .Contains(
                "X();",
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

        return new RedundantElseRewriter(
            semanticModel)
            .Visit(
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }

    private static bool HasElseClause(
        string source)
        => CSharpSyntaxTree
            .ParseText(
                source)
            .GetRoot()
            .DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ElseClauseSyntax>()
            .Any();
}
