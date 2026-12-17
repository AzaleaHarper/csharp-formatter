using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// The <see cref="ExpressionVisitor"/> dispatcher: each kind reaches its visitor, and a kind with
/// none still renders on one line.
/// </summary>
public class ExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Theory]
    [InlineData("default(int)")]
    [InlineData("typeof(List<int>)")]
    [InlineData("sizeof(int)")]
    public void Dispatcher_Fallback_Renders_A_Kind_Without_A_Visitor_As_One_Line(
        string source)
    {
        var expressionSyntax
            = SyntaxFactory.ParseExpression(
                source);

        Assert.Equal(
            source,
            _renderer
                .Render(
                    ExpressionVisitor.Build(
                        expressionSyntax)));
    }

    [Fact]
    public void Dispatcher_Routes_A_Query_To_Its_Visitor()
    {
        var expressionSyntax
            = SyntaxFactory.ParseExpression(
                "from o in orders where o.Ok select o");

        Assert.Equal(
            "from o in orders\n    where o.Ok\n    select o",
            _renderer
                .Render(
                    ExpressionVisitor.Build(
                        expressionSyntax)));
    }

    [Fact]
    public void Dispatcher_Routes_A_Stackalloc_To_The_Array_Creation_Visitor()
    {
        var expressionSyntax
            = SyntaxFactory.ParseExpression(
                "stackalloc int[] { 1 }");

        Assert.Equal(
            "stackalloc int[]\n{\n    1\n}",
            _renderer
                .Render(
                    ExpressionVisitor.Build(
                        expressionSyntax)));
    }

    [Theory]
    [InlineData("42")]
    [InlineData("foo")]
    [InlineData("this")]
    [InlineData("base")]
    [InlineData("(x)")]
    [InlineData("a[0]")]
    [InlineData("S.Length")] // a type receiver: an atom, so it stays inline
    [InlineData("a + b")]
    [InlineData("-x")]
    [InlineData("i++")]
    [InlineData("x = 1")]
    [InlineData("(int)o")]
    public void Dispatcher_Routes_Each_Supported_Kind(
        string source)
    {
        var expressionSyntax
            = SyntaxFactory.ParseExpression(
                source);

        Assert.Equal(
            source,
            _renderer
                .Render(
                    ExpressionVisitor.Build(
                        expressionSyntax)));
    }

    [Fact]
    public void Dispatcher_Routes_Ternary_To_Always_Chop()
    {
        // Spec § 3: a ternary takes the three-line shape whatever its length.
        var expressionSyntax
            = SyntaxFactory.ParseExpression(
                "a ? b : c");

        Assert.Equal(
            "a\n    ? b\n    : c",
            _renderer
                .Render(
                    ExpressionVisitor.Build(
                        expressionSyntax)));
    }
}
