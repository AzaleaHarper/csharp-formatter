using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class BareUsingBraceRewriterTests
{
    [Fact]
    public void Wraps_Bare_Using_Body_In_Block()
    {
        const string input = """
            class C
            {
                void F(System.IDisposable d)
                {
                    using (d) G();
                }
                void G() { }
            }
            """;
        UsingStatementSyntax @using = RewriteAndGetUsing(input);
        Assert.IsType<BlockSyntax>(@using.Statement);
    }

    [Fact]
    public void Leaves_Braced_Using_Body_Alone()
    {
        const string input = """
            class C
            {
                void F(System.IDisposable d)
                {
                    using (d) { G(); }
                }
                void G() { }
            }
            """;
        UsingStatementSyntax @using = RewriteAndGetUsing(input);
        Assert.IsType<BlockSyntax>(@using.Statement);
        Assert.Single(((BlockSyntax)@using.Statement).Statements);
    }

    [Fact]
    public void Leaves_Chained_Using_Alone()
    {
        // `using (a) using (b) { ... }` — the inner using is the body; not wrapped.
        const string input = """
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
        SyntaxNode rewritten = new BareUsingBraceRewriter()
            .Visit(CSharpSyntaxTree.ParseText(input).GetRoot())!;
        UsingStatementSyntax outer = rewritten.DescendantNodes()
            .OfType<UsingStatementSyntax>().First();
        Assert.IsType<UsingStatementSyntax>(outer.Statement);
    }

    private static UsingStatementSyntax RewriteAndGetUsing(string source)
    {
        SyntaxNode rewritten = new BareUsingBraceRewriter()
            .Visit(CSharpSyntaxTree.ParseText(source).GetRoot())!;
        return rewritten.DescendantNodes().OfType<UsingStatementSyntax>().Single();
    }
}
