using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class BareEmbeddedStatementBraceRewriterTests
{
    [Fact]
    public void Leaves_Body_Spanning_Conditional_Directive_Unbraced()
    {
        // A bare embedded statement whose active branch is split across #if/#else/#endif
        // must NOT be braced: the synthetic close-brace would land inside the disabled
        // region, so a build under the *other* symbol set would be brace-unbalanced
        // (Serilog JsonValueFormatter, CS1513).
        const string source
            = """
            class C
            {
                void F(bool b)
                {
                    if (b)
            #if X
                        A();
            #else
                        B();
            #endif
                }
                void A() { }
                void B() { }
            }
            """;

        var ifStatementSyntax
            = RewriteAndGet<IfStatementSyntax>(
                source);

        Assert
            .IsNotType<BlockSyntax>(
                ifStatementSyntax
                    .Statement);
    }

    [Fact]
    public void Leaves_Braced_Body_Alone()
    {
        var ifStatementSyntax
            = RewriteAndGet<IfStatementSyntax>(
                Method(
                    """if (b) { G(); }"""));

        Assert
            .IsType<BlockSyntax>(
                ifStatementSyntax
                    .Statement);

        Assert
            .Single(
                ((BlockSyntax)ifStatementSyntax
                    .Statement)
                    .Statements);
    }

    [Fact]
    public void Leaves_Chained_Using_Intact()
    {
        // `using (a) using (b) { ... }` — the outer using's body is the inner using;
        // not wrapped, so the chain survives.
        const string source
            = """
            class C
            {
                void F(System.IDisposable a, System.IDisposable b)
                {
                    using (a)
                    using (b)
                    {
                    }
                }
            }
            """;

        var syntaxNode
            = Rewrite(
                source);

        var usingStatementSyntax
            = syntaxNode
                .DescendantNodes()
                .OfType<UsingStatementSyntax>()
                .First();

        Assert
            .IsType<UsingStatementSyntax>(
                usingStatementSyntax
                    .Statement);
    }

    [Fact]
    public void Leaves_Else_If_Chain_Intact()
    {
        // `else if` — the else's embedded statement IS an if; bracing it would break
        // the idiom into `else { if }`.
        var syntaxNode
            = Rewrite(
                Method(
                    "if (b) { } else if (c) { }"));

        var elseClauseSyntax
            = syntaxNode
                .DescendantNodes()
                .OfType<ElseClauseSyntax>()
                .Single();

        Assert
            .IsType<IfStatementSyntax>(
                elseClauseSyntax
                    .Statement);
    }

    [Fact]
    public void Wraps_Bare_Body_At_End_Of_Using_Chain()
    {
        // `using (a) using (b) G();` — the chain is preserved, but the bare body at
        // the end of the chain is still braced.
        const string source
            = """
            class C
            {
                void F(System.IDisposable a, System.IDisposable b)
                {
                    using (a)
                    using (b)
                        G();
                }
                void G() { }
            }
            """;

        var syntaxNode
            = Rewrite(
                source);

        var usingStatementSyntax
            = syntaxNode
                .DescendantNodes()
                .OfType<UsingStatementSyntax>()
                .Last();

        Assert
            .IsType<BlockSyntax>(
                usingStatementSyntax
                    .Statement);
    }

    [Fact]
    public void Wraps_Bare_Do_Body()
    {
        var doStatementSyntax
            = RewriteAndGet<DoStatementSyntax>(
                Method(
                    """do G(); while (b);"""));

        Assert
            .IsType<BlockSyntax>(
                doStatementSyntax
                    .Statement);
    }

    [Fact]
    public void Wraps_Bare_Else_Body_When_Not_If()
    {
        var ifStatementSyntax
            = RewriteAndGet<IfStatementSyntax>(
                Method(
                    """if (b) { } else G();"""));

        Assert
            .NotNull(
                ifStatementSyntax
                    .Else);

        Assert
            .IsType<BlockSyntax>(
                ifStatementSyntax
                    .Else
                    .Statement);
    }

    [Fact]
    public void Wraps_Bare_Fixed_Body()
    {
        const string source
            = """
            class C
            {
                unsafe void F(int[] a)
                {
                    fixed (int* p = a) G();
                }
                void G() { }
            }
            """;

        var fixedStatementSyntax
            = RewriteAndGet<FixedStatementSyntax>(
                source);

        Assert
            .IsType<BlockSyntax>(
                fixedStatementSyntax
                    .Statement);
    }

    [Fact]
    public void Wraps_Bare_ForEach_Body()
    {
        var forEachStatementSyntax
            = RewriteAndGet<ForEachStatementSyntax>(
                Method(
                    """foreach (var x in xs) G();"""));

        Assert
            .IsType<BlockSyntax>(
                forEachStatementSyntax
                    .Statement);
    }

    [Fact]
    public void Wraps_Bare_For_Body()
    {
        var forStatementSyntax
            = RewriteAndGet<ForStatementSyntax>(
                Method(
                    """for (var i = 0; i < 1; i++) G();"""));

        Assert
            .IsType<BlockSyntax>(
                forStatementSyntax
                    .Statement);
    }

    [Fact]
    public void Wraps_Bare_If_Body()
    {
        var ifStatementSyntax
            = RewriteAndGet<IfStatementSyntax>(
                Method(
                    """if (b) G();"""));

        Assert
            .IsType<BlockSyntax>(
                ifStatementSyntax
                    .Statement);
    }

    [Fact]
    public void Wraps_Bare_Lock_Body()
    {
        var lockStatementSyntax
            = RewriteAndGet<LockStatementSyntax>(
                Method(
                    """lock (l) G();"""));

        Assert
            .IsType<BlockSyntax>(
                lockStatementSyntax
                    .Statement);
    }

    [Fact]
    public void Wraps_Bare_Using_Body()
    {
        const string source
            = """
            class C
            {
                void F(System.IDisposable d)
                {
                    using (d) G();
                }
                void G() { }
            }
            """;

        var usingStatementSyntax
            = RewriteAndGet<UsingStatementSyntax>(
                source);

        Assert
            .IsType<BlockSyntax>(
                usingStatementSyntax
                    .Statement);
    }

    [Fact]
    public void Wraps_Bare_While_Body()
    {
        var whileStatementSyntax
            = RewriteAndGet<WhileStatementSyntax>(
                Method(
                    """while (b) G();"""));

        Assert
            .IsType<BlockSyntax>(
                whileStatementSyntax
                    .Statement);
    }

    private static T RewriteAndGet<T>(
        string source)
        where T : SyntaxNode
        => Rewrite(
            source)
            .DescendantNodes()
            .OfType<T>()
            .First();

    private static SyntaxNode Rewrite(
        string source)
        => new BareEmbeddedStatementBraceRewriter()
            .Visit(
                CSharpSyntaxTree
                    .ParseText(
                        source)
                    .GetRoot());

    private static string Method(
        string body)
        => $$"""
            class C
            {
                void F(bool b, object l, int[] xs)
                {
                    {{body}}
                }
                void G() { }
            }
            """;
}
