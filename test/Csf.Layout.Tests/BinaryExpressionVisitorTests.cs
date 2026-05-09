using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="BinaryExpressionVisitor"/>. Spec § 4.9 — single space around
/// the operator; when the expression overflows the 80-column line, wrap with the
/// operator at line start indented +1 (fits-or-chop). Plan 2 / Task 16.
/// </summary>
public class BinaryExpressionVisitorTests
{
    private readonly DocRenderer _renderer = new();

    [Fact]
    public void Short_Sum_Renders_Inline()
    {
        var binaryExpressionSyntax = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression("1 + 2");
        Assert.Equal("1 + 2", _renderer.Render(BinaryExpressionVisitor.Build(binaryExpressionSyntax)));
    }

    [Fact]
    public void Short_Equality_Renders_Inline()
    {
        var binaryExpressionSyntax = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression("a == b");
        Assert.Equal("a == b", _renderer.Render(BinaryExpressionVisitor.Build(binaryExpressionSyntax)));
    }

    [Fact]
    public void Same_Operator_Chain_Stays_Inline_When_Short()
    {
        // a + b + c parsed as (a + b) + c — flattens to one operand list, renders inline.
        var binaryExpressionSyntax = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression("a + b + c");
        Assert.Equal("a + b + c", _renderer.Render(BinaryExpressionVisitor.Build(binaryExpressionSyntax)));
    }

    [Fact]
    public void Long_Same_Operator_Chain_Chops_With_Operator_At_Line_Start()
    {
        // Total > 80 cols inline → fits-or-chop fires and the renderer breaks at each
        // soft line, prefixing every continuation operand with "+ " at +1 indent.
        var binaryExpressionSyntax = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression(
            "very_long_expression_one_aaa + very_long_expression_two_bbb + very_long_expression_three_ccc");
        Assert.Equal(
            "very_long_expression_one_aaa\n    + very_long_expression_two_bbb\n    + very_long_expression_three_ccc",
            _renderer.Render(BinaryExpressionVisitor.Build(binaryExpressionSyntax)));
    }

    [Fact]
    public void Mixed_Operators_Are_Not_Flattened()
    {
        // a + b - c parsed as (a + b) - c. Top operator is `-`, so the left operand is
        // the whole `a + b` subtree (rendered inline) and the right is `c`. No flattening
        // across differing precedences.
        var binaryExpressionSyntax = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression("a + b - c");
        Assert.Equal("a + b - c", _renderer.Render(BinaryExpressionVisitor.Build(binaryExpressionSyntax)));
    }

    [Fact]
    public void Null_Coalesce_Renders_Inline()
    {
        var binaryExpressionSyntax = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression("x ?? y");
        Assert.Equal("x ?? y", _renderer.Render(BinaryExpressionVisitor.Build(binaryExpressionSyntax)));
    }
}
