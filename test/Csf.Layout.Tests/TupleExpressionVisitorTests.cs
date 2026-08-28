using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="TupleExpressionVisitor"/>. Spec § 4.3 — chop_always when
/// ≥ 2 items; one-item tuples render inline. Plan 2 / Task 18.
/// </summary>
public class TupleExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Named_Tuple_Element_Includes_Name_Colon_Prefix()
    {
        var tupleExpressionSyntax
            = (TupleExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """(X: 1, Y: 2)""");

        Assert
            .Equal(
                "(\n    X: 1,\n    Y: 2)",
                _renderer
                    .Render(
                        TupleExpressionVisitor
                            .Build(
                                tupleExpressionSyntax)));
    }

    [Fact]
    public void Three_Element_Tuple_Chops_With_No_Trailing_Comma()
    {
        var tupleExpressionSyntax
            = (TupleExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """(1, 2, 3)""");

        Assert
            .Equal(
                "(\n    1,\n    2,\n    3)",
                _renderer
                    .Render(
                        TupleExpressionVisitor
                            .Build(
                                tupleExpressionSyntax)));
    }

    [Fact]
    public void Two_Element_Tuple_Chops_With_No_Trailing_Comma()
    {
        var tupleExpressionSyntax
            = (TupleExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """(1, 2)""");

        Assert
            .Equal(
                "(\n    1,\n    2)",
                _renderer
                    .Render(
                        TupleExpressionVisitor
                            .Build(
                                tupleExpressionSyntax)));
    }
}
