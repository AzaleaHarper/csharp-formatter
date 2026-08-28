using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="BaseExpressionVisitor"/>. Plan 2 / Task 15.
/// </summary>
public class BaseExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Base_Renders_As_Keyword()
    {
        var baseExpressionSyntax
            = (BaseExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """base""");

        Assert
            .Equal(
                "base",
                _renderer
                    .Render(
                        BaseExpressionVisitor
                            .Build(
                                baseExpressionSyntax)));
    }
}
