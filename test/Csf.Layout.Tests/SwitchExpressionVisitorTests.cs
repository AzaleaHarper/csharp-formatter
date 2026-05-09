using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="SwitchExpressionVisitor"/>. Spec § 4.3 — every arm on its own
/// line; the result expression ALWAYS wraps to a new line at +1 indent after
/// <c>=&gt;</c>. Trailing comma after the last arm follows the author's choice
/// (Plan 3's "Add trailing comma" rewriter normalizes the input shape). Plan 2 / Task 18.
/// </summary>
public class SwitchExpressionVisitorTests
{
    private readonly DocRenderer _renderer = new();

    [Fact]
    public void Authored_Trailing_Comma_Is_Preserved()
    {
        // When the author wrote `..., _ => 0,}` we keep the comma after the
        // last arm — this is the shape Plan 3 will produce.
        var switchExpressionSyntax = (SwitchExpressionSyntax)SyntaxFactory.ParseExpression(
            "x switch { 1 => 10, _ => 0, }");
        Assert.Equal(
            "x switch\n{\n    1 =>\n        10,\n    _ =>\n        0,\n}",
            _renderer.Render(SwitchExpressionVisitor.Build(switchExpressionSyntax)));
    }

    [Fact]
    public void Empty_Switch_Expression_Renders_Empty_Brace_Block()
    {
        var switchExpressionSyntax = (SwitchExpressionSyntax)SyntaxFactory.ParseExpression("x switch { }");
        Assert.Equal("x switch\n{\n}", _renderer.Render(SwitchExpressionVisitor.Build(switchExpressionSyntax)));
    }

    [Fact]
    public void Single_Arm_Wraps_Result_After_Arrow()
    {
        var switchExpressionSyntax = (SwitchExpressionSyntax)SyntaxFactory.ParseExpression("x switch { 1 => 2 }");
        Assert.Equal(
            "x switch\n{\n    1 =>\n        2\n}",
            _renderer.Render(SwitchExpressionVisitor.Build(switchExpressionSyntax)));
    }

    [Fact]
    public void Three_Arms_Each_On_Own_Line_Without_Authored_Trailing_Comma()
    {
        var switchExpressionSyntax = (SwitchExpressionSyntax)SyntaxFactory.ParseExpression(
            "x switch { 1 => 10, 2 => 20, _ => 0 }");
        Assert.Equal(
            "x switch\n{\n    1 =>\n        10,\n    2 =>\n        20,\n    _ =>\n        0\n}",
            _renderer.Render(SwitchExpressionVisitor.Build(switchExpressionSyntax)));
    }

    [Fact]
    public void Throw_Expression_In_Arm_Renders_After_Arrow()
    {
        var switchExpressionSyntax = (SwitchExpressionSyntax)SyntaxFactory.ParseExpression(
            "x switch { _ => throw new InvalidOperationException() }");
        Assert.Equal(
            "x switch\n{\n    _ =>\n        throw new InvalidOperationException()\n}",
            _renderer.Render(SwitchExpressionVisitor.Build(switchExpressionSyntax)));
    }

    [Fact]
    public void When_Clause_Renders_On_Pattern_Line()
    {
        // The when filter sits on the pattern line before `=>`; only the result
        // expression wraps below.
        var switchExpressionSyntax = (SwitchExpressionSyntax)SyntaxFactory.ParseExpression(
            "x switch { > 0 when y > 0 => 1, _ => 0 }");
        Assert.Equal(
            "x switch\n{\n    > 0 when y > 0 =>\n        1,\n    _ =>\n        0\n}",
            _renderer.Render(SwitchExpressionVisitor.Build(switchExpressionSyntax)));
    }
}
