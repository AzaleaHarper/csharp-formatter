using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="MemberAccessVisitor"/>. Plan 2 / Task 15 introduced the
/// inline form; the member-access chain-chop (a chain of 2+ <c>.</c> operators
/// chops one accessor per line, identical in shape to the invocation chain-chop)
/// was added later — see the visitor's remarks.
/// </summary>
public class MemberAccessVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Mixed_Property_And_Call_Chain_Chops()
    {
        // `x.Value.Method()` — one bare property link + one invocation link =
        // two `.` operators. Chops, just like a pure invocation chain.
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """x.Value.Method()""");

        Assert
            .Equal(
                "x\n    .Value\n    .Method()",
                _renderer
                    .Render(
                        InvocationVisitor
                            .Build(
                                invocationExpressionSyntax)));
    }

    [Fact]
    public void Single_Dot_Instance_Receiver_Chops()
    {
        // Per-link rule: `s` is a lower-case identifier — the casing heuristic (no
        // semantic model here) classifies it as a value, so the single `.Length`
        // link chops onto its own +4 continuation line.
        var memberAccessExpressionSyntax
            = (MemberAccessExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """s.Length""");

        Assert
            .Equal(
                "s\n    .Length",
                _renderer
                    .Render(
                        MemberAccessVisitor
                            .Build(
                                memberAccessExpressionSyntax)));
    }

    [Fact]
    public void Single_Dot_Type_Receiver_Stays_Inline()
    {
        // `string.Empty` — `string` is a type (predefined-type receiver), so the
        // `.Empty` link stays inline.
        var memberAccessExpressionSyntax
            = (MemberAccessExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """Guid.Empty""");

        Assert
            .Equal(
                "Guid.Empty",
                _renderer
                    .Render(
                        MemberAccessVisitor
                            .Build(
                                memberAccessExpressionSyntax)));
    }

    [Fact]
    public void This_Member_Access_Chops()
    {
        // `this` is a value, so `this.x` chops.
        var memberAccessExpressionSyntax
            = (MemberAccessExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """this.x""");

        Assert
            .Equal(
                "this\n    .x",
                _renderer
                    .Render(
                        MemberAccessVisitor
                            .Build(
                                memberAccessExpressionSyntax)));
    }

    [Fact]
    public void Three_Dot_Property_Chain_Chops_All_Accessors()
    {
        // The user's real-corpus case: `expected.ww.ww.ww`. Three `.` operators,
        // every accessor on its own continuation line.
        var memberAccessExpressionSyntax
            = (MemberAccessExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """expected.ww.ww.ww""");

        Assert
            .Equal(
                "expected\n    .ww\n    .ww\n    .ww",
                _renderer
                    .Render(
                        MemberAccessVisitor
                            .Build(
                                memberAccessExpressionSyntax)));
    }

    [Fact]
    public void Two_Dot_Property_Chain_Chops()
    {
        // `obj.Foo.Bar` — two `.` operators, a pure property chain. It chops:
        // receiver on its own line, each `.accessor` on a continuation line.
        var memberAccessExpressionSyntax
            = (MemberAccessExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """obj.Foo.Bar""");

        Assert
            .Equal(
                "obj\n    .Foo\n    .Bar",
                _renderer
                    .Render(
                        MemberAccessVisitor
                            .Build(
                                memberAccessExpressionSyntax)));
    }
}
