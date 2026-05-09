using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="LiteralVisitor"/>. Spec § 4.2 — literals reproduce the
/// author's text byte-for-byte. Plan 2 / Task 15.
/// </summary>
public class LiteralVisitorTests
{
    private readonly DocRenderer _renderer = new();

    [Theory]
    [InlineData("42")]
    [InlineData("3.14")]
    [InlineData("0xFF")]
    [InlineData("\"hello\"")]
    [InlineData("true")]
    [InlineData("false")]
    [InlineData("null")]
    [InlineData("'a'")]
    public void Literal_Renders_Token_Text_Verbatim(string source)
    {
        var literalExpressionSyntax = (LiteralExpressionSyntax)SyntaxFactory.ParseExpression(source);
        Assert.Equal(source, _renderer.Render(LiteralVisitor.Build(literalExpressionSyntax)));
    }
}
