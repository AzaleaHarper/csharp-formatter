using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="WithExpressionVisitor"/>. A <c>with</c> expression routes its
/// <c>{ … }</c> initializer through <see cref="InitializerVisitor"/> so the braces
/// align with the enclosing statement (Allman braces) and the members sit one level
/// deeper. Plan 4 / Task 24a.
/// </summary>
public class WithExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void With_Expression_Aligns_Initializer_Braces_With_Caller()
    {
        var withExpressionSyntax
            = (WithExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """source with { X = 1, Y = 2 }""");

        Assert
            .Equal(
                "source with\n{\n    X = 1,\n    Y = 2\n}",
                _renderer
                    .Render(
                        WithExpressionVisitor
                            .Build(
                                withExpressionSyntax)));
    }

    [Fact]
    public void With_Expression_Empty_Initializer_Renders_Inline_Braces()
    {
        var withExpressionSyntax
            = (WithExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """source with { }""");

        Assert
            .Equal(
                "source with { }",
                _renderer
                    .Render(
                        WithExpressionVisitor
                            .Build(
                                withExpressionSyntax)));
    }
}
