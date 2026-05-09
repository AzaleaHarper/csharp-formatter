using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="LambdaVisitor"/>. Spec § 4.10 — <c>=&gt;</c> at line END,
/// body wraps to next line at +1 indent (expression-bodied) or to an Allman brace
/// pair at the same indent (block-bodied). Plan 2 / Task 17.
/// </summary>
public class LambdaVisitorTests
{
    private readonly DocRenderer _renderer = new();

    [Fact]
    public void Simple_Expression_Bodied_Lambda_Wraps_After_Arrow()
    {
        // `x => x.IsActive` — header line ends with ` =>`, body indented +1.
        var lambdaExpressionSyntax = (SimpleLambdaExpressionSyntax)SyntaxFactory.ParseExpression("x => x.IsActive");
        Assert.Equal(
            "x =>\n    x.IsActive",
            _renderer.Render(LambdaVisitor.Build(lambdaExpressionSyntax)));
    }

    [Fact]
    public void Parenthesized_Multi_Param_Lambda_Wraps_After_Arrow()
    {
        var lambdaExpressionSyntax = (ParenthesizedLambdaExpressionSyntax)SyntaxFactory.ParseExpression("(x, y) => x + y");
        Assert.Equal(
            "(x, y) =>\n    x + y",
            _renderer.Render(LambdaVisitor.Build(lambdaExpressionSyntax)));
    }

    [Fact]
    public void Async_Lambda_Preserves_Modifier()
    {
        var lambdaExpressionSyntax = (SimpleLambdaExpressionSyntax)SyntaxFactory.ParseExpression("async x => x");
        Assert.Equal(
            "async x =>\n    x",
            _renderer.Render(LambdaVisitor.Build(lambdaExpressionSyntax)));
    }

    [Fact]
    public void Block_Bodied_Lambda_Renders_Allman_Body()
    {
        // `x => { Log(x); Process(x); }` — `=>` at end of header, then Allman
        // brace pair on its own lines. The block visitor handles the inner
        // statements and their own chop_always.
        var lambdaExpressionSyntax =
            (SimpleLambdaExpressionSyntax)SyntaxFactory.ParseExpression("x => { Log(x); Process(x); }");
        Assert.Equal(
            "x =>\n{\n    Log(\n        x);\n    Process(\n        x);\n}",
            _renderer.Render(LambdaVisitor.Build(lambdaExpressionSyntax)));
    }

    [Fact]
    public void Empty_Block_Lambda_Renders_Empty_Allman_Body()
    {
        var lambdaExpressionSyntax = (SimpleLambdaExpressionSyntax)SyntaxFactory.ParseExpression("x => { }");
        Assert.Equal(
            "x =>\n{\n}",
            _renderer.Render(LambdaVisitor.Build(lambdaExpressionSyntax)));
    }
}
