using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Spec § 3 (argument lists chop) and § 4 (chained calls).
/// </summary>
public class InvocationVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Chain_With_Argument_Lists_Chops_Each_Argument_List_Independently()
    {
        // Each segment's argument list chops via ArgumentListVisitor; the chain layer only stacks
        // the segments, so an argument sits one level (column 8) past its segment's `.Method(`.
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)SyntaxFactory.ParseExpression(
                """a.B(x).C(y)""");

        Assert.Equal(
            "a\n    .B(\n        x)\n    .C(\n        y)",
            _renderer
                .Render(
                    InvocationVisitor.Build(
                        invocationExpressionSyntax)));
    }

    [Fact]
    public void Empty_Invocation_Renders_Inline()
    {
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)SyntaxFactory.ParseExpression(
                """f()""");

        Assert.Equal(
            "f()",
            _renderer
                .Render(
                    InvocationVisitor.Build(
                        invocationExpressionSyntax)));
    }

    [Fact]
    public void Many_Argument_Invocation_Through_Instance_Receiver_Chops_The_Link()
    {
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)SyntaxFactory.ParseExpression(
                """repository.Find(userId, cancellationToken)""");

        // `repository` is a value (lower-case identifier), so the `.Find` link chops onto its own
        // +4 line and the argument list a further +4 past `.Find(`.
        Assert.Equal(
            "repository\n    .Find(\n        userId,\n        cancellationToken)",
            _renderer
                .Render(
                    InvocationVisitor.Build(
                        invocationExpressionSyntax)));
    }

    [Fact]
    public void Many_Argument_Invocation_Through_Type_Receiver_Keeps_The_Type_Head()
    {
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)SyntaxFactory.ParseExpression(
                """Repository.Find(userId, cancellationToken)""");

        // `Repository` is a type (upper-case identifier) — the `.Find` link stays
        // inline; only the argument list chops, per spec § 3.
        Assert.Equal(
            "Repository.Find(\n    userId,\n    cancellationToken)",
            _renderer
                .Render(
                    InvocationVisitor.Build(
                        invocationExpressionSyntax)));
    }

    [Fact]
    public void Single_Argument_Invocation_Chops()
    {
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)SyntaxFactory.ParseExpression(
                """f(x)""");

        Assert.Equal(
            "f(\n    x)",
            _renderer
                .Render(
                    InvocationVisitor.Build(
                        invocationExpressionSyntax)));
    }

    [Fact]
    public void Single_Method_Call_On_Instance_Receiver_Chops_The_Link()
    {
        // A single link on an instance receiver chops onto its own +4 line.
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)SyntaxFactory.ParseExpression(
                """obj.Method(arg)""");

        Assert.Equal(
            "obj\n    .Method(\n        arg)",
            _renderer
                .Render(
                    InvocationVisitor.Build(
                        invocationExpressionSyntax)));
    }

    [Fact]
    public void Single_Method_Call_On_Type_Receiver_Keeps_The_Type_Head()
    {
        // A link on a type receiver stays inline; only the argument list chops.
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)SyntaxFactory.ParseExpression(
                """Type.Method(arg)""");

        Assert.Equal(
            "Type.Method(\n    arg)",
            _renderer
                .Render(
                    InvocationVisitor.Build(
                        invocationExpressionSyntax)));
    }

    [Fact]
    public void Three_Call_Chain_Chops_All_Segments()
    {
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)SyntaxFactory.ParseExpression(
                """source.A().B().C()""");

        Assert.Equal(
            "source\n    .A()\n    .B()\n    .C()",
            _renderer
                .Render(
                    InvocationVisitor.Build(
                        invocationExpressionSyntax)));
    }

    [Fact]
    public void Two_Call_Chain_Chops_With_Dots_At_Flat_Plus_Four()
    {
        // Spec § 4: the receiver keeps its line; each `.Method(...)` link starts a line at a flat
        // +4, every column a multiple of 4.
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)SyntaxFactory.ParseExpression(
                """users.Where().ToList()""");

        Assert.Equal(
            "users\n    .Where()\n    .ToList()",
            _renderer
                .Render(
                    InvocationVisitor.Build(
                        invocationExpressionSyntax)));
    }
}
