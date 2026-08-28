using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for the <see cref="ExpressionVisitor"/> dispatcher. Verifies kind-specific
/// arms route to the correct visitor and that the fallback arm renders unsupported
/// expression kinds via NormalizeWhitespace. Plan 2 / Tasks 15 + 16.
/// </summary>
public class ExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Dispatcher_Fallback_Uses_NormalizeWhitespace_For_Unsupported_Kind()
    {
        // InvocationExpression has no dedicated visitor yet — Task 17 adds it.
        // The fallback arm should still produce a sensible canonical rendering.
        var expressionSyntax
            = SyntaxFactory
                .ParseExpression(
                    "Foo()");

        Assert
            .Equal(
                "Foo()",
                _renderer
                    .Render(
                        ExpressionVisitor
                            .Build(
                                expressionSyntax)));
    }

    [Theory]
    [InlineData("42")] // LiteralExpressionSyntax
    [InlineData("foo")] // IdentifierNameSyntax
    [InlineData("this")] // ThisExpressionSyntax
    [InlineData("base")] // BaseExpressionSyntax
    [InlineData("(x)")] // ParenthesizedExpressionSyntax
    [InlineData("a[0]")] // ElementAccessExpressionSyntax
    [InlineData("S.Length")] // MemberAccessExpressionSyntax (type receiver — stays inline)
    [InlineData("a + b")] // BinaryExpressionSyntax  (Task 16)
    [InlineData("-x")] // PrefixUnaryExpressionSyntax (Task 16)
    [InlineData("i++")] // PostfixUnaryExpressionSyntax (Task 16)
    [InlineData("x = 1")] // AssignmentExpressionSyntax (Task 16)
    [InlineData("(int)o")] // CastExpressionSyntax (Task 16)
    public void Dispatcher_Routes_Each_Supported_Kind(
        string source)
    {
        var expressionSyntax
            = SyntaxFactory
                .ParseExpression(
                    source);

        Assert
            .Equal(
                source,
                _renderer
                    .Render(
                        ExpressionVisitor
                            .Build(
                                expressionSyntax)));
    }

    [Fact]
    public void Dispatcher_Routes_Ternary_To_Always_Chop()
    {
        // Task 16 ternary arm: spec § 4.3 forces the three-line shape regardless of
        // input length.
        var expressionSyntax
            = SyntaxFactory
                .ParseExpression(
                    "a ? b : c");

        Assert
            .Equal(
                "a\n    ? b\n    : c",
                _renderer
                    .Render(
                        ExpressionVisitor
                            .Build(
                                expressionSyntax)));
    }
}
