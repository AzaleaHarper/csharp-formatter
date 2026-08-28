using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="RangeExpressionVisitor"/>. Spec § 4.9 — <c>..</c> renders
/// tight (no surrounding spaces); both operands are optional. Plan 2 / Task 19.
/// </summary>
public class RangeExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Both_Operands_Render_Tight()
    {
        var rangeExpressionSyntax
            = (RangeExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """a..b""");

        Assert
            .Equal(
                "a..b",
                _renderer
                    .Render(
                        RangeExpressionVisitor
                            .Build(
                                rangeExpressionSyntax)));
    }

    [Fact]
    public void Combines_With_Index_From_End()
    {
        var rangeExpressionSyntax
            = (RangeExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """1..^1""");

        Assert
            .Equal(
                "1..^1",
                _renderer
                    .Render(
                        RangeExpressionVisitor
                            .Build(
                                rangeExpressionSyntax)));
    }

    [Fact]
    public void Left_Operand_Only()
    {
        var rangeExpressionSyntax
            = (RangeExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """a..""");

        Assert
            .Equal(
                "a..",
                _renderer
                    .Render(
                        RangeExpressionVisitor
                            .Build(
                                rangeExpressionSyntax)));
    }

    [Fact]
    public void No_Operands()
    {
        var rangeExpressionSyntax
            = (RangeExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """..""");

        Assert
            .Equal(
                "..",
                _renderer
                    .Render(
                        RangeExpressionVisitor
                            .Build(
                                rangeExpressionSyntax)));
    }

    [Fact]
    public void Right_Operand_Only()
    {
        var rangeExpressionSyntax
            = (RangeExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """..b""");

        Assert
            .Equal(
                "..b",
                _renderer
                    .Render(
                        RangeExpressionVisitor
                            .Build(
                                rangeExpressionSyntax)));
    }
}
