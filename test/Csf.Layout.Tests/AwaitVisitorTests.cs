using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="AwaitVisitor"/>. Spec § 4.9 — single space between
/// <c>await</c> keyword and operand; no other transformations. Plan 2 / Task 19.
/// </summary>
public class AwaitVisitorTests
{
    private readonly DocRenderer _renderer = new();

    [Fact]
    public void Await_Identifier_Has_Single_Space()
    {
        var awaitExpressionSyntax = (AwaitExpressionSyntax)SyntaxFactory.ParseExpression("await task");
        Assert.Equal("await task", _renderer.Render(AwaitVisitor.Build(awaitExpressionSyntax)));
    }

    [Fact]
    public void Await_Invocation_Recurses_Through_Dispatcher()
    {
        var awaitExpressionSyntax = (AwaitExpressionSyntax)SyntaxFactory.ParseExpression("await FetchAsync()");
        Assert.Equal("await FetchAsync()", _renderer.Render(AwaitVisitor.Build(awaitExpressionSyntax)));
    }

    [Fact]
    public void Await_Member_Access_Recurses_Through_Dispatcher()
    {
        var awaitExpressionSyntax = (AwaitExpressionSyntax)SyntaxFactory.ParseExpression("await client.GetAsync()");
        Assert.Equal("await client.GetAsync()", _renderer.Render(AwaitVisitor.Build(awaitExpressionSyntax)));
    }
}
