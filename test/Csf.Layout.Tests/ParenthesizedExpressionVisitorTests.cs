using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// <see cref="ParenthesizedExpressionVisitor"/>: no space inside the parentheses (spec § 9).
/// </summary>
public class ParenthesizedExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Nested_Parens_Are_Preserved()
    {
        var parenthesizedExpressionSyntax
            = (ParenthesizedExpressionSyntax)SyntaxFactory.ParseExpression(
                """((x))""");

        Assert.Equal(
            "((x))",
            _renderer
                .Render(
                    ParenthesizedExpressionVisitor.Build(
                        parenthesizedExpressionSyntax)));
    }

    [Fact]
    public void Parens_Around_Identifier_Recurse_Through_Dispatcher()
    {
        var parenthesizedExpressionSyntax
            = (ParenthesizedExpressionSyntax)SyntaxFactory.ParseExpression(
                """(x)""");

        Assert.Equal(
            "(x)",
            _renderer
                .Render(
                    ParenthesizedExpressionVisitor.Build(
                        parenthesizedExpressionSyntax)));
    }

    [Fact]
    public void Parens_Around_Literal_Have_No_Inner_Spaces()
    {
        var parenthesizedExpressionSyntax
            = (ParenthesizedExpressionSyntax)SyntaxFactory.ParseExpression(
                """(42)""");

        Assert.Equal(
            "(42)",
            _renderer
                .Render(
                    ParenthesizedExpressionVisitor.Build(
                        parenthesizedExpressionSyntax)));
    }
}
