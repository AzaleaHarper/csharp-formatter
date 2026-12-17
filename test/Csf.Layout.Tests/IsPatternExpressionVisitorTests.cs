using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="IsPatternExpressionVisitor"/>. Spec § 3 — pattern-bearing
/// <c>is</c> form chops_always when the pattern is a recursive pattern with ≥ 1
/// sub-property; everything else renders inline. Plan 2 / Task 18.
/// </summary>
public class IsPatternExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Is_Constant_Pattern_Renders_Inline()
    {
        var isPatternExpressionSyntax
            = (IsPatternExpressionSyntax)SyntaxFactory.ParseExpression(
                """x is 42""");

        Assert.Equal(
            "x is 42",
            _renderer
                .Render(
                    IsPatternExpressionVisitor.Build(
                        isPatternExpressionSyntax)));
    }

    [Fact]
    public void Is_List_Pattern_Opens_Its_Bracket_On_The_Next_Line()
    {
        // The list opens `[` below `is` as a collection expression does below `=`, so
        // the keyword ends its line without a dangling space (spec § 3).
        var isPatternExpressionSyntax
            = (IsPatternExpressionSyntax)SyntaxFactory.ParseExpression(
                """o is [1, 2]""");

        Assert.Equal(
            "o is\n[\n    1,\n    2\n]",
            _renderer
                .Render(
                    IsPatternExpressionVisitor.Build(
                        isPatternExpressionSyntax)));
    }

    [Fact]
    public void Is_Not_Null_Renders_Inline_With_Spaces()
    {
        var isPatternExpressionSyntax
            = (IsPatternExpressionSyntax)SyntaxFactory.ParseExpression(
                """x is not null""");

        Assert.Equal(
            "x is not null",
            _renderer
                .Render(
                    IsPatternExpressionVisitor.Build(
                        isPatternExpressionSyntax)));
    }

    [Fact]
    public void Is_Null_Pattern_Renders_Inline()
    {
        var isPatternExpressionSyntax
            = (IsPatternExpressionSyntax)SyntaxFactory.ParseExpression(
                """x is null""");

        Assert.Equal(
            "x is null",
            _renderer
                .Render(
                    IsPatternExpressionVisitor.Build(
                        isPatternExpressionSyntax)));
    }

    [Fact]
    public void Is_Recursive_Pattern_With_Property_Chops()
    {
        // Author wrote no trailing comma → Plan 2 preserves that choice (Plan 3
        // rewriter is responsible for adding trailing commas).
        var isPatternExpressionSyntax
            = (IsPatternExpressionSyntax)SyntaxFactory.ParseExpression(
                """x is { Y: 1 }""");

        Assert.Equal(
            "x is\n{\n    Y: 1\n}",
            _renderer
                .Render(
                    IsPatternExpressionVisitor.Build(
                        isPatternExpressionSyntax)));
    }
}
