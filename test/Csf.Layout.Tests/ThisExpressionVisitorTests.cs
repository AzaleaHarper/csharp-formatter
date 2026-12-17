using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

public class ThisExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void This_Renders_As_Keyword()
    {
        var thisExpressionSyntax
            = (ThisExpressionSyntax)SyntaxFactory.ParseExpression(
                """this""");

        Assert.Equal(
            "this",
            _renderer
                .Render(
                    ThisExpressionVisitor.Build(
                        thisExpressionSyntax)));
    }
}
