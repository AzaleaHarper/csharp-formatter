using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for the <see cref="ExpressionVisitor"/> dispatcher. Verifies the eight
/// kind-specific arms route to the correct visitor and that the fallback arm
/// renders unsupported expression kinds via NormalizeWhitespace. Plan 2 / Task 15.
/// </summary>
public class ExpressionVisitorTests
{
    private readonly DocRenderer _renderer = new();

    [Theory]
    [InlineData("42")]                 // LiteralExpressionSyntax
    [InlineData("foo")]                // IdentifierNameSyntax
    [InlineData("this")]               // ThisExpressionSyntax
    [InlineData("base")]               // BaseExpressionSyntax
    [InlineData("(x)")]                // ParenthesizedExpressionSyntax
    [InlineData("a[0]")]               // ElementAccessExpressionSyntax
    [InlineData("s.Length")]           // MemberAccessExpressionSyntax
    [InlineData("s?.Length")]          // ConditionalAccessExpressionSyntax
    public void Dispatcher_Routes_Each_Supported_Kind(string source)
    {
        var expressionSyntax = SyntaxFactory.ParseExpression(source);
        Assert.Equal(source, _renderer.Render(ExpressionVisitor.Build(expressionSyntax)));
    }

    [Fact]
    public void Dispatcher_Fallback_Uses_NormalizeWhitespace_For_Unsupported_Kind()
    {
        // BinaryExpression has no dedicated visitor in Task 15 — Task 16 adds it.
        // The fallback arm should still produce a sensible canonical rendering.
        var expressionSyntax = SyntaxFactory.ParseExpression("a+b");
        Assert.Equal("a + b", _renderer.Render(ExpressionVisitor.Build(expressionSyntax)));
    }
}
