using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Spec § 3: a ternary always breaks to three lines, even when it would fit inline.
/// </summary>
public class TernaryVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Equality_Condition_Chops()
    {
        var conditionalExpressionSyntax
            = (ConditionalExpressionSyntax)SyntaxFactory.ParseExpression(
                "a == b ? x : y");

        Assert.Equal(
            "a == b\n    ? x\n    : y",
            _renderer
                .Render(
                    TernaryVisitor.Build(
                        conditionalExpressionSyntax)));
    }

    [Fact]
    public void Short_Ternary_Still_Chops()
    {
        var conditionalExpressionSyntax
            = (ConditionalExpressionSyntax)SyntaxFactory.ParseExpression(
                """a ? b : c""");

        Assert.Equal(
            "a\n    ? b\n    : c",
            _renderer
                .Render(
                    TernaryVisitor.Build(
                        conditionalExpressionSyntax)));
    }

    [Fact]
    public void Ternary_Recurses_Into_Branches_Through_Dispatcher()
    {
        // `Bar` is an upper-case identifier, which the casing heuristic treats as a type, so
        // `Bar.baz` stays inline and the test isolates the arm's dispatch through ExpressionVisitor.
        var conditionalExpressionSyntax
            = (ConditionalExpressionSyntax)SyntaxFactory.ParseExpression(
                "flag ? (foo) : Bar.baz");

        Assert.Equal(
            "flag\n    ? (foo)\n    : Bar.baz",
            _renderer
                .Render(
                    TernaryVisitor.Build(
                        conditionalExpressionSyntax)));
    }
}
