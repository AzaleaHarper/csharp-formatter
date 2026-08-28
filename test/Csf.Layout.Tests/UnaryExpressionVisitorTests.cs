using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="UnaryExpressionVisitor"/>. Spec § 4.9 — no space between
/// the unary operator and its operand. Plan 2 / Task 16.
/// </summary>
public class UnaryExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Postfix_Increment_Has_No_Space()
    {
        var postfixUnaryExpressionSyntax
            = (PostfixUnaryExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """i++""");

        Assert
            .Equal(
                "i++",
                _renderer
                    .Render(
                        UnaryExpressionVisitor
                            .Build(
                                postfixUnaryExpressionSyntax)));
    }

    [Fact]
    public void Postfix_Suppress_Nullable_Has_No_Space()
    {
        var postfixUnaryExpressionSyntax
            = (PostfixUnaryExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """value!""");

        Assert
            .Equal(
                "value!",
                _renderer
                    .Render(
                        UnaryExpressionVisitor
                            .Build(
                                postfixUnaryExpressionSyntax)));
    }

    [Fact]
    public void Prefix_Increment_Has_No_Space()
    {
        var prefixUnaryExpressionSyntax
            = (PrefixUnaryExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """++i""");

        Assert
            .Equal(
                "++i",
                _renderer
                    .Render(
                        UnaryExpressionVisitor
                            .Build(
                                prefixUnaryExpressionSyntax)));
    }

    [Fact]
    public void Prefix_Logical_Not_Has_No_Space()
    {
        var prefixUnaryExpressionSyntax
            = (PrefixUnaryExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """!flag""");

        Assert
            .Equal(
                "!flag",
                _renderer
                    .Render(
                        UnaryExpressionVisitor
                            .Build(
                                prefixUnaryExpressionSyntax)));
    }

    [Fact]
    public void Prefix_Negation_Has_No_Space()
    {
        var prefixUnaryExpressionSyntax
            = (PrefixUnaryExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """-x""");

        Assert
            .Equal(
                "-x",
                _renderer
                    .Render(
                        UnaryExpressionVisitor
                            .Build(
                                prefixUnaryExpressionSyntax)));
    }
}
