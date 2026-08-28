using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="ElementAccessVisitor"/>. Spec § 4.9 — no space between
/// the receiver and the bracket, no space inside the brackets. Plan 2 / Task 15.
/// </summary>
public class ElementAccessVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Multi_Index_Renders_With_Comma_Space()
    {
        // The bracketed argument list still goes through NormalizeWhitespace as a
        // placeholder until Task 17 lands ArgumentListVisitor; that yields canonical
        // `[a, b]` spacing.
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
