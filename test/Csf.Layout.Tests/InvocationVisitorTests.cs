using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="InvocationVisitor"/>. Spec § 4.3 (chop_always argument
/// list) + § 4.4 (chain-chop with outdented dots when ≥ 2 chained calls).
/// Plan 2 / Task 17.
/// </summary>
public class InvocationVisitorTests
{
    private readonly DocRenderer _renderer = new();

    [Fact]
    public void Empty_Invocation_Renders_Inline()
    {
        var invocationExpressionSyntax = (InvocationExpressionSyntax)SyntaxFactory.ParseExpression("f()");
        Assert.Equal("f()", _renderer.Render(InvocationVisitor.Build(invocationExpressionSyntax)));
    }

    [Fact]
    public void Single_Argument_Invocation_Chops()
    {
        var invocationExpressionSyntax = (InvocationExpressionSyntax)SyntaxFactory.ParseExpression("f(x)");
        Assert.Equal("f(\n    x)", _renderer.Render(InvocationVisitor.Build(invocationExpressionSyntax)));
    }

    [Fact]
    public void Many_Argument_Invocation_Chops()
    {
        var invocationExpressionSyntax =
            (InvocationExpressionSyntax)SyntaxFactory.ParseExpression("repository.Find(userId, cancellationToken)");
        // Single-call invocation through a member access — receiver renders via
        // ExpressionVisitor's MemberAccess arm and the argument list chops.
        Assert.Equal(
            "repository.Find(\n    userId,\n    cancellationToken)",
            _renderer.Render(InvocationVisitor.Build(invocationExpressionSyntax)));
    }

    [Fact]
    public void Two_Call_Chain_Chops_With_Dots_At_Flat_Plus_Four()
    {
        // Spec § 4.4: 2+ chained calls trigger chain-chop. The receiver sits on
        // its own line; each `.Method(...)` segment goes on a new line with the
        // dot at a flat one-level (+4) indent — every column a multiple of 4.
        var invocationExpressionSyntax =
            (InvocationExpressionSyntax)SyntaxFactory.ParseExpression("users.Where().ToList()");
        Assert.Equal(
            "users\n    .Where()\n    .ToList()",
            _renderer.Render(InvocationVisitor.Build(invocationExpressionSyntax)));
    }

    [Fact]
    public void Three_Call_Chain_Chops_All_Segments()
    {
        var invocationExpressionSyntax =
            (InvocationExpressionSyntax)SyntaxFactory.ParseExpression("source.A().B().C()");
        Assert.Equal(
            "source\n    .A()\n    .B()\n    .C()",
            _renderer.Render(InvocationVisitor.Build(invocationExpressionSyntax)));
    }

    [Fact]
    public void Chain_With_Argument_Lists_Chops_Each_Argument_List_Independently()
    {
        // Each segment's argument list chops via ArgumentListVisitor — the
        // chain-chop layer just stacks the segments. Plan 4 Task 24i: a wrapped
        // argument sits a full +1 indent (4 spaces) past its segment's `.Method(`.
        // The dot is 4 spaces in, so the argument lands at column 8.
        var invocationExpressionSyntax =
            (InvocationExpressionSyntax)SyntaxFactory.ParseExpression("a.B(x).C(y)");
        Assert.Equal(
            "a\n    .B(\n        x)\n    .C(\n        y)",
            _renderer.Render(InvocationVisitor.Build(invocationExpressionSyntax)));
    }

    [Fact]
    public void Single_Method_Call_Does_Not_Chain_Chop()
    {
        // Just `obj.Method(arg)` — only one invocation in the spine. No chain-chop.
        var invocationExpressionSyntax =
            (InvocationExpressionSyntax)SyntaxFactory.ParseExpression("obj.Method(arg)");
        Assert.Equal(
            "obj.Method(\n    arg)",
            _renderer.Render(InvocationVisitor.Build(invocationExpressionSyntax)));
    }
}
