using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="BinaryExpressionVisitor"/>. Plan 4 / Task 24h — the unified rule
/// wraps a binary only when it has 2+ operators; the caller (<see cref="ExpressionVisitor"/>)
/// owns that decision and invokes <see cref="BinaryExpressionVisitor.Build"/> — the
/// wrapping form exercised here — only then. <see cref="BinaryExpressionVisitor.Build"/>
/// renders one operand per line with the operator at the START of every continuation line,
/// operands aligned (operator outdented 2 columns); <see cref="BinaryExpressionVisitor.BuildInline"/>
/// is the flat form used for a single-operator binary and inside an inline lambda body.
/// </summary>
public class BinaryExpressionVisitorTests
{
    private readonly DocRenderer _renderer = new();

    [Fact]
    public void Sum_Always_Wraps_Operand_Per_Line()
    {
        var binaryExpressionSyntax = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression("1 + 2");
        Assert.Equal(
            "\n    1\n  + 2",
            _renderer.Render(BinaryExpressionVisitor.Build(binaryExpressionSyntax)));
    }

    [Fact]
    public void Equality_Always_Wraps_With_Operator_At_Line_Start()
    {
        var binaryExpressionSyntax = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression("a == b");
        Assert.Equal(
            "\n    a\n  == b",
            _renderer.Render(BinaryExpressionVisitor.Build(binaryExpressionSyntax)));
    }

    [Fact]
    public void Same_Operator_Chain_Flattens_To_One_Operand_Per_Line()
    {
        // a + b + c parsed as (a + b) + c — flattens to one operand list; every
        // operator aligns at the same column.
        var binaryExpressionSyntax = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression("a + b + c");
        Assert.Equal(
            "\n    a\n  + b\n  + c",
            _renderer.Render(BinaryExpressionVisitor.Build(binaryExpressionSyntax)));
    }

    [Fact]
    public void Mixed_Operators_Are_Not_Flattened()
    {
        // a + b - c parsed as (a + b) - c. Top operator is `-`, so the left operand is
        // the whole `a + b` subtree (rendered inline as a nested operand) and the right
        // is `c`. No flattening across differing operators.
        var binaryExpressionSyntax = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression("a + b - c");
        Assert.Equal(
            "\n    a + b\n  - c",
            _renderer.Render(BinaryExpressionVisitor.Build(binaryExpressionSyntax)));
    }

    [Fact]
    public void Null_Coalesce_Wraps()
    {
        var binaryExpressionSyntax = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression("x ?? y");
        Assert.Equal(
            "\n    x\n  ?? y",
            _renderer.Render(BinaryExpressionVisitor.Build(binaryExpressionSyntax)));
    }

    [Fact]
    public void BuildInline_Renders_The_Whole_Expression_On_One_Line()
    {
        var binaryExpressionSyntax = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression("a + b + c");
        Assert.Equal(
            "a + b + c",
            _renderer.Render(BinaryExpressionVisitor.BuildInline(binaryExpressionSyntax)));
    }
}
