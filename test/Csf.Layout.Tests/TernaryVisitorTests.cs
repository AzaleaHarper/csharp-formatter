using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="TernaryVisitor"/>. Spec § 4.3 — ternaries chop ALWAYS to
/// three lines, even when they would fit inline. Plan 2 / Task 16.
/// </summary>
public class TernaryVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Equality_Condition_Chops()
    {
        var conditionalExpressionSyntax
            = (ConditionalExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    "a == b ? x : y");

        Assert
            .Equal(
                "a == b\n    ? x\n    : y",
                _renderer
                    .Render(
                        TernaryVisitor
                            .Build(
                                conditionalExpressionSyntax)));
    }

    [Fact]
    public void Short_Ternary_Still_Chops()
    {
        // Even though `a ? b : c` fits in 9 chars, spec § 4.3 forces three-line shape.
        var conditionalExpressionSyntax
            = (ConditionalExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """a ? b : c""");

        Assert
            .Equal(
                "a\n    ? b\n    : c",
                _renderer
                    .Render(
                        TernaryVisitor
                            .Build(
                                conditionalExpressionSyntax)));
    }

    [Fact]
    public void Ternary_Recurses_Into_Branches_Through_Dispatcher()
    {
        // Each branch is itself an expression that goes through ExpressionVisitor —
        // verifies the dispatcher wiring for the ternary arm.
        // `Bar` is an upper-case identifier — the casing heuristic treats it as a
        // type, so `Bar.baz` stays inline and the test isolates the dispatcher wiring.
        var conditionalExpressionSyntax
            = (ConditionalExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    "flag ? (foo) : Bar.baz");

        Assert
            .Equal(
                "flag\n    ? (foo)\n    : Bar.baz",
                _renderer
                    .Render(
                        TernaryVisitor
                            .Build(
                                conditionalExpressionSyntax)));
    }
}
