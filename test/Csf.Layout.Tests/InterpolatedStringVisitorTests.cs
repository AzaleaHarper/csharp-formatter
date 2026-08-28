using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="InterpolatedStringVisitor"/>. Spec § 4.9 — literal text segments
/// preserve byte-for-byte; <c>{expr}</c> holes recurse through <see cref="ExpressionVisitor"/>
/// so embedded whitespace tightens to canonical form. Plan 2 / Task 19.
/// </summary>
public class InterpolatedStringVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Alignment_Clause_Preserved()
    {
        var interpolatedStringExpressionSyntax
            = (InterpolatedStringExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    "$\"|{name,-10}|\"");

        Assert
            .Equal(
                "$\"|{name,-10}|\"",
                _renderer
                    .Render(
                        InterpolatedStringVisitor
                            .Build(
                                interpolatedStringExpressionSyntax)));
    }

    [Fact]
    public void Bare_String_With_No_Holes_Renders_Verbatim()
    {
        var interpolatedStringExpressionSyntax
            = (InterpolatedStringExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    "$\"hello world\"");

        Assert
            .Equal(
                "$\"hello world\"",
                _renderer
                    .Render(
                        InterpolatedStringVisitor
                            .Build(
                                interpolatedStringExpressionSyntax)));
    }

    [Fact]
    public void Format_Clause_Preserved()
    {
        var interpolatedStringExpressionSyntax
            = (InterpolatedStringExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    "$\"price={amount:N2}\"");

        Assert
            .Equal(
                "$\"price={amount:N2}\"",
                _renderer
                    .Render(
                        InterpolatedStringVisitor
                            .Build(
                                interpolatedStringExpressionSyntax)));
    }

    [Fact]
    public void Hole_Whitespace_Tightens_Via_Recursion()
    {
        var interpolatedStringExpressionSyntax
            = (InterpolatedStringExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    "$\"x={  a  +  b  }\"");

        Assert
            .Equal(
                "$\"x={a + b}\"",
                _renderer
                    .Render(
                        InterpolatedStringVisitor
                            .Build(
                                interpolatedStringExpressionSyntax)));
    }

    [Fact]
    public void Raw_Interpolated_String_Preserves_Triple_Quotes()
    {
        var source
            = "$\"\"\"value is {x}\"\"\"";

        var interpolatedStringExpressionSyntax
            = (InterpolatedStringExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    source);

        Assert
            .Equal(
                source,
                _renderer
                    .Render(
                        InterpolatedStringVisitor
                            .Build(
                                interpolatedStringExpressionSyntax)));
    }

    [Fact]
    public void Single_Hole_Renders_Tight()
    {
        var interpolatedStringExpressionSyntax
            = (InterpolatedStringExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    "$\"x={value}\"");

        Assert
            .Equal(
                "$\"x={value}\"",
                _renderer
                    .Render(
                        InterpolatedStringVisitor
                            .Build(
                                interpolatedStringExpressionSyntax)));
    }

    [Fact]
    public void Verbatim_Interpolated_String_Keeps_Prefix_And_Text()
    {
        var interpolatedStringExpressionSyntax
            = (InterpolatedStringExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    "$@\"path\\{name}\"");

        Assert
            .Equal(
                "$@\"path\\{name}\"",
                _renderer
                    .Render(
                        InterpolatedStringVisitor
                            .Build(
                                interpolatedStringExpressionSyntax)));
    }
}
