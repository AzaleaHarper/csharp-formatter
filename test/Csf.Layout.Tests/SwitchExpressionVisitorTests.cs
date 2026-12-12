using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="SwitchExpressionVisitor"/>. Spec § 4.3 — every arm on its own
/// line. Plan 4 / Task 24h: the arm's <c>=&gt;</c> wraps the result onto a new line at
/// +1 indent iff the result wraps under the unified rule; a non-chaining result renders
/// inline (<c>0 =&gt; 100</c>). Trailing comma after the last arm follows the author's
/// choice (Plan 3's "Add trailing comma" rewriter normalizes the input shape).
/// </summary>
public class SwitchExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Authored_Trailing_Comma_Is_Preserved()
    {
        // When the author wrote `..., _ => 0,}` we keep the comma after the
        // last arm — this is the shape Plan 3 will produce.
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    "x switch { 1 => 10, _ => 0, }");

        Assert
            .Equal(
                "x switch\n{\n    1 => 10,\n    _ => 0,\n}",
                _renderer
                    .Render(
                        SwitchExpressionVisitor
                            .Build(
                                switchExpressionSyntax)));
    }

    [Fact]
    public void Empty_Switch_Expression_Renders_Empty_Brace_Block()
    {
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """x switch { }""");

        Assert
            .Equal(
                "x switch\n{\n}",
                _renderer
                    .Render(
                        SwitchExpressionVisitor
                            .Build(
                                switchExpressionSyntax)));
    }

    [Fact]
    public void Single_Arm_With_Simple_Result_Renders_Inline()
    {
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """x switch { 1 => 2 }""");

        Assert
            .Equal(
                "x switch\n{\n    1 => 2\n}",
                _renderer
                    .Render(
                        SwitchExpressionVisitor
                            .Build(
                                switchExpressionSyntax)));
    }

    [Fact]
    public void Three_Arms_Each_On_Own_Line_Without_Authored_Trailing_Comma()
    {
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    "x switch { 1 => 10, 2 => 20, _ => 0 }");

        Assert
            .Equal(
                "x switch\n{\n    1 => 10,\n    2 => 20,\n    _ => 0\n}",
                _renderer
                    .Render(
                        SwitchExpressionVisitor
                            .Build(
                                switchExpressionSyntax)));
    }

    [Fact]
    public void Throw_Expression_In_Arm_Renders_Inline()
    {
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    "x switch { _ => throw new InvalidOperationException() }");

        Assert
            .Equal(
                "x switch\n{\n    _ => throw new InvalidOperationException()\n}",
                _renderer
                    .Render(
                        SwitchExpressionVisitor
                            .Build(
                                switchExpressionSyntax)));
    }

    [Fact]
    public void When_Clause_Renders_On_Pattern_Line_With_Inline_Result()
    {
        // The when filter sits on the pattern line before `=>`; only the result
        // expression wraps below.
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    "x switch { > 0 when y > 0 => 1, _ => 0 }");

        Assert
            .Equal(
                "x switch\n{\n    > 0 when y > 0 => 1,\n    _ => 0\n}",
                _renderer
                    .Render(
                        SwitchExpressionVisitor
                            .Build(
                                switchExpressionSyntax)));
    }

    [Theory]
    [InlineData(
        "x switch { 1 => a && b && c, _ => false }",
        "x switch\n{\n    1 =>\n        a\n        && b\n        && c,\n    _ => false\n}")]
    [InlineData(
        "x switch { 1 => a || b, _ => false }",
        "x switch\n{\n    1 =>\n        a\n        || b,\n    _ => false\n}")]
    public void Wrapping_Binary_Result_Starts_On_The_Next_Line_Without_A_Blank_Line(
        string source,
        string expected)
    {
        // Like a lambda's binary body (#297): the chain brings its own +1 indent and
        // leading hard line. Before 2026-12-12 the arm added another of each, so a blank
        // line followed `=>` and the chain sat two levels in.
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    source);

        Assert
            .Equal(
                expected,
                _renderer
                    .Render(
                        SwitchExpressionVisitor
                            .Build(
                                switchExpressionSyntax)));
    }
}
