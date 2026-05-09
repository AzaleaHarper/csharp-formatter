using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="MemberAccessVisitor"/>. Plan 2 / Task 15. Chain-chop
/// (spec § 4.4) is deferred to Task 17 since the chain root is the outer
/// <c>InvocationExpression</c> — see the visitor's remarks.
/// </summary>
public class MemberAccessVisitorTests
{
    private readonly DocRenderer _renderer = new();

    [Fact]
    public void Single_Dot_Renders_Inline()
    {
        var memberAccessExpressionSyntax = (MemberAccessExpressionSyntax)SyntaxFactory.ParseExpression("s.Length");
        Assert.Equal("s.Length", _renderer.Render(MemberAccessVisitor.Build(memberAccessExpressionSyntax)));
    }

    [Fact]
    public void This_Member_Access_Recurses_Through_Dispatcher()
    {
        var memberAccessExpressionSyntax = (MemberAccessExpressionSyntax)SyntaxFactory.ParseExpression("this.x");
        Assert.Equal("this.x", _renderer.Render(MemberAccessVisitor.Build(memberAccessExpressionSyntax)));
    }

    [Fact]
    public void Nested_Member_Access_Is_Inline()
    {
        // Deeper chains stay inline at this layer; chain-chop is Task 17.
        var memberAccessExpressionSyntax = (MemberAccessExpressionSyntax)SyntaxFactory.ParseExpression("a.b.c");
        Assert.Equal("a.b.c", _renderer.Render(MemberAccessVisitor.Build(memberAccessExpressionSyntax)));
    }
}
