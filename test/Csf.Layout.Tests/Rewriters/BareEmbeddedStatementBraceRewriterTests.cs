using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class BareEmbeddedStatementBraceRewriterTests
{
    [Fact]
    public void Wraps_Bare_If_Body()
    {
        IfStatementSyntax @if = RewriteAndGet<IfStatementSyntax>(Method("if (b) G();"));
        Assert.IsType<BlockSyntax>(@if.Statement);
    }

    [Fact]
    public void Wraps_Bare_Else_Body_When_Not_If()
    {
        IfStatementSyntax @if = RewriteAndGet<IfStatementSyntax>(Method("if (b) { } else G();"));
        Assert.NotNull(@if.Else);
        Assert.IsType<BlockSyntax>(@if.Else!.Statement);
    }

    [Fact]
    public void Leaves_Else_If_Chain_Intact()
    {
        // `else if` — the else's embedded statement IS an if; bracing it would break
        // the idiom into `else { if }`.
        SyntaxNode rewritten = Rewrite(Method("if (b) { } else if (c) { }"));
        ElseClauseSyntax @else = rewritten.DescendantNodes().OfType<ElseClauseSyntax>().Single();
        Assert.IsType<IfStatementSyntax>(@else.Statement);
    }

    [Fact]
    public void Wraps_Bare_While_Body()
    {
        WhileStatementSyntax @while = RewriteAndGet<WhileStatementSyntax>(Method("while (b) G();"));
        Assert.IsType<BlockSyntax>(@while.Statement);
    }

    [Fact]
    public void Wraps_Bare_For_Body()
    {
        ForStatementSyntax @for = RewriteAndGet<ForStatementSyntax>(Method("for (var i = 0; i < 1; i++) G();"));
        Assert.IsType<BlockSyntax>(@for.Statement);
    }

    [Fact]
    public void Wraps_Bare_ForEach_Body()
    {
        ForEachStatementSyntax @foreach =
            RewriteAndGet<ForEachStatementSyntax>(Method("foreach (var x in xs) G();"));
        Assert.IsType<BlockSyntax>(@foreach.Statement);
    }

    [Fact]
    public void Wraps_Bare_Do_Body()
    {
        DoStatementSyntax @do = RewriteAndGet<DoStatementSyntax>(Method("do G(); while (b);"));
        Assert.IsType<BlockSyntax>(@do.Statement);
    }

    [Fact]
    public void Wraps_Bare_Lock_Body()
    {
        LockStatementSyntax @lock = RewriteAndGet<LockStatementSyntax>(Method("lock (l) G();"));
        Assert.IsType<BlockSyntax>(@lock.Statement);
    }

    [Fact]
    public void Wraps_Bare_Fixed_Body()
    {
        const string source = """
            class C
            {
                unsafe void F(int[] a)
                {
                    fixed (int* p = a) G();
                }
                void G() { }
            }
            """;
        FixedStatementSyntax @fixed = RewriteAndGet<FixedStatementSyntax>(source);
        Assert.IsType<BlockSyntax>(@fixed.Statement);
    }

    [Fact]
    public void Wraps_Bare_Using_Body()
    {
        const string source = """
            class C
            {
                void F(System.IDisposable d)
                {
                    using (d) G();
                }
                void G() { }
            }
            """;
        UsingStatementSyntax @using = RewriteAndGet<UsingStatementSyntax>(source);
        Assert.IsType<BlockSyntax>(@using.Statement);
    }

    [Fact]
    public void Leaves_Braced_Body_Alone()
    {
        IfStatementSyntax @if = RewriteAndGet<IfStatementSyntax>(Method("if (b) { G(); }"));
        Assert.IsType<BlockSyntax>(@if.Statement);
        Assert.Single(((BlockSyntax)@if.Statement).Statements);
    }

    [Fact]
    public void Leaves_Chained_Using_Intact()
    {
        // `using (a) using (b) { ... }` — the outer using's body is the inner using;
        // not wrapped, so the chain survives.
        const string source = """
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
        SyntaxNode rewritten = Rewrite(source);
        UsingStatementSyntax outer = rewritten.DescendantNodes()
            .OfType<UsingStatementSyntax>().First();
        Assert.IsType<UsingStatementSyntax>(outer.Statement);
    }

    [Fact]
    public void Wraps_Bare_Body_At_End_Of_Using_Chain()
    {
        // `using (a) using (b) G();` — the chain is preserved, but the bare body at
        // the end of the chain is still braced.
        const string source = """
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
        SyntaxNode rewritten = Rewrite(source);
        UsingStatementSyntax inner = rewritten.DescendantNodes()
            .OfType<UsingStatementSyntax>().Last();
        Assert.IsType<BlockSyntax>(inner.Statement);
    }

    private static string Method(string body)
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

    private static SyntaxNode Rewrite(string source)
        => new BareEmbeddedStatementBraceRewriter()
            .Visit(CSharpSyntaxTree.ParseText(source).GetRoot())!;

    private static T RewriteAndGet<T>(string source) where T : SyntaxNode
        => Rewrite(source).DescendantNodes().OfType<T>().First();
}
