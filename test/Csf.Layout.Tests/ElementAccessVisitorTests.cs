using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="ElementAccessVisitor"/>: the brackets stay with their receiver
/// and take no inner spaces (spec § 3, § 9); an index with parts breaks inside them.
/// </summary>
public class ElementAccessVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Theory]
    [InlineData(
        "a[Compute(1)]",
        "a[Compute(\n    1)]")]
    [InlineData(
        "m[i, Compute(j)]",
        "m[i, Compute(\n    j)]")]
    [InlineData(
        "a[o.Items.Count]",
        "a[o\n    .Items\n    .Count]")]
    public void An_Index_With_Parts_Breaks_Inside_The_Brackets(
        string source,
        string expected)
        => Assert
            .Equal(
                expected,
                _renderer
                    .Render(
                        ElementAccessVisitor
                            .Build(
                                (ElementAccessExpressionSyntax)SyntaxFactory
                                    .ParseExpression(
                                        source))));

    [Fact]
    public void Multi_Index_Renders_With_Comma_Space()
    {
        // Atom indexes are one text: the list never chops.
        var elementAccessExpressionSyntax
            = (ElementAccessExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """m[i, j]""");

        Assert
            .Equal(
                "m[i, j]",
                _renderer
                    .Render(
                        ElementAccessVisitor
                            .Build(
                                elementAccessExpressionSyntax)));
    }

    [Fact]
    public void Single_Index_Has_No_Spaces()
    {
        var elementAccessExpressionSyntax
            = (ElementAccessExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """a[0]""");

        Assert
            .Equal(
                "a[0]",
                _renderer
                    .Render(
                        ElementAccessVisitor
                            .Build(
                                elementAccessExpressionSyntax)));
    }
}
